"""Strap-only lift + conform for a `shoe_rigid` cell (opt-in per registry row).

WHY THIS EXISTS. A rigid shoe placement gives the whole sandal ONE similarity. A flip-flop's sole
fits that way, but its authored thong band is built for a lower instep: on the UMA foot the whole
band ends up INSIDE the foot (measured build 399: 97 % of band vertices inside, median -19 mm), so
the worn render shows only the sole. Build 1000 pushed every band vertex to the nearest surface;
that got the numbers right (1.4 % inside) but destroyed the shape: the band wrapped the SIDES of
the foot at sole height and read as a scrappy patch, not a thong strap.

THE RULE (opt-in; the fit script only checks the row flag and calls `conform_strap`):
  1. SPLIT TOPOLOGICALLY, not by a z threshold: `split_by_uv` turns every UV seam into a duplicated
     vertex, so the cell has 336 disconnected islands. Merging exact positions restores the authored
     connectivity and gives exactly FOUR components here - one SOLE and one STRAP per foot. The
     sole is the component that carries the sandal's lowest z; `sole_top` is that component's max z.
  2. LIFT the whole band first, as one smooth field, so its arch is above the instep instead of
     inside the foot. The lift is weighted by the 3D distance from the band's sole contact points:
     0 at the toe post / side anchors (they stay on the sole), 1 over the arch. The target at each
     plan position is the foot's TOP surface (a downward ray started just above the foot, 0.25 m,
     NOT at body height - from 2 m the ray hits the torso). Only upward motion; the band is never
     pulled down. This keeps the band's Y plan shape and its thickness; it is NOT per-vertex
     nearest-surface snapping.
  3. SNAP the remaining clearance: any band vertex still closer than 2 mm to the foot's non-underside
     surface is pushed out along that target, then every vertex is clamped to a positive clearance
     and above the sole's top plane. The sole is never touched (asserted 0 mm).

Pure helpers at the top are exercised by `selfcheck.py` without bpy/numpy.
"""
import math
import os
import sys

STRAP_CLEARANCE = 0.0025       # m: target clearance from the foot surface
STRAP_MIN_CLEARANCE = 0.0020   # m: the clamp never lets a strap vertex be closer than this
STRAP_SOLE_EPS = 0.0015         # m: a band vertex this far above sole_top is conformed
STRAP_SMOOTH_RADIUS = 0.012     # m: spatial feather radius (UV seams are split, so not edge-based)
STRAP_SMOOTH_ITERATIONS = 3
STRAP_SMOOTH_WEIGHT = 0.5
STRAP_FLAG = "strap_conform"
SOLE_MIN_BAND = 0.002           # m: a component whose min z is this close to the sandal's is a sole
MERGE_DECIMALS = 7              # exact-position merge; split_by_uv copies coordinates verbatim
UPPER_NZ = -0.25                # a body face above this world normal z is not the foot's underside
FOOT_Z = 0.20                   # m: vertices/triangles below this are the foot, not the leg/torso
LIFT_START = 0.004              # m: distance from a sole contact where the lift starts
LIFT_FULL = 0.045               # m: ... and where it is full (over the arch)
LIFT_MIN_NEED = 0.003           # m: only lift when the foot top is at least this far above the band
RAY_UP = 0.25                   # m: ray start above the sole top (below the ankle, above the foot)


