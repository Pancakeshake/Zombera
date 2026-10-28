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

Pure helpers live in the sibling `shoe_strap_*` modules and are exercised by `selfcheck.py`
without bpy/numpy. This module is the public entry; it keeps the Y-band assembly here because
`selfcheck.py` reads its routing anchors from this file.
"""

# MODULES
#   shoe_strap_geom   pure merge/sole/smoothstep/clearance + BVH queries
#   shoe_strap_lift   THONGSTRAP2 `_lift_band`, `_conform_snap`, `conform_strap`
#   shoe_strap_yband  THONGSTRAP3/4 constants, path/cross-section/junction/UV helpers, arm sweep
#   shoe_strap        public entry: dispatch, re-exports, and the Y-band assembly
# Imports are acyclic: geom -> lift/yband -> shoe_strap.

import os
import sys

from shoe_strap_geom import (
    MERGE_DECIMALS, SOLE_MIN_BAND, STRAP_SOLE_EPS, UPPER_NZ, FOOT_Z,
    merge_positions, sole_labels, sole_top_z, strap_mask, smoothstep,
    _split, _signed, _tris,
)
from shoe_strap_lift import (
    STRAP_CLEARANCE, STRAP_MIN_CLEARANCE, STRAP_SMOOTH_RADIUS,
    STRAP_SMOOTH_ITERATIONS, STRAP_SMOOTH_WEIGHT,
    LIFT_START, LIFT_FULL, LIFT_MIN_NEED, RAY_UP,
    feather, lift_weight, clearance_deficit, conform_strap,
)
from shoe_strap_yband import (
    YB_MODE, YB_WIDTH, YB_THICK, YB_BEVEL, YB_CLEAR, YB_MIN_CLEAR, YB_SINK, YB_RINGS,
    YB_JUNCTION_FRAC, YB_SIDE_FRAC, YB_TOE_BACK, YB_EDGE_BAND, YB_GAP_BIN, YB_GAP_MIN,
    YB_UV_INSET, YB_SIDE_INSET, YB_SIDE_SKIN, YB_VIS_OUT, YB_REPAIR_CLEAR, YB_REPAIR_ROUNDS,
    octagon, toe_gap, crotch_point, uv_patch, arm_guide, junction_offsets, cap_metric,
    max_in_mask, _foot_box_mask, _upper_bvh, _sweep_arms,
)

STRAP_FLAG = "strap_conform"


def row_flag(item, registry=None):
    """True only when the registry row opts in (`strap_conform=True`; Black_Thongs today)."""
    if registry is None:
        here = os.path.dirname(os.path.abspath(__file__))
        reg = os.path.join(os.path.dirname(here), "complete-asset")
        if reg not in sys.path:
            sys.path.insert(0, reg)
        import items as registry  # noqa: WPS433 - lazy so selfcheck can pass a fake registry
    return (registry.resolve(item) or {}).get(STRAP_FLAG) is True




def mode(item, registry=None):
    """The row's strap mode: False/None, True, or "yband" (lazy registry read)."""
    if registry is None:
        here = os.path.dirname(os.path.abspath(__file__))
        reg = os.path.join(os.path.dirname(here), "complete-asset")
        if reg not in sys.path:
            sys.path.insert(0, reg)
        import items as registry  # noqa: WPS433
    return (registry.resolve(item) or {}).get(STRAP_FLAG) or False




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

    cbase = world(u_j, w_j, sole_top + 0.35 * max(instep, 0.02))
    arms, ring0, oct8 = _sweep_arms(
        np, a_toe, a_med, a_lat, a_vis_med, a_vis_lat, J, N, e1, e2, cbase,
        width, thick, bevel, clearance, rings, upper, sole_bvh, sole_top, up, ray_down)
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
