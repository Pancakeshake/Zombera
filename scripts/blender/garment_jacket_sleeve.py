"""Place a JACKET's authored hanging sleeve on the body arm, with a BOUNDED selector.

MEASURED REASON. The six jackets' sleeves are authored 60-82 deg below horizontal (body arm 41.6 M /
41.1 F). The default graded drop is inert on them: its weight is 1 within 0.0898 m of the arm axis and
0 beyond 0.2694 m, while the fitted sleeves sit 0.29-0.52 m from that axis. `sleeve_fit="arm"` reaches the
wrist but finds the sleeve by an UNBOUNDED graph walk from the cuff; on a jacket that wavefront crosses
the front/hem into the torso and the conform then warps the front panels into the sleeve (build 248:
High_Collared 65/55 % coverage but the front gone, Plaid 63.8/51.3 % with the chest bare).

The reverted `artifacts/sleeves-2/reverted-code/garment_sleeve_seat.py` measured the right primitive: rebuild each
band as a tube on the arm at limb radius + 12-20 mm. This module keeps that band rebuild but bounds the selection first: grow from the cuff boundary loop, stop before any other boundary loop (hem/front), a
ring-width/radius jump (armhole), a crossing of the centre line, or the ring nearest the shoulder joint.
Then rotate the selected rings about the shoulder joint (axis: armhole centre -> cuff centre, onto shoulder
-> wrist) with the rotation blended to zero over the three rings nearest the armhole. The per-band tube
rebuild in `garment_jacket_tube.py` follows. Vertices only: count, order, faces/UVs untouched, off by default.
"""

import math

from garment_jacket_clear import LIMB_CLEAR, clear_inside, clear_sleeve
from garment_jacket_tube import (CLEAR, _add, _centroid, _cross, _dot, _length, _mul, _ring, _same, _sub,
                                 _unit, _xyz, boundary_loops, geodesic, graph, rebuild_tube)

CUFF_MIN_VERTS = 8
CUFF_MIN_RADIUS = 0.010
CUFF_MAX_RADIUS = 0.090
CUFF_OUTBOARD = 0.18
MIN_BANDS = 5
MAX_BANDS = 40
RING_WIDTH_GAIN = 1.7
RADIUS_GAIN = 3.2
ARMHOLE_REACH = 0.30
SHOULDER_STEP = 0.002
BLEND_RINGS = 3


def pick_cuffs(points, loops, centre_x):
    """The most lateral cuff-sized boundary loop on each side, as in the arm path."""
    xs = [p[0] for p in points]
    x_span = max(xs) - min(xs)
    picked, reasons = [], []
    for sign, side in ((1.0, "left"), (-1.0, "right")):
        pool = []
        for loop in loops:
            if len(loop) < CUFF_MIN_VERTS:
                continue
            centre, radius = _ring(points, loop)
            offset = (centre[0] - centre_x) * sign
            if offset <= CUFF_OUTBOARD * x_span:
                continue
            if not CUFF_MIN_RADIUS <= radius <= CUFF_MAX_RADIUS:
                continue
            pool.append((offset, loop, centre, radius))
        if not pool:
            reasons.append("%s: no cuff-sized boundary loop outboard" % side)
            continue
        offset, loop, centre, radius = max(pool, key=lambda row: row[0])
        picked.append({"side": side, "sign": sign, "loop": sorted(loop), "centre": centre, "radius": radius})
    return picked, reasons


