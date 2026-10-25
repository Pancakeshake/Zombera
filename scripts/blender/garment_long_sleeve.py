"""Put a LONG sleeve on the arm BEFORE the conform, bending at the elbow.

MEASURED REASON THIS EXISTS (artifacts/long-sleeves, source `build231/03-assemble`, read by `diag_loops.py`).
Long_shirt is a long-sleeved shirt whose source cuffs are real boundary loops: 21 verts, mean radius
**0.0346 m**, centred **|x-c| 0.449 m**, and it is authored A-posed at **56.69 deg** below horizontal while
the male body arm is at **41.63 deg**. `size_from="openings"` puts its torso right (hem at the waist, 19/20),
but `sleeve_fit="rigid"` cannot recover the sleeves:

  * rigid runs AFTER the conform. By then this thin cloth sleeve has been flattened onto the hip: its cuff
    loop measures **r 0.0103 m at |x-c| 0.283 m** instead of 0.0346 / 0.449, and the walk keeps only **2
    bands on the male left** (axis kink **42.7 deg**) and **12 on the male right**, the top ring **0.083 m**
    from the cuff. Rigid then scales that lower-sleeve stub by **x5.58**, pins its rim on the wrist and
    leaves the upper arm bare. SWAT (the control) walks **16 bands**, 0.770 m, to armhole radius 0.205 m -
    its thick tactical tube survives the conform, which is why the same code is 22/22 there.

So the pass runs BEFORE the conform, while the tube still measures 0.0346 m, and leaves the torso alone. It
is the "arm" mode of `sleeve_fit`, DEFAULT OFF: only a row that says `sleeve_fit="arm"` reaches it, and no
other garment's bytes change. Vertices only - count, order, faces and UVs are unchanged. Per sleeve: pick
the cuff loop; walk rings cuff -> armhole; map the sleeve's arc onto `wrist -> elbow -> armhole ring` (so the
axis follows BOTH arm bones and the elbow bends); scale along the path (`dest_len / src_len`) and grow a ring
radially ONLY where it is narrower than the measured limb + 12 mm, as a similarity about the path point.
The armhole ring is weighted 0, so the seam stays on the shoulder; the conform / clearance passes follow.
"""

import math

from mathutils import Vector

# Guards: a garment with no cuff (a closed jacket) is refused rather than fitted from a pocket or a front hem.
CUFF_MIN_VERTS = 8
CUFF_MIN_RADIUS = 0.010
CUFF_MAX_RADIUS = 0.090
CUFF_OUTBOARD = 0.25          # share of the garment x-span a cuff must sit outboard of centre
MIN_BANDS = 5                 # fewer rings is not a tube
MAX_BANDS = 80
RING_WIDTH_GAIN = 1.7         # a ring this much wider than the cuff has reached the torso
RADIUS_GAIN = 3.2             # ... or one this much wider
SHOULDER_STEP = 0.002         # m; a ring this much FARTHER from the shoulder than the last = past the armhole
RAMP_SHARE = 0.55             # the ramp may cover at most this much of the sleeve; the cuff keeps weight 1
CUFF_CLEAR = 0.012            # m the sleeve ring must stand off the measured limb section
RADIAL_GROW_MAX = 2.00        # a ring narrower than the limb may open by at most 2x (similarity about the path)
MIN_AXIAL, MAX_AXIAL = 0.55, 2.60


def _say(say, message):
    if say is not None:
        say(message)


def _ring(points, members):
    centre = sum((points[i] for i in members), Vector()) / float(len(members))
    radius = sum((points[i] - centre).length for i in members) / float(len(members))
    return centre, radius


