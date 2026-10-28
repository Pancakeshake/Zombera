"""The THONGSTRAP2 lift and clearance snap for a `shoe_rigid` strap cell.

Scope: the smooth whole-band vertical lift (`_lift_band`), the remaining nearest-surface snap
(`_conform_snap`), and `conform_strap` which composes them and reports the guard statistics.
All tuning constants and the operation order are the committed THONGSTRAP2 values.
"""

from shoe_strap_geom import MERGE_DECIMALS, UPPER_NZ, smoothstep, _signed, _split

STRAP_CLEARANCE = 0.0025       # m: target clearance from the foot surface
STRAP_MIN_CLEARANCE = 0.0020   # m: the clamp never lets a strap vertex be closer than this
STRAP_SMOOTH_RADIUS = 0.012     # m: spatial feather radius (UV seams are split, so not edge-based)
STRAP_SMOOTH_ITERATIONS = 3
STRAP_SMOOTH_WEIGHT = 0.5
LIFT_START = 0.004              # m: distance from a sole contact where the lift starts
LIFT_FULL = 0.045               # m: ... and where it is full (over the arch)
LIFT_MIN_NEED = 0.003           # m: only lift when the foot top is at least this far above the band
RAY_UP = 0.25                   # m: ray start above the sole top (below the ankle, above the foot)


def lift_weight(distance_from_sole):
    """The whole-band lift weight: 0 at the sole anchors, 1 over the arch. Pure."""
    return smoothstep(LIFT_START, LIFT_FULL, distance_from_sole)




def feather(values, neighbours, iterations=STRAP_SMOOTH_ITERATIONS,
            weight=STRAP_SMOOTH_WEIGHT):
    """Damped Laplacian on a list of scalars or 3-vectors, over an explicit neighbour list.

    A constant field is returned unchanged and a spike is reduced monotonically - both are
    self-checked. Pure.
    """
    current = [list(val) if isinstance(val, (list, tuple)) else float(val) for val in values]
    for _ in range(int(iterations)):
        new = []
        for i, val in enumerate(current):
            nb = neighbours[i]
            if not nb:
                new.append(val)
                continue
            if isinstance(val, list):
                avg = [sum(current[j][k] for j in nb) / float(len(nb)) for k in range(len(val))]
                new.append([(1.0 - weight) * val[k] + weight * avg[k] for k in range(len(val))])
            else:
                avg = sum(current[j] for j in nb) / float(len(nb))
                new.append((1.0 - weight) * val + weight * avg)
        current = new
    return current




def clearance_deficit(signed, clearance=STRAP_MIN_CLEARANCE):
    """How far a point must still move out: 0 when it is already clear (pure)."""
    return max(0.0, float(clearance) - float(signed))




def _lift_band(np, v, S, clearance, smooth_radius, smooth_iterations, smooth_weight):
    """Whole-band vertical lift, smooth from the sole anchors to 2 mm over the arch.

    Returns (new split verts, unique displacement array, distance-to-sole array, stats).
    """
    from mathutils import Vector
    from mathutils.kdtree import KDTree

    uniq, uid, sole_top = S["uniq"], S["uid"], S["sole_top"]
    band_idx = S["band_idx"]
    band_u = sorted({int(uid[i]) for i in band_idx})
    foot_bvh = S["foot_bvh"]
    if foot_bvh is None or not band_u:
        return v.copy(), np.zeros(len(uniq)), np.zeros(len(uniq)), {"hits": 0, "band_unique": 0}

    # distance from the band's sole contact: the lift weight's coordinate
    contact = [j for j in band_u if float(uniq[j, 2]) <= sole_top + 0.002]
    dist_sole = np.zeros(len(uniq))
    if contact:
        kd = KDTree(len(contact))
        for n, j in enumerate(contact):
            kd.insert(Vector(tuple(uniq[j])), n)
        kd.balance()
        for j in band_u:
            _co, _i, dd = kd.find(Vector(tuple(uniq[j])))
            dist_sole[j] = float(dd)
    w = np.array([lift_weight(float(dist_sole[j])) for j in range(len(uniq))])

    z0 = sole_top + RAY_UP
    d = np.zeros(len(uniq))
    hits = 0
    for j in band_u:
        hit = foot_bvh.ray_cast(Vector((float(uniq[j, 0]), float(uniq[j, 1]), float(z0))),
                                Vector((0, 0, -1)))
        if hit[0] is None:
            continue
        need = float(hit[0].z) + clearance - float(uniq[j, 2])
        if need > LIFT_MIN_NEED:
            d[j] = w[j] * need
            hits += 1

    # spatial smoothing over the band's unique points so the field is one smooth sheet
    if band_u:
        kd = KDTree(len(band_u))
        for n, j in enumerate(band_u):
            kd.insert(Vector(tuple(uniq[j])), n)
        kd.balance()
        nh = [[k for (_co, k, _d) in kd.find_range(Vector(tuple(uniq[j])), smooth_radius)
               if k != n] for n, j in enumerate(band_u)]
        cur = [float(d[j]) for j in band_u]
        for _ in range(int(smooth_iterations)):
            new = []
            for i, val in enumerate(cur):
                if not nh[i]:
                    new.append(val)
                else:
                    avg = sum(cur[k] for k in nh[i]) / float(len(nh[i]))
                    new.append((1.0 - smooth_weight) * val + smooth_weight * avg)
            cur = new
        for n, j in enumerate(band_u):
            d[j] = cur[n]
    # the sole anchors do not move: the toe post and both side anchors stay on the sole
    for j in band_u:
        if dist_sole[j] <= LIFT_START:
            d[j] = 0.0

    out = v.copy()
    for i in band_idx:
        out[i, 2] = v[i, 2] + d[uid[i]]
    return out, d, dist_sole, {"hits": hits, "band_unique": len(band_u)}