def merge_positions(v, faces, decimals=MERGE_DECIMALS):
    """Merge the UV-split cell back to the authored geometry (pure).

    Returns (unique points, faces in unique indices, split->unique index, labels per unique vertex).
    `labels` are connected-component ids.
    """
    keys = {}
    uniq = []
    index = []
    for p in v:
        k = tuple(round(float(c), int(decimals)) for c in p[:3])
        if k not in keys:
            keys[k] = len(uniq)
            uniq.append(k)
        index.append(keys[k])
    ufaces = [[index[i] for i in f] for f in faces]
    parent = list(range(len(uniq)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for f in ufaces:
        root = find(f[0])
        for i in f[1:]:
            r = find(i)
            if r != root:
                parent[r] = root
                root = find(root)
    labels = [find(i) for i in range(len(uniq))]
    return uniq, ufaces, index, labels


def sole_labels(unique, labels, band=SOLE_MIN_BAND):
    """The component label(s) that carry the sandal's lowest z: the sole (one per foot). Pure."""
    if not unique:
        return set()
    zmin = min(float(p[2]) for p in unique)
    return {labels[i] for i, p in enumerate(unique) if float(p[2]) <= zmin + float(band)}


def sole_top_z(unique, labels, soles):
    """Max z among the sole components: the plane the strap must stay on top of. Pure."""
    zs = [float(p[2]) for i, p in enumerate(unique) if labels[i] in soles]
    return max(zs) if zs else 0.0


def strap_mask(z_values, sole_top, eps=STRAP_SOLE_EPS):
    """True above the sole's top plane (+eps): the part of the band to conform (pure)."""
    cut = float(sole_top) + float(eps)
    return [float(z) > cut for z in z_values]


def smoothstep(lo, hi, x):
    """0 below `lo`, 1 above `hi`, C1 in between. Pure."""
    span = float(hi) - float(lo)
    if span <= 0.0:
        return 1.0 if float(x) >= float(hi) else 0.0
    t = (float(x) - float(lo)) / span
    t = 0.0 if t < 0.0 else (1.0 if t > 1.0 else t)
    return t * t * (3.0 - 2.0 * t)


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


def junction_offsets(clearance, thick):
    """(bottom, top) offsets of the junction patch from the skin (pure).

    The junction is NOT a prism standing on the foot: its top and bottom layers follow the skin at
    the same clearance/thickness the arms have, so the three branches meet in a low saddle.
    """
    return float(clearance), float(clearance) + float(thick)


def cap_metric(signed_mm, is_cap):
    """Visible / sunk-end-cap split of signed distances in mm (pure).

    The end caps are the three 8-gon rings that sink into the sole; they are the only geometry
    allowed inside the foot, so they are reported separately and NEVER folded into the visible
    fraction the `>2 % inside` guard reads.
    """
    vis = [float(s) for s, c in zip(signed_mm, is_cap) if not c]
    cap = [float(s) for s, c in zip(signed_mm, is_cap) if c]

    def pct(vals, q):
        if not vals:
            return 0.0
        ordered = sorted(vals)
        k = int(round((len(ordered) - 1) * float(q)))
        return float(ordered[max(0, min(len(ordered) - 1, k))])

    return {
        "visible_n": int(len(vis)),
        "visible_inside_frac": (sum(1 for s in vis if s < 0.0) / float(len(vis))) if vis else 0.0,
        "visible_p05": pct(vis, 0.05), "visible_p50": pct(vis, 0.50),
        "visible_p95": pct(vis, 0.95),
        "visible_min": min(vis) if vis else 0.0,
        "visible_max": max(vis) if vis else 0.0,
        "cap_n": int(len(cap)),
        "cap_inside_frac": (sum(1 for s in cap if s < 0.0) / float(len(cap))) if cap else 0.0,
        "cap_min": min(cap) if cap else 0.0,
    }


def max_in_mask(values, mask):
    """Max of `values` where `mask` is true (0 when empty). Pure."""
    vals = [float(v) for v, m in zip(values, mask) if m]
    return max(vals) if vals else 0.0


def row_flag(item, registry=None):
    """True only when the registry row opts in (`strap_conform=True`; Black_Thongs today)."""
    if registry is None:
        here = os.path.dirname(os.path.abspath(__file__))
        reg = os.path.join(os.path.dirname(here), "complete-asset")
        if reg not in sys.path:
            sys.path.insert(0, reg)
        import items as registry  # noqa: WPS433 - lazy so selfcheck can pass a fake registry
    return (registry.resolve(item) or {}).get(STRAP_FLAG) is True


# --------------------------------------------------------------------------------------- geometry
def _tris(faces):
    out = []
    for f in faces:
        for k in range(1, len(f) - 1):
            out.append((int(f[0]), int(f[k]), int(f[k + 1])))
    return out


def _split(_np, v, faces, body_v, body_f):
    """Common split: unique points, labels, sole mask and the body trees."""
    from mathutils.bvhtree import BVHTree

    uniq_pts, _ufaces, split_of, labels = merge_positions(v.tolist(), faces)
    soles = sole_labels(uniq_pts, labels)
    sole_top = sole_top_z(uniq_pts, labels, soles)
    lab = _np.array(labels)
    uid = _np.array(split_of)
    is_sole = _np.array([lab[i] in soles for i in uid], dtype=bool)
    band_idx = _np.nonzero(~is_sole)[0]
    sole_idx = _np.nonzero(is_sole)[0]
    btri = _tris(body_f)
    bvh = BVHTree.FromPolygons([tuple(p) for p in body_v], [tuple(t) for t in btri],
                               all_triangles=True)
    foot_tri = [t for t in btri if all(float(body_v[i, 2]) <= FOOT_Z for i in t)]
    foot_bvh = BVHTree.FromPolygons([tuple(p) for p in body_v], [tuple(t) for t in foot_tri],
                                    all_triangles=True) if foot_tri else None
    return {
        "uniq": _np.array(uniq_pts, dtype=_np.float64), "labels": lab, "uid": uid,
        "sole_top": float(sole_top), "band_idx": band_idx, "sole_idx": sole_idx,
        "bvh": bvh, "foot_bvh": foot_bvh, "btri": btri,
    }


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


def _signed(bvh, p):
    """Signed distance to the body (positive outside), same rule as the fit's measurements."""
    import numpy as np
    from mathutils import Vector

    q, nrm, _i, dist = bvh.find_nearest(Vector(tuple(p)))
    if q is None:
        return 9.99
    s = -float(dist) if np.dot(np.asarray(p) - np.asarray(q), np.asarray(nrm)) < 0 else float(dist)
    return s


# ================================================================= Y-BAND (built from scratch, per foot)
# The authored thong band is a low, wide upper built for a much lower instep: measured on build 399
# it is 92 % inside the foot and 3.1x too low to be fixed by ANY whole-band transform (THONGSTRAP2).
# `strap_conform="yband"` therefore DELETES the authored band component(s) and builds a clean swept
# Y-strap per foot: three branches from a junction over the mid-instep - one to the toe post between
# the big and second toe, two to the medial/lateral sole edges at mid-foot. The sole is untouched.
YB_MODE = "yband"
YB_WIDTH = 0.0135            # m: strap width (12-15 mm spec)
YB_THICK = 0.003             # m: strap thickness
YB_BEVEL = 0.0009            # m: bevel on the cross-section's long edges
YB_CLEAR = 0.0020            # m: bottom surface 2 mm above the skin
YB_MIN_CLEAR = 0.0010        # m: never closer than 1 mm
YB_SINK = 0.0015             # m: the ends sink this far INTO the sole top
YB_RINGS = 10                # segments per branch
YB_JUNCTION_FRAC = 0.56      # junction u as a fraction of the foot length
YB_SIDE_FRAC = 0.60          # side anchors' u as a fraction of the foot length
YB_TOE_BACK = 0.035          # m: toe post this far behind the toe tips
YB_EDGE_BAND = 0.035         # m: sole-edge search half-width around YB_SIDE_FRAC
YB_GAP_BIN = 0.002           # m: toe-gap histogram bin
YB_GAP_MIN = 0.004           # m: smallest accepted inter-toe gap
YB_UV_INSET = 0.12           # keep the UV patch inside the authored island
YB_SIDE_INSET = 0.0008       # m: side anchor sits this far INSIDE the sole's plan rim
YB_SIDE_SKIN = 0.0010        # m: visible end of a side arm this far above the local sole top
YB_VIS_OUT = 0.0010          # m: visible end this far OUTSIDE the foot's silhouette
YB_REPAIR_CLEAR = 0.00125    # m: repair floor for VISIBLE strap vertices (p05 >= 1 mm)
YB_REPAIR_ROUNDS = 8         # repair sweeps


def mode(item, registry=None):
    """The row's strap mode: False/None, True, or "yband" (lazy registry read)."""
    if registry is None:
        here = os.path.dirname(os.path.abspath(__file__))
        reg = os.path.join(os.path.dirname(here), "complete-asset")
        if reg not in sys.path:
            sys.path.insert(0, reg)
        import items as registry  # noqa: WPS433
    return (registry.resolve(item) or {}).get(STRAP_FLAG) or False


def octagon(half_w=YB_WIDTH * 0.5, half_t=YB_THICK * 0.5, bevel=YB_BEVEL):
    """A closed, bevelled strap cross-section in (s, n): +n is away from the skin. Pure."""
    b = min(float(bevel), half_w * 0.45, half_t * 0.45)
    return [(-half_w, half_t - b), (-half_w + b, half_t), (half_w - b, half_t),
            (half_w, half_t - b), (half_w, -half_t + b), (half_w - b, -half_t),
            (-half_w + b, -half_t), (-half_w, -half_t + b)]


def toe_gap(w_values, bin_w=YB_GAP_BIN, min_gap=YB_GAP_MIN):
    """The w of the FIRST inter-toe gap after the big toe, from a toe-region point set. Pure.

    The big toe is the first occupied run of `bin_w` bins from the medial (low-w) end; the gap after
    it is the next empty run at least `min_gap` wide. Returns None when the set cannot show it.
    """
    if not w_values:
        return None
    lo, hi = min(w_values), max(w_values)
    if hi - lo < 3 * bin_w:
        return None
    n = int(math.floor((hi - lo) / bin_w)) + 1
    counts = [0] * n
    for w in w_values:
        k = int(math.floor((w - lo) / bin_w))
        if 0 <= k < n:
            counts[k] += 1
    i = 0
    while i < n and counts[i] == 0:      # leading empty bins are outside the toe set
        i += 1
    while i < n and counts[i] > 0:       # the big toe
        i += 1
    start = i
    while i < n and counts[i] == 0:      # the gap between the big and second toe
        i += 1
    if start == 0 or i >= n:
        return None
    if (i - start) * bin_w < min_gap:
        return None
    return lo + 0.5 * (start + i) * bin_w


def crotch_point(j2, d_i, d_j, half_w=YB_WIDTH * 0.5):
    """2D: where the inner edges of two adjacent arms meet (the Y's concave corner). Pure."""
    bx, by = float(d_i[0]) + float(d_j[0]), float(d_i[1]) + float(d_j[1])
    ln = math.hypot(bx, by)
    if ln < 1e-9:
        return None
    cross = float(d_i[0]) * float(d_j[1]) - float(d_i[1]) * float(d_j[0])
    sin_half = abs(cross) / ln            # = sin(theta/2) for two unit directors
    sin_half = max(sin_half, 1e-6)
    r = min(float(half_w) / sin_half, 3.0 * float(half_w))
    return (float(j2[0]) + r * bx / ln, float(j2[1]) + r * by / ln)


def uv_patch(uv, faces, keep):
    """Largest authored UV island's bbox among `keep` triangles, inset. Pure.

    Returns (a0, a1, b0, b1, along_u): the strap's "along" coordinate runs on the island's longer
    UV axis, "across" on a centred 40 % slice of the shorter one.
    """
    def key(local):
        return (round(float(local[0]), 6), round(float(local[1]), 6))

    tris = []
    for f in faces:
        if not all(keep[i] for i in f):
            continue
        for k in range(1, len(f) - 1):
            tris.append((key(uv[f[0]]), key(uv[f[k]]), key(uv[f[k + 1]])))
    if not tris:
        return (0.0, 1.0, 0.0, 1.0, True)
    nodes = {}
    for t in tris:
        for k in t:
            nodes.setdefault(k, len(nodes))
    parent = {i: i for i in range(len(nodes))}

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for t in tris:
        r = find(nodes[t[0]])
        for k in t[1:]:
            q = find(nodes[k])
            if q != r:
                parent[q] = r
    groups = {}
    for t in tris:
        groups.setdefault(find(nodes[t[0]]), []).append(t)
    best = max(groups.values(), key=len)
    us = [p[0] for t in best for p in t]
    vs = [p[1] for t in best for p in t]
    u0, u1, v0, v1 = min(us), max(us), min(vs), max(vs)
    du, dv = u1 - u0, v1 - v0
    ins = YB_UV_INSET
    if du >= dv:
        return (u0 + du * ins, u1 - du * ins, v0 + dv * 0.30, v0 + dv * 0.70, True)
    return (v0 + dv * ins, v1 - dv * ins, u0 + du * 0.30, u0 + du * 0.70, False)


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _norm(a):
    ln = math.sqrt(_dot(a, a))
    return (a[0] / ln, a[1] / ln, a[2] / ln) if ln > 1e-12 else (0.0, 0.0, 1.0)


def _add(a, b, k=1.0):
    return (a[0] + b[0] * k, a[1] + b[1] * k, a[2] + b[2] * k)


def arm_guide(c, p0, p1, t):
    """Spherical arc from p0 to p1 about `c` (a point inside the foot), radius lerped. Pure."""
    v0 = (p0[0] - c[0], p0[1] - c[1], p0[2] - c[2])
    v1 = (p1[0] - c[0], p1[1] - c[1], p1[2] - c[2])
    n0, n1 = _norm(v0), _norm(v1)
    ang = math.acos(max(-1.0, min(1.0, _dot(n0, n1))))
    if ang < 1e-4:
        d = n1
    else:
        s = math.sin(ang)
        w0, w1 = math.sin((1.0 - t) * ang) / s, math.sin(t * ang) / s
        d = _norm((n0[0] * w0 + n1[0] * w1, n0[1] * w0 + n1[1] * w1, n0[2] * w0 + n1[2] * w1))
    r0 = math.sqrt(_dot(v0, v0))
    r1 = math.sqrt(_dot(v1, v1))
    r = r0 + (r1 - r0) * t
    return (c[0] + d[0] * r, c[1] + d[1] * r, c[2] + d[2] * r)


def _foot_box_mask(pts, a, b, fr, margin=0.08, z_hi=0.25):
    """A per-foot box in the foot frame: one foot's points, independent of body centring.

    The female body is T-posed and parked off-centre, so a body-centre x split does NOT separate
    the two feet; this box does, and the other foot is metres away in (u, w).
    """
    import numpy as np
    u = pts[:, 0] * a[0] + pts[:, 1] * a[1]
    w = pts[:, 0] * b[0] + pts[:, 1] * b[1]
    u0, u1 = float(fr["u0"]), float(fr["u1"])
    w0, width = float(fr["w0"]), float(fr["width"])
    return ((pts[:, 2] <= z_hi) & (u >= u0 - margin) & (u <= u1 + margin)
            & (w >= w0 - 0.05) & (w <= w0 + width + 0.05))


def _upper_bvh(pts, tris, a, b, fr, z_hi=0.25):
    """BVH of ONE foot's non-plantar triangles: the surface the strap is allowed to follow."""
    from mathutils.bvhtree import BVHTree
    u0, u1 = float(fr["u0"]), float(fr["u1"])
    w0, width = float(fr["w0"]), float(fr["width"])
    keep = []
    for t in tris:
        c = (pts[t[0]] + pts[t[1]] + pts[t[2]]) / 3.0
        cu, cw = float(c[0] * a[0] + c[1] * a[1]), float(c[0] * b[0] + c[1] * b[1])
        if c[2] > z_hi or cu < u0 - 0.10 or cu > u1 + 0.12:
            continue
        if cw < w0 - 0.06 or cw > w0 + width + 0.06:
            continue
        n = _cross(pts[t[1]] - pts[t[0]], pts[t[2]] - pts[t[0]])
        ln = math.sqrt(float(_dot(n, n)))
        if ln < 1e-12 or float(n[2]) / ln < UPPER_NZ:
            continue
        keep.append(t)
    if not keep:
        return None
    return BVHTree.FromPolygons([tuple(p) for p in pts], [tuple(int(i) for i in t) for t in keep],
                                all_triangles=True)


def build_yband_side(block_v, block_uv, block_f, body_v, body_f, fr, cen_x, sign,
                     width=YB_WIDTH, thick=YB_THICK, bevel=YB_BEVEL,
                     clearance=YB_CLEAR, min_clear=YB_MIN_CLEAR, sink=YB_SINK,
                     rings=YB_RINGS):
    """Replace ONE foot's authored band with a swept Y-strap; keep its sole byte-identical.

    `block_v` / `block_uv` / `block_f` are this foot's world geometry (UV-split, as `build_cell`
    holds it); `fr` is that foot's frame (`foot_frames`), `sign` the x side (-1/+1), `cen_x` the
    body's x centre. Returns (verts, uv, faces, stats) for the new block: sole first (unchanged),
    then the strap. bpy/numpy part; the pure decision rules above are self-checked.
    """
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree
    import numpy as np

    P = np.array(block_v, dtype=np.float64)
    UV = np.array(block_uv, dtype=np.float64)
    uq, _uf, split_of, labels = merge_positions(P.tolist(), block_f)
    lab = np.array(labels)
    uid = np.array(split_of)
    soles = sole_labels(uq, labels)
    sole_top = float(sole_top_z(uq, labels, soles))
    is_sole_v = np.array([lab[uid[i]] in soles for i in range(len(P))], dtype=bool)
    sole_faces = [[int(i) for i in f] for f in block_f if all(is_sole_v[i] for i in f)]
    keep_v = np.nonzero(is_sole_v)[0]
    remap = {int(v): j for j, v in enumerate(keep_v)}
    sole_f = [[remap[i] for i in f] for f in sole_faces]
    sole_v = P[keep_v].copy()
    sole_uv = UV[keep_v].copy()

    a = np.array(fr["a"], dtype=np.float64)
    b = np.array(fr["b"], dtype=np.float64)
    up = np.array([0.0, 0.0, 1.0])
    u0, u1, flen = float(fr["u0"]), float(fr["u1"]), float(fr["len"])
    z0, instep = float(fr["z0"]), float(fr["instep"])
    half_t = 0.5 * thick

    def uw(p):
        return float(np.dot(p, a)), float(np.dot(p, b))

    def world(u, w, z):
        p = a * float(u) + b * float(w)
        return np.array([p[0], p[1], float(z)])

    # --- foot surface on THIS side (upper only: never the plantar surface) --------------------
    bv = np.asarray(body_v, dtype=np.float64)
    btri = _tris(body_f)
    box = _foot_box_mask(bv, a, b, fr)
    fpts = bv[box]
    upper = _upper_bvh(bv, btri, a, b, fr, z_hi=0.25)
    side_tri = [t for t in btri if box[t[0]] and box[t[1]] and box[t[2]]]
    body_bvh = BVHTree.FromPolygons([tuple(p) for p in bv], [tuple(int(i) for i in t) for t in side_tri],
                                    all_triangles=True) if side_tri else None
    if upper is None:
        return P, UV, block_f, {"enabled": True, "error": "no upper foot surface"}

    # --- anchors ------------------------------------------------------------------------------
    # The sole's TOP must be measured LOCALLY: `sole_top` is the max over the whole sole (the heel),
    # and at mid-foot the sole top is several mm lower. Anchoring to the global plane left the old
    # side anchors floating above the sole and (worse) inside the foot.
    sole_uni = np.array([uq[i] for i in range(len(uq)) if lab[i] in soles])
    sole_bvh = BVHTree.FromPolygons([tuple(p) for p in sole_v],
                                    [tuple(int(i) for i in f) for f in sole_f],
                                    all_triangles=True) if sole_f else None

    def ray_down(bvh, p, z_hi):
        hit = bvh.ray_cast(Vector((float(p[0]), float(p[1]), float(z_hi))), Vector((0, 0, -1)))
        return None if hit[0] is None else float(hit[0].z)

    def local_sole_top(u, w):
        if sole_bvh is None:
            return sole_top
        z = ray_down(sole_bvh, world(u, w, 0.0), sole_top + 0.05)
        return sole_top if z is None else z

    def sole_rim(u, out_sign, band=YB_EDGE_BAND):
        """The sole's outermost TOP point near `u`, plus its local top z. out_sign -1/+1 = low/high w."""
        su = sole_uni @ a
        sel = np.abs(su - u) <= band
        if sel.sum() < 4:
            sel = np.abs(su - u) <= 2.5 * band
        sw = sole_uni[sel] @ b
        if not len(sw) or sole_bvh is None:
            return None
        edge = float(sw.min()) if out_sign < 0 else float(sw.max())
        step = 0.00025
        for i in range(41):
            w = edge + out_sign * (0.006 - i * step)     # 6 mm outside -> 4 mm inside
            z = ray_down(sole_bvh, world(u, w, 0.0), sole_top + 0.05)
            if z is not None:
                return float(w), float(z)
        return None

    toe_sel = (np.array([uw(p)[0] for p in fpts]) > u1 - 0.060) & (fpts[:, 2] < z0 + 0.035)
    toe_pts = fpts[toe_sel]
    toe_w = toe_gap([uw(p)[1] for p in toe_pts]) if len(toe_pts) else None
    if toe_w is None:
        toe_w = float(fr["w0"]) + 0.32 * float(fr["width"])
    u_toe = u1 - YB_TOE_BACK
    z_toe = local_sole_top(u_toe, toe_w)
    a_toe = world(u_toe, toe_w, z_toe - sink)

    # --- side arms: two ends each -------------------------------------------------------------
    # `a_sole` is the sunk end cap on the sole's top rim (inside the plan outline). `a_skin` is the
    # last VISIBLE ring, on the foot's silhouette just above the local sole top; the arm goes down
    # the side of the foot to it and the short hidden tail from a_skin to a_sole is the sunk cap.
    u_mid = u0 + YB_SIDE_FRAC * flen
    med_rim = sole_rim(u_mid, -1.0)
    lat_rim = sole_rim(u_mid, +1.0)
    su = sole_uni @ a
    sw = sole_uni @ b
    sel = np.abs(su - u_mid) <= YB_EDGE_BAND
    if sel.sum() < 4:
        sel = np.abs(su - u_mid) <= 2.5 * YB_EDGE_BAND
    med_w = med_rim[0] if med_rim else float(sw[sel].min())
    lat_w = lat_rim[0] if lat_rim else float(sw[sel].max())
    z_med = med_rim[1] if med_rim else sole_top
    z_lat = lat_rim[1] if lat_rim else sole_top
    w_med = med_w + YB_SIDE_INSET          # inboard (towards the sole centre)
    w_lat = lat_w - YB_SIDE_INSET
    a_med = world(u_mid, w_med, local_sole_top(u_mid, w_med) - sink)
    a_lat = world(u_mid, w_lat, local_sole_top(u_mid, w_lat) - sink)

    def side_visible(u, out_sign, z):
        """Outermost skin point at (u, z), pushed OUT by clearance + half a strap thickness."""
        lo = float(fr["w0"]) - 0.08
        hi = float(fr["w0"]) + float(fr["width"]) + 0.08
        w0_out = lo if out_sign < 0 else hi
        dirv = -out_sign * b
        start = world(u, w0_out, z)
        hit = body_bvh.ray_cast(Vector((float(start[0]), float(start[1]), float(z))),
                                Vector(tuple(dirv)), 0.6)
        if hit[0] is None:
            return None
        q = np.array(hit[0], dtype=np.float64)
        return q + b * (out_sign * (clearance + half_t) + out_sign * YB_VIS_OUT)

    a_vis_med = side_visible(u_mid, -1.0, z_med + YB_SIDE_SKIN)
    a_vis_lat = side_visible(u_mid, +1.0, z_lat + YB_SIDE_SKIN)
    if a_vis_med is None:
        a_vis_med = world(u_mid, med_w - 0.030, z_med + YB_SIDE_SKIN)
    if a_vis_lat is None:
        a_vis_lat = world(u_mid, lat_w + 0.030, z_lat + YB_SIDE_SKIN)

    u_j = u0 + YB_JUNCTION_FRAC * flen
    w_j = float(fr["w0"]) + 0.5 * float(fr["width"])
    hit = upper.ray_cast(Vector((world(u_j, w_j, 0.0)[0], world(u_j, w_j, 0.0)[1],
                                 float(z0) + 0.45)), Vector((0, 0, -1)))
    if hit[0] is None:
        z_j = z0 + instep
        n_j = up
    else:
        z_j = float(hit[0].z)
        n_j = np.array(hit[1], dtype=np.float64) if hit[1] is not None else up
        if n_j[2] < 0.3:
            n_j = up
    n_j = n_j / max(float(np.linalg.norm(n_j)), 1e-9)
    J = world(u_j, w_j, z_j + clearance + 0.5 * thick)
    N = n_j * 0.5 + up * 0.5
    N = N / max(float(np.linalg.norm(N)), 1e-9)

    e1 = np.cross(N, (J - world(u_j, w_j, 0.0)) + np.array([1.0, 0.0, 0.0]))
    e1 = e1 - N * float(np.dot(e1, N))
    if float(np.linalg.norm(e1)) < 1e-6:
        e1 = np.cross(N, a)
    e1 = e1 / max(float(np.linalg.norm(e1)), 1e-9)
    e2 = np.cross(N, e1)

    def plane2(p):
        d = p - J
        return (float(np.dot(d, e1)), float(np.dot(d, e2)))

    def unplane2(q2, h=0.0):
        return J + e1 * q2[0] + e2 * q2[1] + N * h

    dirs = []
    for A in (a_toe, a_med, a_lat):
        d = A - J
        d = d - N * float(np.dot(d, N))
        ln = float(np.linalg.norm(d))
        dirs.append(d / ln if ln > 1e-9 else e1)
    d2 = [plane2(J + d) for d in dirs]
    pairs = [(2, 0), (0, 1), (1, 2)]         # arms: toe (2->0), medial (0->1), lateral (1->2)
    crotch = []
    for ia, ib in pairs:
        q = crotch_point((0.0, 0.0), d2[ia], d2[ib], 0.5 * width)
        crotch.append(q)
    half_t = 0.5 * thick
    ring0 = []
    T = []
    for k, (ia, ib) in enumerate(pairs):
        ca = unplane2(crotch[k], half_t)
        cb = unplane2(crotch[(k + 1) % 3], half_t)
        ba = unplane2(crotch[k], -half_t)
        bb = unplane2(crotch[(k + 1) % 3], -half_t)
        T.append((ca, cb, ba, bb))
        ring0.append([ca, ca + (cb - ca) / 3.0, ca + (cb - ca) * (2.0 / 3.0), cb,
                      bb, bb + (ba - bb) / 3.0, bb + (ba - bb) * (2.0 / 3.0), ba])

    cbase = world(u_j, w_j, sole_top + 0.35 * max(instep, 0.02))
    oct8 = octagon(0.5 * width, half_t, bevel)
    arms = []
    anchors = [a_toe, a_vis_med, a_vis_lat]
    sinks = [None, a_med, a_lat]
    for k in range(3):
        s0 = ring0[k][3] - ring0[k][0]
        s0 = s0 / max(float(np.linalg.norm(s0)), 1e-9)
        A = anchors[k]
        centers, normals, frames = [], [], []
        for i in range(1, rings + 1):
            t = i / float(rings)
            g = np.array(arm_guide(tuple(cbase), tuple(J), tuple(A), t))
            q, nrm, _idx, dist = upper.find_nearest(Vector(tuple(g)))
            if q is not None and dist < 0.30:
                c = np.array(q) + np.array(nrm) * (clearance + half_t)
                n_s = np.array(nrm)
            else:
                c = g
                n_s = np.array(up)
            f = smoothstep(0.70, 1.0, t)
            c = c * (1.0 - f) + A * f
            if t < 0.999 and sole_bvh is not None:
                # Keep the arm above the LOCAL sole top (the global plane is the heel and lifted
                # every station by 5 mm at mid-foot, which floated the old side arms).
                z_loc = ray_down(sole_bvh, c, sole_top + 0.05)
                if z_loc is not None:
                    c[2] = max(c[2], z_loc + 0.0002)
            centers.append(c)
            normals.append(n_s)
        # smooth the centreline (endpoints held) so the sweep has no jitter
        for _ in range(3):
            for i in range(1, rings - 1):
                centers[i] = 0.5 * centers[i] + 0.25 * (centers[i - 1] + centers[i + 1])
        centers[-1] = A
        if sinks[k] is not None:
            # ONE hidden sink ring at the sole's top rim: the last ring is the sunk end cap.
            centers.append(np.array(sinks[k], dtype=np.float64))
            normals.append(np.array(normals[-1], dtype=np.float64))
        n_arm = len(centers)
        prev_s, prev_n2 = s0, None
        for i in range(n_arm):
            if i == 0:
                tan = centers[0] - J
            elif i == n_arm - 1:
                tan = centers[i] - centers[i - 1]
            else:
                tan = centers[i + 1] - centers[i - 1]
            tan = tan / max(float(np.linalg.norm(tan)), 1e-9)
            if i == n_arm - 1 and sinks[k] is not None:
                # the tail is a translation of the last visible ring: keep its width axis, so the
                # ring never degenerates when the tangent turns inboard under the overhang.
                s = prev_s
                n2 = np.cross(tan, s)
                ln2 = float(np.linalg.norm(n2))
                n2 = n2 / ln2 if ln2 > 1e-9 else np.array(normals[i])
                if prev_n2 is not None and float(np.dot(n2, prev_n2)) < 0.0:
                    s, n2 = -s, -n2
            else:
                s = np.cross(normals[i], tan)
                if float(np.linalg.norm(s)) < 1e-8:
                    s = prev_s
                s = s / max(float(np.linalg.norm(s)), 1e-9)
                if float(np.dot(s, prev_s)) < 0.0:
                    s = -s
                n2 = np.cross(tan, s)
                n2 = n2 / max(float(np.linalg.norm(n2)), 1e-9)
                if float(np.dot(n2, normals[i])) < 0.0:
                    s, n2 = -s, -n2
            prev_s, prev_n2 = s, n2
            frames.append((centers[i], s, n2, tan))
        arms.append((ring0[k], frames, A, s0))

    # assemble
    SV, SUV, SF, SHINT = [], [], [], []
    end_rings = []                 # each arm's LAST ring = a sunk end cap (8-gon face)
    for (r0, frames, A, s0) in arms:
        base = len(SV)             # each arm starts from ITS OWN ring0 (the old `base = 0` reused
        for v in r0:               # arm 0's ring for all three and left holes at the junction)
            SV.append(list(v))
        for j in range(8):
            SUV.append((0.0, j / 8.0))
        ring_idx = [list(range(base, base + 8))]
        n_arm = len(frames)
        for i, (c, s, n2, tan) in enumerate(frames):
            start = len(SV)
            for (S, Nv) in oct8:
                SV.append(list(c + s * S + n2 * Nv))
                SUV.append(((i + 1) / float(n_arm), None))
            # across follows the same ring index as the cross-section
            for j in range(8):
                SUV[start + j] = ((i + 1) / float(n_arm), j / 8.0)
            ring_idx.append(list(range(start, start + 8)))
        for r in range(len(ring_idx) - 1):
            p, q = ring_idx[r], ring_idx[r + 1]
            for j in range(8):
                f = [p[j], p[(j + 1) % 8], q[(j + 1) % 8], q[j]]
                cen = np.mean([SV[i] for i in f], axis=0)
                SF.append(f)
                SHINT.append(cen - frames[r][0])
        SF.append(list(reversed(ring_idx[-1])))
        SHINT.append(-frames[-1][3])
        end_rings.append(list(ring_idx[-1]))

    # WELD: the three arms meet at the crotch edges; their copies are computed identically, so an
    # exact-position weld joins the junction into ONE manifold (no duplicate surface, no crack).
    keymap, remap, uniq_v, uniq_uv = {}, np.zeros(len(SV), dtype=np.int64), [], []
    for i, p in enumerate(SV):
        k = (round(p[0], 9), round(p[1], 9), round(p[2], 9))
        j = keymap.get(k)
        if j is None:
            j = len(uniq_v)
            keymap[k] = j
            uniq_v.append(p)
            uniq_uv.append(SUV[i])
        remap[i] = j
    SV = np.array(uniq_v, dtype=np.float64)
    SUV = uniq_uv
    SF = [[int(remap[i]) for i in f] for f in SF]
    cap_ids = sorted({int(remap[i]) for r in end_rings for i in r})

    # junction caps: the top and bottom 9-gons, fan-filled from their centroid
    def vid(p):
        return keymap[(round(p[0], 9), round(p[1], 9), round(p[2], 9))]

    tl = [vid(ring0[0][0]), vid(ring0[0][1]), vid(ring0[0][2]),
          vid(ring0[1][0]), vid(ring0[1][1]), vid(ring0[1][2]),
          vid(ring0[2][0]), vid(ring0[2][1]), vid(ring0[2][2])]
    bl = [vid(ring0[0][7]), vid(ring0[0][6]), vid(ring0[0][5]),
          vid(ring0[1][7]), vid(ring0[1][6]), vid(ring0[1][5]),
          vid(ring0[2][7]), vid(ring0[2][6]), vid(ring0[2][5])]
    ct = len(SV)
    SV = np.vstack([SV, np.mean([SV[i] for i in tl], axis=0)[None, :]])
    SUV.append((0.0, 0.5))
    cb = len(SV)
    SV = np.vstack([SV, np.mean([SV[i] for i in bl], axis=0)[None, :]])
    SUV.append((0.0, 0.5))
    for j in range(9):
        SF.append([ct, tl[j], tl[(j + 1) % 9]])
        SHINT.append(N)
        SF.append([cb, bl[(j + 1) % 9], bl[j]])
        SHINT.append(-N)
    cap_face_start = len(SF) - 18

    # --- junction: a LOW SADDLE on the instep, not a flat prism cap ---------------------------
    # The old junction was a flat triangular plate. Over the curved instep a flat plate stands
    # proud as a fin (measured 8.9 mm above the skin). Project the shared boundary and both cap
    # fans onto the foot's surface at the strap's own clearances, smooth, and re-project.
    bot_off, top_off = junction_offsets(clearance, thick)
    for _round in range(2):
        for uids, off in ((tl, top_off), (bl, bot_off)):
            old = {u: np.array(SV[u], dtype=np.float64) for u in uids}
            for j, u in enumerate(uids):
                nb = old[uids[(j - 1) % len(uids)]] + old[uids[(j + 1) % len(uids)]]
                SV[u] = 0.5 * old[u] + 0.25 * nb
            for u in uids:
                q, nrm, _idx, _d = upper.find_nearest(Vector(tuple(SV[u])))
                if q is not None:
                    SV[u] = np.array(q, dtype=np.float64) + np.array(nrm) * float(off)
    for idx, uids, off in ((ct, tl, top_off), (cb, bl, bot_off)):
        p = np.mean([SV[u] for u in uids], axis=0)
        q, nrm, _idx, _d = upper.find_nearest(Vector(tuple(p)))
        SV[idx] = (np.array(q, dtype=np.float64) + np.array(nrm) * float(off)) if q is not None else p

    # --- clearance repair: every VISIBLE strap vertex clears the skin by `repair` -------------
    SV = np.array(SV, dtype=np.float64)
    cap_set = set(int(i) for i in cap_ids)
    repair = max(float(min_clear), float(YB_REPAIR_CLEAR))
    pushed = 0
    for _round in range(YB_REPAIR_ROUNDS):
        moved = 0
        for i in range(len(SV)):
            if i in cap_set:
                continue                   # only the sunk end caps may live inside the foot
            q, nrm, _idx, dist = body_bvh.find_nearest(Vector(tuple(SV[i])))
            if q is None:
                continue
            sgn = 1.0 if np.dot(SV[i] - np.array(q), np.array(nrm)) >= 0.0 else -1.0
            signed = sgn * float(dist)
            if signed >= repair:
                continue
            step = min(repair - signed, 0.004)
            SV[i] = SV[i] + np.array(nrm) * step
            moved += 1
        pushed += moved
        if not moved:
            break

    # --- UVs onto the authored band's largest island ------------------------------------------
    band_keep = [not is_sole_v[i] for i in range(len(P))]
    a0, a1, b0, b1, along_u = uv_patch(UV, block_f, band_keep)
    strap_uv = np.zeros((len(SV), 2))
    for i, (al, ac) in enumerate(SUV):
        U = a0 + float(al) * (a1 - a0)
        V = b0 + float(ac) * (b1 - b0)
        strap_uv[i] = (U, V) if along_u else (V, U)

    # --- orient every face outward (single closed manifold, consistent winding) ---------------
    out_f = []
    for f, hint in zip(SF, SHINT):
        p0, p1, p2 = SV[f[0]], SV[f[1]], SV[f[2]]
        nrm = np.cross(p1 - p0, p2 - p0)
        out_f.append(f if float(np.dot(nrm, hint)) >= 0.0 else list(reversed(f)))

    new_v = np.vstack([sole_v, SV])
    new_uv = np.vstack([sole_uv, strap_uv])
    new_f = [list(f) for f in sole_f] + [[i + len(sole_v) for i in f] for f in out_f]

    signed_mm = ([float(_signed(body_bvh, SV[i]) * 1000.0) for i in range(len(SV))]
                 if body_bvh else [0.0] * len(SV))
    is_cap = [i in cap_set for i in range(len(SV))]
    cm = cap_metric(signed_mm, is_cap)
    top_ids = set(int(i) for i in tl) | {int(ct)}
    junction_height = max_in_mask(signed_mm, [i in top_ids for i in range(len(SV))])
    devs = []
    for fi in range(cap_face_start, cap_face_start + 18, 2):
        f = out_f[fi]
        p0, p1, p2 = SV[f[0]], SV[f[1]], SV[f[2]]
        nf = np.cross(p1 - p0, p2 - p0)
        ln = float(np.linalg.norm(nf))
        if ln < 1e-12:
            continue
        nf = nf / ln
        cen = (p0 + p1 + p2) / 3.0
        q, nrm, _idx, _d = upper.find_nearest(Vector(tuple(cen)))
        if q is None:
            continue
        ns = np.array(nrm, dtype=np.float64)
        ns = ns / max(float(np.linalg.norm(ns)), 1e-9)
        devs.append(float(np.degrees(np.arccos(np.clip(float(np.dot(nf, ns)), -1.0, 1.0)))))
    max_dev = max(devs) if devs else 0.0
    stats = {
        "enabled": True, "mode": YB_MODE, "sole_top_z": sole_top,
        "sole_n": int(len(sole_v)), "strap_n": int(len(SV)),
        "anchors": {"toe": a_toe.tolist(), "medial": a_med.tolist(), "lateral": a_lat.tolist(),
                    "medial_vis": a_vis_med.tolist(), "lateral_vis": a_vis_lat.tolist(),
                    "junction": J.tolist(), "u_mid": u_mid, "u_toe": u_toe, "u_junction": u_j,
                    "toe_gap_w": float(toe_w), "med_w": med_w, "lat_w": lat_w,
                    "z_med": float(z_med), "z_lat": float(z_lat)},
        "width_mm": float(width * 1000.0), "thickness_mm": float(thick * 1000.0),
        "bevel_mm": float(bevel * 1000.0), "rings": int(rings),
        "inside_before": None,
        "inside_after": int(round(cm["visible_inside_frac"] * cm["visible_n"])),
        "inside_frac_after": float(cm["visible_inside_frac"]),
        "signed_after_mm": {"p05": float(cm["visible_p05"]),
                            "p50": float(cm["visible_p50"]),
                            "p95": float(cm["visible_p95"])},
        "max_gap_mm": float(cm["visible_max"]),
        "min_clear_mm": float(cm["visible_min"]),
        "clearance_frac_below_min": float(cm["visible_inside_frac"]),
        "cap_inside_frac": float(cm["cap_inside_frac"]),
        "cap_min_mm": float(cm["cap_min"]),
        "cap_n": int(cm["cap_n"]),
        "inside_frac_with_caps": float((sum(1 for s in signed_mm if s < 0.0)) / max(len(signed_mm), 1)),
        "junction_height_mm": float(junction_height),
        "junction_max_normal_dev_deg": float(max_dev),
        "pushed": int(pushed), "uv_patch": [a0, a1, b0, b1, bool(along_u)],
    }
    return new_v, new_uv, new_f, stats