def pick_cuffs(points, loops, centre_x):
    """([{side, sign, loop, centre, radius}], reasons) for the most lateral cuff loop on each side."""
    xs = [p.x for p in points]
    x_span = max(xs) - min(xs)
    picked, reasons = [], []
    for sign, side in ((1.0, "left"), (-1.0, "right")):
        pool = []
        for loop in loops:
            if len(loop) < CUFF_MIN_VERTS:
                continue
            centre, radius = _ring(points, loop)
            offset = (centre.x - centre_x) * sign
            if offset <= CUFF_OUTBOARD * x_span:
                continue
            if not CUFF_MIN_RADIUS <= radius <= CUFF_MAX_RADIUS:
                continue
            pool.append((offset, loop, centre, radius))
        if not pool:
            reasons.append("%s: no cuff-sized boundary loop outboard of %.0f%% of the x-span"
                           % (side, 100.0 * CUFF_OUTBOARD))
            continue
        offset, loop, centre, radius = max(pool, key=lambda row: row[0])
        picked.append({"side": side, "sign": sign, "loop": sorted(loop),
                       "centre": centre, "radius": radius})
    return picked, reasons


def walk_sleeve(points, adjacency, cuff, shoulder, max_bands=MAX_BANDS):
    """Rings from the cuff until the armhole. Returns (rings, centroids, radii, stop_reason)."""
    rings, centroids, radii = [], [], []
    seen = set(cuff)
    frontier = list(cuff)
    previous_d = None
    reason = "reached max bands"
    b = 0
    while frontier and b < max_bands:
        centre, radius = _ring(points, frontier)
        rings.append(sorted(frontier))
        centroids.append(centre)
        radii.append(radius)
        d = (centre - shoulder).length
        if b >= 2:
            if len(frontier) > RING_WIDTH_GAIN * len(cuff):
                reason = "ring is %.1fx the cuff width (torso)" % (len(frontier) / float(len(cuff)))
                break
            if radius > RADIUS_GAIN * radii[0]:
                reason = "ring radius %.4f m over %.1fx the cuff" % (radius, RADIUS_GAIN)
                break
            if previous_d is not None and d > previous_d - SHOULDER_STEP:
                reason = "ring passes the shoulder joint (%.4f -> %.4f m)" % (previous_d, d)
                break
        previous_d = d
        nxt = []
        for v in frontier:
            for n in adjacency[v]:
                if n not in seen:
                    seen.add(n)
                    nxt.append(n)
        frontier = nxt
        b += 1
    return rings, centroids, radii, reason


def _path_point(t, wrist, elbow, anchor):
    """Point at sleeve parameter t: 0 = cuff at the wrist, 1 = armhole at its own placed centroid.

    The returned axis points OUTWARD, from the armhole towards the cuff, because that is the direction the
    sleeve's own ring axes point (`centroids[b-1] - centroids[b+1]`). Returning the tangent of increasing t
    instead put the two axes 180 deg apart and measured a 162.4 deg turn on a sleeve that only has to turn
    ~57 deg - the destination frame was flipped inside out and the conform then dragged the cuff 0.32 m.
    """
    l1 = (elbow - wrist).length
    l2 = (anchor - elbow).length
    total = max(l1 + l2, 1e-6)
    s = max(0.0, min(1.0, t)) * total
    if s <= l1 and l1 > 1e-9:
        return wrist + (elbow - wrist) * (s / l1), (wrist - elbow).normalized(), total
    if l2 > 1e-9:
        return elbow + (anchor - elbow) * ((s - l1) / l2), (elbow - anchor).normalized(), total
    return wrist, (wrist - elbow).normalized(), total


def _placed_point(p, centre, src_axis, dst_point, dst_axis, axial, turn):
    v = turn @ (p - centre)
    along = v.dot(dst_axis)
    return dst_point + (v - dst_axis * along) + dst_axis * (along * axial)