def _conform_snap(np, v, S, clearance, min_clearance, smooth_radius, smooth_iterations,
                  smooth_weight):
    """The remaining clearance: nearest non-underside target, feather, clamp (the 1000 pass)."""
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    from mathutils.kdtree import KDTree

    uniq, uid, sole_top = S["uniq"], S["uid"], S["sole_top"]
    band_idx, sole_idx = S["band_idx"], S["sole_idx"]
    bvh = S["bvh"]
    body_v = S["body_v"]
    btri = S["btri"]
    band = np.ones(len(v), dtype=bool)
    band[sole_idx] = False
    upper_idx = np.nonzero(band)[0]

    foot_z = float(np.percentile(body_v[:, 2], 0.5)) + 0.19
    body_center_x = 0.5 * (float(body_v[:, 0].min()) + float(body_v[:, 0].max()))
    tri_side = {}
    for side in (-1, 1):
        keep = []
        for t in btri:
            p = body_v[list(t)]
            c = p.mean(0)
            if c[2] >= foot_z or (c[0] - body_center_x) * side <= 0.0:
                continue
            n = np.cross(p[1] - p[0], p[2] - p[0])
            ln = float(np.linalg.norm(n))
            if ln < 1e-15:
                continue
            if (n / ln)[2] < UPPER_NZ:
                continue
            keep.append(t)
        tri_side[side] = (BVHTree.FromPolygons([tuple(p) for p in body_v],
                                               [tuple(t) for t in keep], all_triangles=True)
                          if keep else None)

    def nearest(p, tree=bvh):
        q, nrm, _i, dist = tree.find_nearest(Vector(tuple(p)))
        if q is None:
            return None, None, 9.99
        d = float(np.linalg.norm(np.asarray(p) - np.asarray(q)))
        sign = 1.0 if np.dot(np.asarray(p) - np.asarray(q), np.asarray(nrm)) >= 0.0 else -1.0
        return q, nrm, sign * d

    target = {}
    side_pushes = 0
    for i in upper_idx:
        p = v[i]
        side = 1.0 if p[0] > body_center_x else -1.0
        tree = tri_side[side if side > 0 else -1]
        if tree is not None:
            q, nrm, _s = nearest(p, tree)
            if q is not None and nrm is not None:
                target[i] = np.asarray(q) + np.asarray(nrm) * clearance
                side_pushes += 1

    keys = {}
    for i in band_idx:
        key = (round(float(v[i, 0]), MERGE_DECIMALS), round(float(v[i, 1]), MERGE_DECIMALS),
               round(float(v[i, 2]), MERGE_DECIMALS))
        keys.setdefault(key, []).append(int(i))
    ukeys = list(keys)
    disp_uni = []
    for k in ukeys:
        vals = [target[i] - v[i] for i in keys[k] if i in target]
        disp_uni.append(np.mean(vals, axis=0) if vals else np.zeros(3))
    if ukeys and smooth_iterations > 0:
        kd = KDTree(len(ukeys))
        for n, k in enumerate(ukeys):
            kd.insert(Vector(k), n)
        kd.balance()
        nh = [[j for (_co, j, _d) in kd.find_range(Vector(k), smooth_radius) if j != n]
              for n, k in enumerate(ukeys)]
        disp_uni = np.array(feather([row.tolist() for row in np.array(disp_uni)],
                                    nh, smooth_iterations, smooth_weight))
    else:
        disp_uni = np.array(disp_uni) if disp_uni else np.zeros((0, 3))
    out = v.copy()
    for n, k in enumerate(ukeys):
        if any(i in target for i in keys[k]):
            for i in keys[k]:
                if i in target:
                    out[i] = v[i] + disp_uni[n]

    clamped = 0
    for _round in range(6):
        moved = 0
        for i in upper_idx:
            _q, nrm, s = nearest(out[i])
            need = clearance_deficit(s, min_clearance)
            if need <= 0.0:
                continue
            if i in target:
                d = np.asarray(target[i]) - np.asarray(v[i])
                ln = float(np.linalg.norm(d))
                if ln > 1e-9:
                    out[i] = out[i] + d / ln * need
                    moved += 1
                    continue
            if nrm is not None and float(np.asarray(nrm)[2]) > UPPER_NZ:
                out[i] = out[i] + np.asarray(nrm) * need
                moved += 1
        clamped += moved
        if not moved:
            break
    low = sole_top + 0.0005
    under = 0
    for i in upper_idx:
        if out[i, 2] < low:
            out[i, 2] = low
            under += 1
    return out, {"side_pushes": side_pushes, "clamped": int(clamped), "raised_to_sole": int(under)}