def select_sleeve(points, adjacency, boundary, cuff, shoulder, centre_x, sign, max_bands=MAX_BANDS):
    """Grow cuff -> shoulder, stopping before anything that is not the sleeve's own tube.

    Stops before the first candidate ring that (a) contains a boundary vertex other than the cuff (hem/front),
    (b) crosses to the other side of centre, (c) is 1.7x the cuff width, (d) is 3.2x the cuff radius AND is
    within ARMHOLE_REACH of the shoulder, or (e) stops approaching the shoulder. The last accepted ring is the
    armhole seam.

    MEASURED REASON for the reach guard: Brown/Fur-left flare 3.2x the cuff at 0.38-0.46 m from the shoulder
    (bell cuff / fur band), while every working armhole stops at 0.17-0.23 m; the radius rule only applies near
    the shoulder, so the four working jackets (0.173-0.227 m) are unchanged.
    """
    cuff = sorted(cuff)
    cuff_centre, cuff_radius = _ring(points, cuff)
    shoulder_dir = _unit(_sub(_xyz(shoulder), cuff_centre))
    rings, centroids, radii, table = [], [], [], []
    seen = set(cuff)
    frontier = list(cuff)
    previous_shoulder = previous_progress = None
    reason = "reached max bands"
    for b in range(max_bands):
        centre, radius = _ring(points, frontier)
        radial = sorted(_length(_sub(_xyz(points[i]), centre)) for i in frontier)
        table.append({"band": b, "n": len(frontier), "r": round(radius, 4),
                      "med": round(radial[len(radial) // 2], 4), "hi": round(radial[-1], 4),
                      "d": round(_length(_sub(centre, _xyz(shoulder))), 4)})
        if b >= 1:
            if any(i in boundary for i in frontier):
                reason = "ring reached the hem/front boundary before the armhole"
                break
            if len(frontier) > RING_WIDTH_GAIN * len(cuff):
                reason = "ring is %.1fx the cuff width (torso)" % (len(frontier) / float(len(cuff)))
                break
            d = _length(_sub(centre, _xyz(shoulder)))
            if radius > RADIUS_GAIN * cuff_radius and d <= ARMHOLE_REACH:
                reason = "ring radius %.4f m over %.1fx the cuff at %.3f m from the shoulder" \
                         % (radius, RADIUS_GAIN, d)
                break
            if any(sign * (_xyz(points[i])[0] - centre_x) < 0.0 for i in frontier):
                reason = "ring crossed the centre line (torso)"
                break
            if b >= 2:
                progress = _dot(_sub(centre, cuff_centre), shoulder_dir)
                if previous_progress is not None and progress < previous_progress - 0.005:
                    reason = "ring stopped moving along the sleeve axis"
                    break
                if previous_shoulder is not None and d > previous_shoulder - SHOULDER_STEP:
                    reason = "ring passes the shoulder joint (%.4f -> %.4f m)" % (previous_shoulder, d)
                    break
                previous_progress, previous_shoulder = progress, d
        rings.append(sorted(frontier))
        centroids.append(centre)
        radii.append(radius)
        if len(rings) < 2:
            previous_progress = _dot(_sub(centre, cuff_centre), shoulder_dir)
            previous_shoulder = _length(_sub(centre, _xyz(shoulder)))
        nxt = []
        for v in frontier:
            for n in adjacency[v]:
                if n not in seen:
                    seen.add(n)
                    nxt.append(n)
        if not nxt:
            reason = "reached the mesh boundary"
            break
        frontier = nxt
    return {"rings": rings, "centroids": centroids, "radii": radii, "table": table,
            "verts": sum(len(r) for r in rings), "stop": reason,
            "armhole": centroids[-1] if centroids else None,
            "cuff_centre": cuff_centre, "cuff_radius": cuff_radius}


def rotation_matrix(source, target):
    """Minimal rotation taking `source` onto `target` (Rodrigues; pure, so the self-check can test it)."""
    a, b = _unit(source), _unit(target)
    v = _cross(a, b)
    c = max(-1.0, min(1.0, _dot(a, b)))
    s = _length(v)
    if s < 1e-9:
        if c > 0.0:
            return ((1.0, 0.0, 0.0), (0.0, 1.0, 0.0), (0.0, 0.0, 1.0))
        helper = (0.0, 0.0, 1.0) if abs(a[2]) < 0.9 else (1.0, 0.0, 0.0)
        u = _unit(_cross(a, helper))
        return tuple(tuple(2.0 * u[i] * u[j] - (1.0 if i == j else 0.0) for j in range(3)) for i in range(3))
    k = ((0.0, -v[2], v[1]), (v[2], 0.0, -v[0]), (-v[1], v[0], 0.0))
    factor = (1.0 - c) / (s * s)
    return tuple(tuple((1.0 if i == j else 0.0) + k[i][j]
                       + sum(k[i][m] * k[m][j] for m in range(3)) * factor
                       for j in range(3)) for i in range(3))


def _rotate(p, pivot, matrix):
    v = _sub(_xyz(p), pivot)
    return _add(pivot, (sum(matrix[0][j] * v[j] for j in range(3)),
                        sum(matrix[1][j] * v[j] for j in range(3)),
                        sum(matrix[2][j] * v[j] for j in range(3))))


def rotate_region(points, rings, pivot, source_axis, target_axis, blend_rings=BLEND_RINGS):
    """Rotate the selected rings about the shoulder, ramping in over the rings nearest the armhole."""
    matrix = rotation_matrix(source_axis, target_axis)
    angle = math.degrees(math.acos(max(-1.0, min(1.0, _dot(_unit(source_axis), _unit(target_axis))))))
    out, nb, moved = list(points), len(rings), 0
    for b, members in enumerate(rings):
        weight = min(1.0, (nb - 1 - b) / float(max(1, blend_rings)))
        if weight <= 0.0:
            continue
        for i in members:
            target = _rotate(out[i], pivot, matrix)
            out[i] = _add(_xyz(out[i]), _mul(_sub(target, _xyz(out[i])), weight))
            moved += 1
    return out, {"angle_deg": angle, "moved": moved}


def fit(points, tris, L, body_bvh=None, say=None, clear=CLEAR):
    """Both jacket sleeves. Returns (new_points, stats) in the shape the fit's sleeve check reads."""
    n = len(points)
    adjacency, edge_use = graph(tris, n)
    loops = boundary_loops(edge_use)
    boundary = set()
    for (i, j), count in edge_use.items():
        if count == 1:
            boundary.add(i)
            boundary.add(j)
    centre_x = L.get("centre_x")
    if centre_x is None:
        xs = [_xyz(p)[0] for p in points]
        centre_x = 0.5 * (min(xs) + max(xs))
    base = [_xyz(p) for p in points]
    sleeves, reasons = pick_cuffs(base, loops, centre_x)
    stats = {"ok": False, "sides": [], "mode": "jacket"}
    if not sleeves:
        if say is not None:
            say("      jacket sleeve: no cuff found (%s) - nothing moved" % "; ".join(reasons))
        return list(points), stats
    out = list(base)
    for sleeve in sleeves:
        sign = sleeve["sign"]
        shoulder = _xyz(L["left_arm"] if sign > 0 else L["right_arm"])
        wrist = _xyz(L["left_hand"] if sign > 0 else L["right_hand"])
        dist = geodesic(adjacency, base, sleeve["loop"])
        sel = select_sleeve(base, adjacency, boundary, sleeve["loop"], shoulder, centre_x, sign)
        row = {"side": sleeve["side"], "ok": False, "reason": sel["stop"],
               "cuff_loop": len(sleeve["loop"]), "cuff_indices": list(sleeve["loop"]),
               "bands": len(sel["rings"]), "selected": sel["verts"], "wrist": list(wrist),
               "table": sel["table"]}
        if say is not None and sel["table"]:
            # PER-RING MEASUREMENTS: both refusals are a stop-rule question, and the four working jackets'
            # tables are the control. `band:width,mean(median,hi),distance-from-shoulder`.
            rows = ["%d:%d,%.4f(%.4f,%.4f),%.4f" % (t["band"], t["n"], t["r"], t["med"], t["hi"], t["d"]) for t in sel["table"]]
            say("      jacket selector %s: %s | stop %s" % (sleeve["side"], " ".join(rows), sel["stop"]))
        if len(sel["rings"]) < MIN_BANDS:
            row["reason"] = "only %d band(s) accepted (%s)" % (len(sel["rings"]), sel["stop"])
            stats["sides"].append(row)
            if say is not None:
                say("      jacket sleeve %s: %d rings, %d verts selected; REFUSED - %s"
                    % (sleeve["side"], len(sel["rings"]), sel["verts"], row["reason"]))
            continue
        armhole, cuff_centre = sel["armhole"], sel["cuff_centre"]
        out, rot = rotate_region(out, sel["rings"], shoulder,
                                 _sub(cuff_centre, armhole), _sub(wrist, shoulder))
        out = rebuild_tube(out, sel["rings"], dist, L, sign, body_bvh, say=say, clear=clear)
        # SLEEVE-ONLY, after the rebuild: the armhole ring is not rebuilt, so measure and push only the
        # selected rings out of the limb. Never a conform - outside vertices are left where they are.
        out, _limb = clear_inside(out, sel["rings"], L, sign, body_bvh, clear=LIMB_CLEAR, say=say)
        row["limb_clear"] = _limb
        row.update({"ok": True, "rings": len(sel["rings"]), "turn_deg": rot["angle_deg"],
                    "rotated": rot["moved"], "stop": sel["stop"],
                    "armhole": list(armhole), "cuff_centre": list(cuff_centre),
                    "selection": sel["rings"], "dist": dist, "sign": sign})
        stats["sides"].append(row)
        if say is not None:
            say("      jacket sleeve %s: %d rings, %d verts selected, cuff %d verts, %s; "
                "axis turned %.1f deg, armhole %.4f m from the shoulder joint"
                % (sleeve["side"], len(sel["rings"]), sel["verts"], len(sleeve["loop"]), sel["stop"],
                   rot["angle_deg"], _length(_sub(armhole, shoulder))))
    stats["ok"] = len(stats["sides"]) == 2 and all(row["ok"] for row in stats["sides"])
    return [_same(points[i], out[i]) for i in range(n)], stats


def reseat_tube(points, stats, L, body_bvh=None, say=None, clear=CLEAR):
    """Rebuild the selected bands on the FINAL positions after conform/clearance, then re-measure tips.

    The pre-conform rebuild gives the conform a tube to work on; this second pass exists because the
    reverted code measured 0/0 inside only when the band rebuild ran after the conform family. It moves
    the same selected rings and leaves the torso untouched.
    """
    out = list(points)
    for row in stats.get("sides") or []:
        if not row.get("ok") or not row.get("selection"):
            continue
        out = rebuild_tube(out, row["selection"], row["dist"], L, row["sign"], body_bvh,
                           say=say, clear=clear)
        out, _limb = clear_inside(out, row["selection"], L, row["sign"], body_bvh,
                                  clear=LIMB_CLEAR, say=say)
        row["limb_clear"] = _limb
    out = [_same(points[i], out[i]) for i in range(len(points))]
    tip_errors(out, stats)
    return out, stats



def seat_cuffs(points, stats, tris, rings=3):
    """Translate each cuff ring (fading over `rings` graph rings) onto its wrist after clearance passes."""
    adjacency, _edge_use = graph(tris, len(points))
    worst = 0.0
    for row in stats.get("sides") or []:
        idx = row.get("cuff_indices") or []
        if not row.get("ok") or not idx:
            continue
        delta = _sub(_xyz(row["wrist"]), _centroid(points, idx))
        if _length(delta) < 1e-6:
            continue
        worst = max(worst, _length(delta))
        level = {i: 0 for i in idx}
        frontier = list(idx)
        for depth in range(1, rings + 1):
            nxt = []
            for v in frontier:
                for n in adjacency[v]:
                    if n not in level:
                        level[n] = depth
                        nxt.append(n)
            frontier = nxt
        for i, depth in level.items():
            w = 1.0 - float(depth) / float(rings + 1)
            points[i] = _same(points[i], _add(_xyz(points[i]), _mul(delta, w)))
    return worst


def tip_errors(points, stats):
    """Cuff-centre -> wrist error on the FINAL positions, in place."""
    for row in stats.get("sides") or []:
        idx = row.get("cuff_indices") or []
        if not row.get("ok") or not idx:
            continue
        row["tip_err"] = _length(_sub(_centroid(points, idx), _xyz(row["wrist"])))
    return stats