def fit_sleeve(points, adjacency, dist, sleeve, rings, centroids, wrist, elbow, shoulder,
               body_bvh=None, say=None):
    """Map one walked sleeve onto wrist -> elbow -> its own armhole ring. Returns one stats row."""
    side = sleeve["side"]
    row = {"side": side, "ok": False, "reason": "", "cuff_loop": len(sleeve["loop"]),
           "cuff_indices": list(sleeve["loop"]), "bands": len(rings),
           "wrist": [wrist.x, wrist.y, wrist.z]}
    if len(rings) < MIN_BANDS:
        row["reason"] = "only %d band(s) survived the walk (%s)" % (len(rings), sleeve["stop"])
        return row, None
    source_len = sum((centroids[b + 1] - centroids[b]).length for b in range(len(rings) - 1))
    if source_len < 1e-6:
        row["reason"] = "the sleeve has no length along its own axis"
        return row, None
    anchor = centroids[-1]
    _p, _axis, dest_len = _path_point(1.0, wrist, elbow, anchor)
    axial = dest_len / source_len
    row.update({"source_len": source_len, "dest_len": dest_len, "axial": axial,
                "start_offset": (anchor - shoulder).length})
    if not MIN_AXIAL <= axial <= MAX_AXIAL:
        row["reason"] = ("sleeve %.3f m against an arm path %.3f m is x%.2f - not a sleeve-length mismatch "
                         "this path can close" % (source_len, dest_len, axial))
        return row, None
    # THE AUTHORED RING MAY BE NARROWER THAN THE LIMB IT NOW SITS ON, and every ring is sized below.
    g_armhole = sum(dist[i] for i in rings[-1]) / float(len(rings[-1]))
    ramp = max(1e-6, min(RAMP_SHARE * g_armhole, 0.20))
    src_axes = []
    for b in range(len(rings)):
        if b == 0:
            axis = centroids[0] - centroids[1]
        elif b == len(rings) - 1:
            axis = centroids[b - 1] - centroids[b]
        else:
            axis = centroids[b - 1] - centroids[b + 1]
        src_axes.append(axis.normalized() if axis.length > 1e-9 else (wrist - anchor).normalized())
    out, moved, turn_max = {}, 0, 0.0
    grow_max = 1.0
    for b, members in enumerate(rings):
        t = 1.0 - (g_armhole - sum(dist[i] for i in members) / float(len(members))) / max(1e-6, g_armhole)
        dst_point, dst_axis, _total = _path_point(t, wrist, elbow, anchor)
        # THE AUTHORED RING MAY BE NARROWER THAN THE LIMB IT SITS ON, so a ring is grown only if it is
        # narrower than the measured section + clearance, as a similarity about the path point (no shrink).
        ring_grow = 1.0
        if body_bvh is not None:
            import sleeve_landmark
            # `wrap_section` refuses a station where a ray misses or one runs past the median (torso crossing),
            # so a refused station keeps the faithful radius instead of ballooning (measured: x2.0 cap, 6%).
            section, _info = sleeve_landmark.wrap_section(body_bvh, dst_point, dst_axis)
            if section:
                ring_r = sum((points[i] - centroids[b]).length for i in members) / float(len(members))
                ring_grow = max(1.0, min(RADIAL_GROW_MAX, (section + CUFF_CLEAR) / max(ring_r, 1e-6)))
        grow_max = max(grow_max, ring_grow)
        turn = src_axes[b].rotation_difference(dst_axis)
        turn_max = max(turn_max, math.degrees(turn.angle))
        for i in members:
            gap = g_armhole - dist[i]
            w = min(1.0, max(0.0, gap / ramp))
            w = w * w * (3.0 - 2.0 * w)
            target = _placed_point(points[i], centroids[b], src_axes[b], dst_point, dst_axis, axial, turn)
            if ring_grow > 1.0:
                target = dst_point + (target - dst_point) * ring_grow
            out[i] = points[i] + (target - points[i]) * w
            moved += 1
    _say(say, "arm sleeve %s: %d bands, source %.4f m -> arm path %.4f m (axial x%.3f), turned up to %.1f deg, "
              "%d verts, ramp %.3f m, rings grown up to x%.3f against the body, armhole ring %.4f m from the "
              "shoulder joint"
         % (side, len(rings), source_len, dest_len, axial, turn_max, moved, ramp, grow_max,
            (anchor - shoulder).length))
    row.update({"ok": True, "moved": moved, "turn_deg": turn_max, "ramp": ramp,
                "radial_grow": grow_max, "selected": sorted(out.keys())})
    return row, out


