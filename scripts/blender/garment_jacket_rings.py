"""Authored ring stations and shoulder-seam measurement for the jacket sleeve.

MEASURED REASON. The formed sleeve is LONGER than the body arm and hangs 60-82 deg below horizontal, so
placing ring k at its geodesic fraction along the hanging sleeve maps it to the wrong arm station: a band
sized for the forearm lands on the upper arm (inside the body) or the reverse. The authored distance of each
ring from the shoulder is independent of the hang, so it is the station the ring was cut for. This module
measures that distance (ring centroid to shoulder joint, in the source after scaling), converts it to a
fraction of the body's wrist->elbow->shoulder path, and measures the shoulder-seam edge lengths so the seam
closure can be bounded by a number instead of by eye. Pure: no bpy, so `--check` imports it directly.
"""

from garment_jacket_tube import (_add, _centroid, _length, _mul, _path_point, _same, _sub, _unit, _xyz,
                                 section_radius)

SEAM_LIMIT = 0.060
MIN_SECTION = 0.022
BAG_REGIONS = (("wrist", 0.0, 0.12), ("forearm", 0.12, 0.42),
               ("elbow", 0.42, 0.62), ("upper", 0.62, 0.90))


def arm_path(L, sign):
    """Wrist, elbow, shoulder and the body's shoulder->wrist path length for one side."""
    wrist = _xyz(L["left_hand"] if sign > 0 else L["right_hand"])
    shoulder = _xyz(L["left_arm"] if sign > 0 else L["right_arm"])
    elbow = L.get("left_elbow" if sign > 0 else "right_elbow")
    elbow = _xyz(elbow) if elbow is not None else _mul(_add(wrist, shoulder), 0.5)
    return wrist, elbow, shoulder, _length(_sub(elbow, wrist)) + _length(_sub(shoulder, elbow))


def authored_stations(points, rings, L, sign):
    """Authored station t (0 cuff .. 1 armhole) from each ring's distance from the shoulder.

    The mapping is the requested `s_k = authored_distance_k * (body_arm_length / authored_sleeve_length)`,
    clamped to [0, arm_length]. `authored_distance_k` is measured FROM THE SHOULDER along the sleeve: the
    seam ring's own standoff from the joint (0.17-0.23 m on the six jackets) plus the centroid polyline
    distance along the sleeve to ring k. The direct centroid->shoulder chord was measured first and rejected:
    on High_Collared it advances only 0.0105 m between the two cuff rings while the sleeve advances 0.0329 m
    (the cuff runs nearly tangential to the shoulder), so it maps six cuff rings into 0.05 m and folds the
    tube. The along-sleeve distance is the authored length the ring was cut for. It is a uniform compression
    onto the arm: a 1.3x sleeve maps its armhole ring to station 0 and its cuff to the wrist, monotonically,
    and the surplus becomes smaller ring spacing (the fabric bunches between the rings, never past the
    wrist). The seam ring keeps its authored standoff scaled by the factor, so the shoulder seam stays on
    the torso; the last ring is not rebuilt, so only the rings below it are re-stationed.
    """
    wrist, elbow, shoulder, arm_len = arm_path(L, sign)
    joint = [_length(_sub(_centroid(points, ring), shoulder)) for ring in rings]
    arc, total = [0.0], 0.0
    for k in range(len(rings) - 1, 0, -1):
        total += _length(_sub(_centroid(points, rings[k]), _centroid(points, rings[k - 1])))
        arc.append(total)
    arc.reverse()
    seam = joint[-1]
    authored = [seam + a for a in arc]
    scale = arm_len / max(1e-9, authored[0])
    stations = [max(0.0, min(1.0, 1.0 - (a * scale) / max(1e-9, arm_len))) for a in authored]
    for k in range(1, len(stations)):
        stations[k] = max(stations[k], stations[k - 1])
    return {"stations": stations, "joint": joint, "arc": arc, "arm_len": arm_len,
            "straight": _length(_sub(wrist, shoulder)), "upper": _length(_sub(shoulder, elbow)),
            "forearm": _length(_sub(elbow, wrist)), "authored_len": authored[0] - authored[-1],
            "author_start": authored[0], "scale": scale, "sleeve_arc": total,
            "elbow": elbow, "wrist": wrist, "shoulder": shoulder}


def authored_apply(points, rings, L, sign, dist, say=None, side="?"):
    """The OPT-IN wiring for the jacket pass: stations plus the per-ring measurement lines."""
    stats = authored_stations(points, rings, L, sign)
    if say is not None:
        log_stations(say, side, stats, station_rows(points, rings, stats, dist, L, sign))
    return stats["stations"], {k: stats[k] for k in ("arm_len", "authored_len", "scale")}