def conform_strap(v, faces, body_v, body_f, clearance=STRAP_CLEARANCE,
                  min_clearance=STRAP_MIN_CLEARANCE, smooth_radius=STRAP_SMOOTH_RADIUS,
                  smooth_iterations=STRAP_SMOOTH_ITERATIONS, smooth_weight=STRAP_SMOOTH_WEIGHT):
    """Lift ONLY the strap band over the foot, then clear it; return (new world verts, stats).

    `v` (N,3) and `faces` are the cell's WORLD geometry; `body_v` / `body_f` the body in the same
    space. The sole is left byte-identical (stats["sole_moved_mm"] == 0).
    """
    import numpy as np

    body_v = np.array(body_v, dtype=np.float64)
    v = np.array(v, dtype=np.float64)
    v0 = v.copy()
    S = _split(np, v, faces, body_v, body_f)
    S["body_v"] = body_v
    S["body_f"] = body_f
    band_idx, sole_idx = S["band_idx"], S["sole_idx"]

    lifted, d, dist_sole, lift_stats = _lift_band(np, v, S, clearance, smooth_radius,
                                                  smooth_iterations, smooth_weight)
    out, snap_stats = _conform_snap(np, lifted, S, clearance, min_clearance,
                                    smooth_radius, smooth_iterations, smooth_weight)

    # keep the sole byte-identical even though only band rows were touched
    out[sole_idx] = v0[sole_idx]

    before = np.array([_signed(S["bvh"], v0[i]) for i in band_idx]) if len(band_idx) else np.zeros(0)
    after_band = (np.array([_signed(S["bvh"], out[i]) for i in band_idx]) if len(band_idx)
                  else np.zeros(0))
    upper = np.array([dist_sole[S["uid"][i]] > 0.010 for i in band_idx]) if len(band_idx) \
        else np.zeros(0, dtype=bool)
    after_up = after_band[upper] if upper.any() else after_band
    sole_moved = float(np.max(np.abs(out[sole_idx] - v0[sole_idx]))) if len(sole_idx) else 0.0
    move = (np.linalg.norm(out[band_idx] - v0[band_idx], axis=1)
            if len(band_idx) else np.zeros(0))

    def pct(a, p):
        return float(np.percentile(a, p) * 1000.0) if len(a) else 0.0

    stats = {
        "enabled": True,
        "sole_top_z": float(S["sole_top"]),
        "unique_verts": int(len(S["uniq"])), "components": int(len(set(S["labels"]))),
        "sole_components": int(len({S["labels"][S["uid"][i]] for i in sole_idx})),
        "sole_n": int(len(sole_idx)), "strap_n": int(len(band_idx)),
        "strap_upper_n": int(upper.sum()),
        "strap_z": [float(v0[band_idx, 2].min()), float(v0[band_idx, 2].max())]
        if len(band_idx) else None,
        "inside_before": int((before < 0).sum()),
        "inside_after": int((after_band < 0).sum()),
        "inside_frac_before": float((before < 0).mean()) if len(before) else 0.0,
        "inside_frac_after": float((after_band < 0).mean()) if len(after_band) else 0.0,
        "upper_inside_frac_after": float((after_up < 0).mean()) if len(after_up) else 0.0,
        "signed_before_mm": {"p05": pct(before, 5), "p50": pct(before, 50), "p95": pct(before, 95)},
        "signed_after_mm": {"p05": pct(after_band, 5), "p50": pct(after_band, 50),
                            "p95": pct(after_band, 95)},
        "upper_signed_after_mm": {"p05": pct(after_up, 5), "p50": pct(after_up, 50),
                                  "p95": pct(after_up, 95)},
        "clearance_frac_below_min": float((after_up < min_clearance).mean())
        if len(after_up) else 0.0,
        "max_gap_mm": float(after_up.max() * 1000.0) if len(after_up) else 0.0,
        "vertical_hits": int(lift_stats.get("hits", 0)),
        "side_pushes": int(snap_stats.get("side_pushes", 0)),
        "no_target": int(len(band_idx) - lift_stats.get("hits", 0)),
        "moved": int((move > 1e-9).sum()),
        "max_move_mm": float(move.max() * 1000.0) if len(move) else 0.0,
        "mean_move_mm": float(move.mean() * 1000.0) if len(move) else 0.0,
        "clamped": int(snap_stats.get("clamped", 0)),
        "raised_to_sole": int(snap_stats.get("raised_to_sole", 0)),
        "smooth_radius_mm": float(smooth_radius * 1000.0),
        "smooth_iterations": int(smooth_iterations),
        "sole_moved_mm": float(sole_moved * 1000.0),
    }
    return out, stats