def fit(points, tris, L, body_bvh=None, say=None):
    """Both sleeves. Returns (new_points, stats) with the same shape the landmark check reads."""
    import sleeve_landmark

    nverts = len(points)
    adjacency, edge_use = sleeve_landmark.graph(tris, nverts)
    loops = sleeve_landmark.boundary_loops(edge_use)
    centre_x = L.get("centre_x")
    if centre_x is None:
        xs = [p.x for p in points]
        centre_x = 0.5 * (min(xs) + max(xs))
    sleeves, reasons = pick_cuffs(points, loops, centre_x)
    stats = {"ok": False, "sides": [], "mode": "arm", "analyse": False}
    if not sleeves:
        _say(say, "arm sleeve: no cuff found (%s) - nothing moved" % "; ".join(reasons))
        return list(points), stats
    out = [p.copy() for p in points]
    for sleeve in sleeves:
        sign = sleeve["sign"]
        shoulder = L["left_arm"] if sign > 0 else L["right_arm"]
        elbow = L.get("left_elbow" if sign > 0 else "right_elbow")
        wrist = L["left_hand"] if sign > 0 else L["right_hand"]
        if elbow is None:
            elbow = (shoulder + wrist) * 0.5
        dist = sleeve_landmark.geodesic(adjacency, points, sleeve["loop"])
        rings, centroids, radii, reason = walk_sleeve(points, adjacency, sleeve["loop"], shoulder)
        sleeve["stop"] = reason
        row, moved = fit_sleeve(out, adjacency, dist, sleeve, rings, centroids, wrist, elbow, shoulder,
                                body_bvh=body_bvh, say=say)
        stats["sides"].append(row)
        if moved is not None:
            out = [moved.get(i, out[i]) for i in range(nverts)]
    stats["ok"] = len(stats["sides"]) == 2 and all(row["ok"] for row in stats["sides"])
    return out, stats


def seat_cuffs(points, stats, tris, rings=3):
    """Translate each cuff ring (fading over `rings` graph rings) onto its wrist; returns the worst move.

    THE LAST 0.03 m IS NOT THE WARP'S JOB. After the warp measured 0.0000 m, the torso-finishing passes
    that follow - neck levelling's `clear_penetration` and the face-centre clearance - moved the cuff end by
    0.05-0.13 m, because they are global clearance passes with no per-part mask. This re-seats the sleeve's
    own end so the check certifies the FINAL positions.
    """
    import sleeve_landmark

    adjacency, _edge_use = sleeve_landmark.graph(tris, len(points))
    worst = 0.0
    for row in stats.get("sides") or []:
        idx = row.get("cuff_indices") or []
        if not row.get("ok") or not idx:
            continue
        wrist = Vector(row["wrist"])
        centre = sum((points[i] for i in idx), Vector()) / float(len(idx))
        delta = wrist - centre
        if delta.length < 1e-6:
            continue
        worst = max(worst, delta.length)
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
            points[i] = points[i] + delta * w
    return worst

def tip_errors(points, stats):
    """Re-measure each sleeve's cuff-centre -> wrist error on the FINAL positions, in place."""
    for row in stats.get("sides") or []:
        idx = row.get("cuff_indices") or []
        wrist = row.get("wrist")
        if not row.get("ok") or not idx or wrist is None:
            continue
        centre = sum((points[i] for i in idx), Vector()) / float(len(idx))
        row["tip_err"] = (centre - Vector(wrist)).length
    return stats
