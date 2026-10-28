"""Pure topology and BVH helpers for the opt-in shoe strap.

Scope: the UV-split -> authored-component merge, the sole label / sole-top rule, the strap
z-mask, the generic smoothstep, and the body/foot BVH queries. No bpy and no numpy at import
time; the mathutils/numpy parts are imported lazily inside the helpers that need them, so
`selfcheck.py` can exercise the pure rules without Blender.
"""

STRAP_SOLE_EPS = 0.0015         # m: a band vertex this far above sole_top is conformed
SOLE_MIN_BAND = 0.002           # m: a component whose min z is this close to the sandal's is a sole
MERGE_DECIMALS = 7              # exact-position merge; split_by_uv copies coordinates verbatim
UPPER_NZ = -0.25                # a body face above this world normal z is not the foot's underside
FOOT_Z = 0.20                   # m: vertices/triangles below this are the foot, not the leg/torso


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




def _signed(bvh, p):
    """Signed distance to the body (positive outside), same rule as the fit's measurements."""
    import numpy as np
    from mathutils import Vector

    q, nrm, _i, dist = bvh.find_nearest(Vector(tuple(p)))
    if q is None:
        return 9.99
    s = -float(dist) if np.dot(np.asarray(p) - np.asarray(q), np.asarray(nrm)) < 0 else float(dist)
    return s