def old_stations(dist, rings):
    """The committed mapping: geodesic fraction from the cuff along the hanging sleeve."""
    g = sum(dist[i] for i in rings[-1]) / float(len(rings[-1]))
    return [sum(dist[i] for i in ring) / float(len(ring)) / max(1e-6, g) for ring in rings], g


def _edge_pairs(tris):
    seen = set()
    for face in tris:
        k = len(face)
        for a in range(k):
            i, j = face[a], face[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            if key not in seen:
                seen.add(key)
                yield key


def seam_edge_stats(points, tris, rings):
    """Max/mean edge lengths of the seam: armhole ring -> torso, and armhole -> last sleeve band."""
    if not tris or len(rings) < 2:
        return {"torso_max": 0.0, "torso_mean": 0.0, "strip_max": 0.0, "strip_mean": 0.0}
    selected = set(i for ring in rings for i in ring)
    last, prev = set(rings[-1]), set(rings[-2])
    torso, strip = [], []
    for i, j in _edge_pairs(tris):
        length = _length(_sub(_xyz(points[i]), _xyz(points[j])))
        if i in last and j not in selected:
            torso.append(length)
        elif j in last and i not in selected:
            torso.append(length)
        if (i in last and j in prev) or (j in last and i in prev):
            strip.append(length)
    mean = lambda v: (sum(v) / len(v)) if v else 0.0
    return {"torso_max": max(torso) if torso else 0.0, "torso_mean": mean(torso),
            "strip_max": max(strip) if strip else 0.0, "strip_mean": mean(strip)}


def anchor_seam(points, tris, rings, body_bvh=None, limit=SEAM_LIMIT, clear=0.002, say=None):
    """Pull an over-stretched armhole edge back to `limit`: the seam stays on the torso's armhole.

    Only vertices of the LAST selected ring move. MEASURED REASON: moving the last three rings toward the
    torso (the rejected 25/60 mm blend) closed at most 26 mm of a 130-185 mm seam and pushed 101 face
    centres inside the body; the seam faces themselves are bounded here, one move per vertex, and the target
    is the torso vertex on the OTHER end of the seam edge, never a nearest torso point across the shoulder.
    """
    if not tris or len(rings) < 2:
        return list(points), {"moved": 0, "worst": 0.0, "before": 0.0, "after": 0.0}
    selected = set(i for ring in rings for i in ring)
    last = set(rings[-1])
    targets = {}
    for i, j in _edge_pairs(tris):
        if i in last and j not in selected:
            targets.setdefault(i, []).append(j)
        elif j in last and i not in selected:
            targets.setdefault(j, []).append(i)
    out, moved, worst = list(points), 0, 0.0
    before = max((_length(_sub(_xyz(points[i]), _xyz(points[j])))
                  for i in targets for j in targets[i]), default=0.0)

    def offset(q):
        if body_bvh is None:
            return (0.0, 0.0, 0.0)
        loc, nor, _idx, _dist = _nearest(body_bvh, q)
        return _mul(_xyz(nor), clear) if loc is not None else (0.0, 0.0, 0.0)

    for i, options in targets.items():
        for j in options:
            length = _length(_sub(_xyz(out[i]), _xyz(out[j])))
            if length <= limit:
                continue
            target = _add(_xyz(out[j]), offset(_xyz(out[j])))
            step = min(length - limit, _length(_sub(target, _xyz(out[i]))))
            if step <= 1e-9:
                continue
            out[i] = _add(_xyz(out[i]), _mul(_unit(_sub(target, _xyz(out[i]))), step))
            moved, worst = moved + 1, max(worst, step)
    after = max((_length(_sub(_xyz(out[out_i]), _xyz(out[j])))
                 for out_i in targets for j in targets[out_i]), default=0.0)
    if say is not None and moved:
        say("      jacket seam anchor: %d vertex-moves, seam %.1f -> %.1f mm, worst %.1f mm"
            % (moved, 1000.0 * before, 1000.0 * after, 1000.0 * worst))
    return [_same(points[i], out[i]) for i in range(len(points))], {
        "moved": moved, "worst": round(worst, 4), "before": round(before, 4), "after": round(after, 4)}


def _nearest(bvh, p):
    from mathutils import Vector  # noqa: E402
    return bvh.find_nearest(Vector(p), 1.0)


def measure_bags(points, row, L, sign, body_bvh=None, say=None):
    """Bagginess = mean sleeve radius - limb radius at each band, grouped by its authored station."""
    rings = row.get("selection") or []
    stations = row.get("stations") or []
    if not rings or len(stations) != len(rings):
        return {}
    wrist, elbow, shoulder, _arm_len = arm_path(L, sign)
    wrist = _xyz(L["left_hand"] if sign > 0 else L["right_hand"])
    shoulder = _xyz(L["left_arm"] if sign > 0 else L["right_arm"])
    elbow = L.get("left_elbow" if sign > 0 else "right_elbow")
    elbow = _xyz(elbow) if elbow is not None else _mul(_add(wrist, shoulder), 0.5)
    bags = {name: [] for name, _lo, _hi in BAG_REGIONS}
    for b, members in enumerate(rings[:-1]):
        t = stations[b]
        axis_pt, axis = _path_point(t, wrist, elbow, shoulder)
        section = section_radius(body_bvh, axis_pt, axis)
        if section is None:
            continue
        radius = sum(_length(_sub(_xyz(points[i]), axis_pt)) for i in members) / float(len(members))
        if __import__("os").environ.get("JACKET_DEBUG"):
            centre = _centroid(points, members)
            own = sum(_length(_sub(_xyz(points[i]), centre)) for i in members) / float(len(members))
            print("JACKET_BAND %s b=%d t=%.3f n=%d radius=%.4f own=%.4f centre_off=%.4f section=%.4f"
                  % (row.get("side", "?"), b, t, len(members), radius, own,
                     _length(_sub(centre, axis_pt)), section))
        for name, lo, hi in BAG_REGIONS:
            if lo <= t < hi:
                bags[name].append(radius - max(section, MIN_SECTION))
    out = {"bag_mm": {k: (round(1000.0 * sum(v) / len(v), 1) if v else None) for k, v in bags.items()}}
    if say is not None:
        tag = (L.get("_suffix", "") or "?").lstrip("_").upper()[:1] or "?"
        text = " ".join("%s %s" % (k, ("%.0f" % out["bag_mm"][k]) if out["bag_mm"][k] is not None else "n/a")
                        for k, _lo, _hi in BAG_REGIONS)
        say("      jacket measure %s %s: bag(mm) %s" % (tag, row.get("side", "?"), text))
    return out


def station_rows(points, rings, stats, dist, L, sign, body_bvh=None):
    """Per-ring measurement rows: authored distance, old/new station, section at each, ring radius."""
    wrist = stats["wrist"]
    shoulder = stats["shoulder"]
    elbow = stats["elbow"]
    old, g = old_stations(dist, rings)
    out = []
    for b, members in enumerate(rings):
        t_old, t_new = old[b], stats["stations"][b]
        ring_r = sum(_length(_sub(_xyz(points[i]), _centroid(points, members))) for i in members) \
            / float(len(members))
        old_pt, old_axis = _path_point(t_old, wrist, elbow, shoulder)
        new_pt, new_axis = _path_point(t_new, wrist, elbow, shoulder)
        out.append({"b": b, "n": len(members), "d": round(stats["joint"][b], 4),
                    "arc": round(stats["arc"][b], 4), "old_t": round(t_old, 3),
                    "new_t": round(t_new, 3), "ring_r": round(ring_r, 4),
                    "sec_old": round(section_radius(body_bvh, old_pt, old_axis) or 0.0, 4),
                    "sec_new": round(section_radius(body_bvh, new_pt, new_axis) or 0.0, 4)})
    return out


def log_selector(say, side, table, stop):
    """The selector's own per-ring table: band:width,mean(median,hi),distance-from-shoulder."""
    rows = ["%d:%d,%.4f(%.4f,%.4f),%.4f"
            % (t["band"], t["n"], t["r"], t["med"], t["hi"], t["d"]) for t in table]
    say("      jacket selector %s: %s | stop %s" % (side, " ".join(rows), stop))


def log_stations(say, side, stats, rows):
    """One summary line + one per-ring line: authored distance, old and new station, section, ring radius."""
    say("      jacket rings %s: arm_len %.4f (straight %.4f, upper %.4f, forearm %.4f), "
        "authored sleeve %.4f (arc %.4f), scale %.4f, armhole standoff %.4f m"
        % (side, stats["arm_len"], stats["straight"], stats["upper"], stats["forearm"],
           stats["authored_len"], stats["sleeve_arc"], stats["scale"], stats["joint"][-1]))
    say("      jacket ring %s: %s" % (side, " ".join(
        "b%d d%.4f old%.2f/%.4f new%.2f/%.4f sec%.3f/%.3f r%.3f"
        % (r["b"], r["d"], r["old_t"], r["old_t"] * stats["arm_len"], r["new_t"],
           r["new_t"] * stats["arm_len"], r["sec_old"], r["sec_new"], r["ring_r"]) for r in rows)))
