"""The THONGSTRAP3/4 Y-band: pure path, cross-section and junction helpers.

Scope: the swept Y-strap's constants, octagonal cross-section, toe-gap search, junction
crotch, UV island patch, spherical arm guide, per-foot BVH/mask, and the arm centreline/frame
sweep. `shoe_strap.build_yband_side` owns the per-foot assembly because `selfcheck.py` reads
the routing anchors in the public module; this module is the pure/BVH half it calls.
No bpy/numpy at import time.
"""

import math

from shoe_strap_geom import UPPER_NZ, smoothstep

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




def _sweep_arms(np, a_toe, a_med, a_lat, a_vis_med, a_vis_lat, J, N, e1, e2, cbase,
                width, thick, bevel, clearance, rings, upper, sole_bvh, sole_top, up, ray_down):
    """Sweep the three arms from the junction to their anchors; returns (arms, ring0, oct8).

    The body is the committed THONGSTRAP4 sweep, moved verbatim from `build_yband_side`.
    """
    from mathutils import Vector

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
    return arms, ring0, oct8
