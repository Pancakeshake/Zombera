"""Fit the AUTHORED shoe under ONE similarity and skin it to Foot / ToeBase.

This is the pipeline recipe proved in `artifacts/shoerigid2/` (A0/A1) plus a bounded collar close.
It is the footwear analogue of `fit_glove_bodyshell.py`.

Two opt-in repairs (both default OFF; a row turns one on only when the authored shell needs it):
  * `cover`   - add an outward-facing copy of the lining faces whose back side is seen from outside
                (the shaft's front slit), so the band reads as closed through single-sided faces;
  * `enclose` - grow a side uniformly about its sole until the foot's outward rays are covered, so
                a low-profile authored boot stops sitting inside the foot (Swat: 37 % -> 18 % by the
                signed measure, 97 % by the outward-ray predicate).

Non-negotiables, both found in the prototype:
  * the authored UV seams are SPLIT first (`split_by_uv`); averaging UVs per vertex smears the atlas;
  * the AUTHORED mesh is read, never `<Item>_retopo` (the remeshed shoe is what reads as foil);
  * the authored maps are exported out of the packed blend (`--tex-root`, base 2048 / ORM+normal 1024).

A0 = one similarity per foot (length -> foot length x ease, heel seated, sole 9 mm under the foot)
A1 = A0 + `sole_plane_widen` (across+up cross-section scale about the sole plane), capped at +8 %

`fit_collar` closes the top band (boot shaft / low-shoe topline) toward the leg surface + 6 mm ease,
fading to zero over the bottom 40 % of the shaft. It never pushes a vertex into the leg.

    blender -b --factory-startup --python fit_shoe_rigid.py -- \
        --source clothes-fit/clothes-base.blend \
        --template <build>/steps/04-fit/fitted.blend \
        --spec <build>/steps/04-fit/shoe-spec.json \
        --items Black_Canvas_Shoes,Swat Boots --races M,F \
        --out <build>/steps/04-fit/shoe-rigid --tex-root clothes-fit/shoe-authored-textures \
        --cells-out <build>/steps/04-fit/shoe-rigid/cells.blend \
        --report <build>/steps/04-fit/shoe-rigid/build_report.json

The output `cells.blend` holds each `<Item>_<tag>` in the TEMPLATE object's local space, so
`stage_fit.py --cell <name>|<tag>|shoe_rigid|<cells.blend>` reproduces the world geometry exactly.
"""
import argparse
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix
from mathutils.bvhtree import BVHTree

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import shoe_strap  # noqa: E402  (the opt-in strap conform; pure split + push, no bpy at import)
SINK = 0.009          # sole 9 mm under the foot's lowest point
FOOT_Z = 0.11         # foot detector for the frame (below the ankle plane)
WIDEN_CAP = 1.08
BALL_BAND = 0.055     # 55 mm ball smoothstep (prototype measured p99 strain 1.55 at 40 mm)
COLLAR_EASE = 0.006   # 6 mm ease from the leg surface
COLLAR_BAND = 0.40
COVER_BAND = 0.020    # the shaft-front cover starts 20 mm below the ankle (the slit runs up from there)
ENCLOSE_CAP = 1.16    # the enclosure search never grows a side more than 16 % (shipped boot: ~14 %)
ENCLOSE_MISS = 0.03   # stop growing once <= 3 % of the foot's surface rays miss the shoe
ENCLOSE_MIN = 1.0
BODY_NAME = {"M": "UMA_Human_Male", "F": "UMA_Human_Female"}
RIG_NAME = {"M": "Hips", "F": "Hips_Female"}
DEFAULT_SOURCE = {"Swat Boots": "Black_Boots"}


def log(*a):
    print("SHOE_RIGID", *a, flush=True)


def smoothstep(a, b, x):
    t = min(1.0, max(0.0, (float(x) - a) / max(b - a, 1e-12)))
    return t * t * (3.0 - 2.0 * t)


def collar_fade(z, z_top, shaft_h, band_frac=COLLAR_BAND):
    """The collar band's weight: EXACTLY 0 below `z_top - band_frac * shaft_h`, 1 at the top."""
    z_band = z_top - band_frac * max(shaft_h, 1e-9)
    return [smoothstep(z_band, z_top, x) for x in z]


def in_cover_band(z, z_ankle, band=COVER_BAND):
    """The shaft-front cover's band: it starts `band` below the ankle and runs to the top.

    Pure Python so the self-check can compile and exercise the exact rule: a visible backface
    BELOW the ankle (the foot shell) is left alone, one at or above `ankle - band` is covered.
    """
    return float(z) >= float(z_ankle) - float(band)


def enclose_scale(k, cap=ENCLOSE_CAP):
    """Clamp the enclosure's per-side uniform scale into [1, cap] (pure Python; self-checked)."""
    return float(min(max(float(k), ENCLOSE_MIN), float(cap)))



# ------------------------------------------------------------------------------- geometry (as shoerigid2)
def ev_mesh(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    eo = ob.evaluated_get(dg)
    me = eo.to_mesh()
    mw = np.array(eo.matrix_world, dtype=np.float64)
    n = len(me.vertices)
    co = np.empty(n * 3)
    me.vertices.foreach_get("co", co)
    v = co.reshape(n, 3) @ mw[:3, :3].T + mw[:3, 3]
    faces = [list(p.vertices) for p in me.polygons]
    eo.to_mesh_clear()
    return v, faces


def uv_of(ob):
    me = ob.data
    if not me.uv_layers.active:
        return None
    uv = np.zeros((len(me.vertices), 2))
    cnt = np.zeros(len(me.vertices))
    for p in me.polygons:
        for li in p.loop_indices:
            vi = me.loops[li].vertex_index
            uv[vi] += np.array(me.uv_layers.active.data[li].uv)
            cnt[vi] += 1
    return uv / np.maximum(cnt, 1)[:, None]


def islands(nv, edges):
    par = np.arange(nv)

    def find(a):
        while par[a] != a:
            par[a] = par[par[a]]
            a = par[a]
        return a

    for a, b in edges:
        ra, rb = find(int(a)), find(int(b))
        if ra != rb:
            par[rb] = ra
    return np.array([find(i) for i in range(nv)])


def pair_split(v, faces, isl):
    ids = sorted(set(isl.tolist()))
    big = sorted(ids, key=lambda i: -int((isl == i).sum()))[:2]
    cen = np.array([v[isl == i].mean(0) for i in big])
    isl_cen = {i: v[isl == i].mean(0) for i in ids}
    own = {i: int(np.argmin(((cen - isl_cen[i]) ** 2).sum(1))) for i in ids}
    out = []
    for k in range(2):
        vmask = np.array([own[int(i)] == k for i in isl])
        vidx = np.where(vmask)[0]
        remap = {int(x): j for j, x in enumerate(vidx)}
        fidx = [fi for fi, f in enumerate(faces) if all(int(i) in remap for i in f)]
        fs = [[remap[i] for i in faces[fi]] for fi in fidx]
        out.append({"v": v[vidx], "f": fs, "fidx": fidx, "vidx": vidx, "cen": cen[k]})
    out.sort(key=lambda g: g["cen"][0])
    return out


def split_by_uv(v, faces, corner_uv):
    """Duplicate vertices along the authored UV seams so every corner keeps its own UV."""
    key, nv, nuv, nf, vmap = {}, [], [], [], []
    for f, cuv in zip(faces, corner_uv):
        fn = []
        for vi, uv in zip(f, cuv):
            k = (int(vi), round(float(uv[0]), 7), round(float(uv[1]), 7))
            j = key.get(k)
            if j is None:
                j = len(nv)
                key[k] = j
                nv.append(v[vi])
                nuv.append(uv)
                vmap.append(int(vi))
            fn.append(j)
        nf.append(fn)
    return np.array(nv), nf, np.array(nuv), np.array(vmap, dtype=np.int32)


def axis_of(p, hint=(0.0, -1.0, 0.0)):
    """Principal horizontal axis of the point set (pure Python; the self-check compiles this)."""
    n = len(p)
    mx = sum(float(q[0]) for q in p) / n
    my = sum(float(q[1]) for q in p) / n
    sxx = sum((float(q[0]) - mx) ** 2 for q in p)
    syy = sum((float(q[1]) - my) ** 2 for q in p)
    sxy = sum((float(q[0]) - mx) * (float(q[1]) - my) for q in p)
    theta = 0.5 * math.atan2(2.0 * sxy, sxx - syy)
    ax = [math.cos(theta), math.sin(theta), 0.0]
    ln = math.sqrt(ax[0] * ax[0] + ax[1] * ax[1])
    ax = [ax[0] / ln, ax[1] / ln, 0.0]
    if ax[0] * hint[0] + ax[1] * hint[1] + ax[2] * hint[2] < 0:
        ax = [-ax[0], -ax[1], 0.0]
    u = [float(q[0]) * ax[0] + float(q[1]) * ax[1] for q in p]
    umin, umax = min(u), max(u)
    lo = [i for i, x in enumerate(u) if x <= umin + 0.25 * (umax - umin)]
    hi = [i for i, x in enumerate(u) if x >= umax - 0.25 * (umax - umin)]
    zlo = max(float(p[i][2]) for i in lo)
    zhi = max(float(p[i][2]) for i in hi)
    if zlo < zhi:
        ax = [-ax[0], -ax[1], 0.0]
        u = [-x for x in u]
    return ax, u


def foot_frame(p):
    a, u = axis_of(p)
    b = [-a[1], a[0], 0.0]
    z0 = min(float(q[2]) for q in p)
    zmax = max(float(q[2]) for q in p)
    instep = zmax - z0
    zax = z0 + 0.5 * max(instep, 0.02)
    ub = [float(q[0]) * b[0] + float(q[1]) * b[1] for q in p]
    return {"a": a, "b": b, "z0": z0, "zax": zax, "u0": min(u), "u1": max(u),
            "len": max(u) - min(u), "width": max(ub) - min(ub), "instep": instep,
            "ball": min(u) + 0.72 * (max(u) - min(u)), "w0": min(ub)}


def _mat_mul(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]


def similarity_from_source(src_v, fr, ease):
    """ONE similarity: authored shoe -> foot.  length x ease, heel seat, sole 9 mm under.

    Pure Python (no numpy/bpy) so the self-check can compile and exercise this exact function.
    Returns (s, R (3x3 list), t (3 list)); apply as `s * p @ R.T + t`.
    """
    a_s, u_s = axis_of(src_v)
    b_s = [-a_s[1], a_s[0], 0.0]
    L_s = max(u_s) - min(u_s)
    s = fr["len"] * ease / max(L_s, 1e-9)
    a_f, b_f = fr["a"], fr["b"]
    up = [0.0, 0.0, 1.0]
    Rs = [[a_s[i], b_s[i], up[i]] for i in range(3)]
    Rf = [[a_f[i], b_f[i], up[i]] for i in range(3)]
    # R = Rf @ Rs^T
    R = [[sum(Rf[i][k] * Rs[j][k] for k in range(3)) for j in range(3)] for i in range(3)]
    p = [[float(q[i]) * s for i in range(3)] for q in src_v]
    p = [[sum(R[i][k] * q[k] for k in range(3)) for i in range(3)] for q in p]
    u = [q[0] * a_f[0] + q[1] * a_f[1] for q in p]
    w = [q[0] * b_f[0] + q[1] * b_f[1] for q in p]
    t = [0.0, 0.0, fr["z0"] - SINK - min(q[2] for q in p)]
    du = fr["u0"] - min(u)
    dw = (fr["w0"] + 0.5 * fr["width"]) - 0.5 * (min(w) + max(w))
    for i in range(3):
        t[i] += a_f[i] * du + b_f[i] * dw
    return s, R, t


def sole_plane_widen(kw, cap=WIDEN_CAP):
    """Clamp the requested widening factor to the cap (pure Python; the self-check compiles this)."""
    return float(min(max(float(kw), 1.0), float(cap)))


def widen_about_sole(v, fr, kw):
    """Scale across+up about the sole plane; the along-foot axis is untouched."""
    a, b = np.array(fr["a"]), np.array(fr["b"])
    w = v @ b
    c = 0.5 * (w.min() + w.max())
    zs = float(v[:, 2].min())
    w2 = c + kw * (w - c)
    z2 = zs + kw * (v[:, 2] - zs)
    v2 = v + (w2 - w)[:, None] * b[None, :]
    v2[:, 2] = z2
    return v2


def tris(faces):
    out = []
    for f in faces:
        for k in range(1, len(f) - 1):
            out.append([int(f[0]), int(f[k]), int(f[k + 1])])
    return np.array(out, dtype=np.int32) if out else np.zeros((0, 3), dtype=np.int32)


def ray_hit(o, d, V, F):
    v0 = V[F[:, 0]]
    e1 = V[F[:, 1]] - v0
    e2 = V[F[:, 2]] - v0
    pv = np.cross(d, e2)
    det = (e1 * pv).sum(1)
    ok = np.abs(det) > 1e-9
    inv = np.where(ok, 1.0 / np.where(ok, det, 1.0), 0.0)
    tv = o - v0
    uu = (tv * pv).sum(1) * inv
    qv = np.cross(tv, e1)
    vv = (d * qv).sum(1) * inv
    tt = (e2 * qv).sum(1) * inv
    hit = ok & (uu >= -1e-6) & (uu <= 1 + 1e-6) & (vv >= -1e-6) & (uu + vv <= 1 + 1e-6) \
        & (tt > 1e-6) & (tt < 0.35)
    return tt[hit]


def weld(v, tol=1e-5):
    key = {}
    out = np.empty(len(v), dtype=np.int64)
    for i, p in enumerate(v):
        k = (round(float(p[0]) / tol), round(float(p[1]) / tol), round(float(p[2]) / tol))
        out[i] = key.setdefault(k, len(key))
    return out, len(key)


def boundary_loops(sh_v, sh_f):
    wmap, nw = weld(sh_v)
    edges = {}
    for f in sh_f:
        w = [int(wmap[i]) for i in f]
        for k in range(len(w)):
            e = (w[k], w[(k + 1) % len(w)])
            e = (min(e), max(e))
            edges[e] = edges.get(e, 0) + 1
    bnd = [e for e, c in edges.items() if c == 1]
    adj = {}
    for a, b in bnd:
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    seen, loops = set(), []
    for a, b in bnd:
        if a in seen:
            continue
        loop = [a]
        seen.add(a)
        cur, prev = b, a
        while cur not in seen and cur in adj:
            seen.add(cur)
            loop.append(cur)
            nxt = [x for x in adj[cur] if x != prev]
            if not nxt:
                break
            prev, cur = cur, nxt[0]
        loops.append(loop)
    pos = np.zeros((nw, 3))
    cnt = np.zeros(nw)
    for i, w in enumerate(wmap):
        pos[w] += sh_v[i]
        cnt[w] += 1
    pos /= np.maximum(cnt, 1)[:, None]
    return [(np.array(l), pos[np.array(l)]) for l in loops if len(l) >= 6], pos


def leg_surface(body_v, body_f, ankle):
    keep = [f for f in body_f if min(body_v[i, 2] for i in f) > ankle - 0.004]
    return body_v, tris(keep)


def collar_gap(sh_v, sh_f, body_v, body_f, ankle, fr):
    """The prototype's collar metric: highest welded boundary loop, ray inward in (across, up)."""
    loops, _pos = boundary_loops(sh_v, sh_f)
    if not loops:
        return {"ring_n": 0}
    loops.sort(key=lambda L: -float(L[1][:, 2].mean()))
    ring, rp = loops[0]
    a, b = np.array(fr["a"]), np.array(fr["b"])
    cb = fr["w0"] + 0.5 * fr["width"]
    zax = float(fr["zax"])
    leg_v, F = leg_surface(body_v, body_f, ankle)
    if not len(F):
        return {"ring_n": int(len(ring)), "gap_mean": None}
    gaps, hits, front = [], 0, []
    for p in rp[:: max(1, len(rp) // 40)]:
        w = p @ b - cb
        dz = p[2] - zax
        n = np.array([b[0] * w, b[1] * w, dz])
        ln = np.linalg.norm(n)
        if ln < 1e-9:
            continue
        d = -n / ln
        ts = ray_hit(p, d, leg_v, F)
        if len(ts):
            g = float(ts.min())
            hits += 1
        else:
            dd = np.linalg.norm(body_v[body_v[:, 2] > ankle] - p, axis=1)
            g = float(dd.min()) if len(dd) else np.nan
        if np.isfinite(g):
            gaps.append(g)
            if w < 0:
                front.append(g)
    gaps = np.array([g for g in gaps if np.isfinite(g)])
    if not len(gaps):
        return {"ring_n": int(len(ring))}
    return {"ring_n": int(len(ring)), "ring_z": [float(rp[:, 2].min()), float(rp[:, 2].max())],
            "gap_mean": float(gaps.mean() * 1000), "gap_p95": float(np.percentile(gaps, 95) * 1000),
            "gap_max": float(gaps.max() * 1000), "gap_min": float(gaps.min() * 1000),
            "ray_hit_frac": float(hits / max(len(gaps), 1)),
            "front_max": float(max(front) * 1000) if front else None,
            "gap_over_10mm_frac": float((gaps > 0.010).mean())}


def fit_collar(v, faces, body_v, body_f, ankle, fr):
    """Bounded, smoothed inward close of the top rings toward the leg surface + COLLAR_EASE.

    THE RING ITSELF MOVES; THE BAND FOLLOWS IT WITH THE FADE. A per-vertex shrink-wrap of the whole
    band is not bounded (Swat wanted 97 mm on the outer wall and folded the shaft), and a uniform
    scale about the leg axis cannot close a topline that sits above the ankle (Canvas: 0 of 11 ring
    rays hit; the gap was vertical). Each ring point moves toward its nearest leg point at the
    collar's height, capped at 25 mm on a boot / 6 mm on a low shoe; every vertex in the 40 % band
    copies the nearest ring displacement times the fade. The ring is smoothed around its own loop
    first, so it closes as a ring instead of following the leg's noise, and the band fades to
    exactly 0 at its edges. Moving toward the nearest leg point and stopping COLLAR_EASE short is
    what keeps every moved ring vertex outside the leg; the short cap is what keeps the band from
    folding.
    """
    z_bot = float(v[:, 2].min())
    loops, _pos = boundary_loops(v, faces)
    rp, ring_idx = None, None
    if loops:
        loops.sort(key=lambda L: -float(L[1][:, 2].mean()))
        ring_idx, rp = loops[0]
        z_top = float(rp[:, 2].mean())
        boot = (z_top - ankle) > 0.055
        shaft_h = (z_top - ankle) if boot else (z_top - z_bot)
    else:
        z_top = float(v[:, 2].max())
        boot = (z_top - ankle) > 0.055
        shaft_h = (z_top - ankle) if boot else (z_top - z_bot)
    # A band of 40 % of the shaft height, CENTRED on the collar ring: 1 at the ring, 0 at either
    # edge. A one-sided band below the ring reaches into the boot's foot and crushes it (measured:
    # Swat moved 97 mm and folded), while a one-sided band above it never moves the ring itself.
    half = 0.5 * COLLAR_BAND * shaft_h
    fade = (np.array(collar_fade(v[:, 2], z_top, half, 1.0))
            * (1.0 - np.array(collar_fade(v[:, 2], z_top + half, half, 1.0))))
    leg_v, F = leg_surface(body_v, body_f, ankle)
    bvh = None
    if len(F):
        bvh = BVHTree.FromPolygons([tuple(x) for x in leg_v],
                                   [tuple(int(i) for i in f) for f in F],
                                   all_triangles=True, epsilon=0.0)
    ring_disp = {}
    if bvh is not None and rp is not None and len(rp) >= 6:
        for w, p in enumerate(rp):
            co, nrm, _idx, dist = bvh.find_nearest(p)
            if co is None:
                continue
            co = np.array(co)
            if co[2] < ankle - 0.005 or co[2] > z_top + 0.05:
                continue
            direction = co - p
            ln = np.linalg.norm(direction)
            if ln < 1e-9:
                continue
            step = min(max(0.0, float(dist) - COLLAR_EASE), 0.025 if boot else 0.006)
            if step > 1e-9:
                ring_disp[w] = (direction / ln) * step
        for _ in range(2):
            sm = dict(ring_disp)
            n = len(rp)
            for w in range(n):
                vecs = [ring_disp.get((w + d) % n) for d in (-1, 0, 1)]
                vecs = [x for x in vecs if x is not None]
                if vecs:
                    sm[w] = sum(vecs) / len(vecs)
            ring_disp = sm
    moved = 0
    out = v.copy()
    if ring_disp and rp is not None:
        for i in range(len(v)):
            f = fade[i]
            if f <= 1e-6:
                continue
            dist = np.linalg.norm(rp - v[i], axis=1)
            w = int(np.argmin(dist))
            vec = ring_disp.get(w)
            if vec is None:
                continue
            out[i] = v[i] + vec * f
            moved += 1
    # Seam duplicates must keep one position; round them back together.
    seen = {}
    for i, p in enumerate(out):
        key = (round(float(v[i][0]) / 1e-5), round(float(v[i][1]) / 1e-5),
               round(float(v[i][2]) / 1e-5))
        seen.setdefault(key, []).append(i)
    for inds in seen.values():
        if len(inds) > 1:
            out[inds] = out[inds].mean(0)
    dn = np.linalg.norm(out - v, axis=1)
    return out, {"moved": int((dn > 1e-9).sum()), "max_move_mm": float(dn.max() * 1000.0),
                 "boot": bool(boot), "shaft_h_mm": float(shaft_h * 1000.0),
                 "band_frac": COLLAR_BAND, "ring_z": z_top}


def visible_backfaces(v, faces, z_ankle, n_az=12):
    """Polygons whose BACK side is the first thing an outside ray hits (the see-through patch).

    For each polygon in the cover band, rays are cast from a fan of directions back to its centroid.
    A polygon is marked when it is the first hit and its own winding normal points away from that
    camera (`dot(n, d) < 0`, with d from the polygon to the camera AND n computed from the winding).
    These are the lining faces a single-sided renderer culls, so the camera sees the leg through them.
    """
    if not faces or not len(v):
        return set()
    tri, owner = [], []
    for fi, f in enumerate(faces):
        for k in range(1, len(f) - 1):
            tri.append((int(f[0]), int(f[k]), int(f[k + 1])))
            owner.append(fi)
    if not tri:
        return set()
    tri = np.array(tri, dtype=np.int64)
    owner = np.array(owner, dtype=np.int64)
    bvh = BVHTree.FromPolygons([tuple(p) for p in v], [tuple(int(i) for i in t) for t in tri],
                               all_triangles=True, epsilon=0.0)
    fn = np.cross(v[tri[:, 1]] - v[tri[:, 0]], v[tri[:, 2]] - v[tri[:, 0]])
    fn /= np.maximum(np.linalg.norm(fn, axis=1), 1e-12)[:, None]
    marked = set()
    for fi, f in enumerate(faces):
        c = v[f].mean(0)
        if not in_cover_band(c[2], z_ankle):
            continue
        for d in dirs_cover(n_az):
            hit, _nrm, idx, _dist = bvh.ray_cast(c + d * 0.75, -d, 1.5)
            if hit is None or idx is None or int(owner[int(idx)]) != fi:
                continue
            if float(np.dot(fn[int(idx)], d)) < -1e-6:
                marked.add(fi)
                break
    return marked


def dirs_cover(n_az):
    out = []
    for el in (-0.35, 0.0, 0.35, 0.8, 1.2):
        ce, se = math.cos(el), math.sin(el)
        for k in range(n_az):
            th = 2.0 * math.pi * k / n_az
            out.append(np.array([ce * math.cos(th), ce * math.sin(th), se]))
    return out


def cover_backfaces(v, faces, z_ankle):
    """Add an outward-facing COPY of every see-through lining face (a one-sided lining strip).

    The authored boot is a hollow shell. Its inner wall faces the leg, so through the shaft's front
    slit (and the open top) the camera sees the BACK of that wall; URP's Lit shader culls it and the
    leg shows through. The polygons whose back side is actually seen from outside are duplicated with
    the winding reversed on the same vertices. Their lit side faces the camera, so the slit reads as
    closed; the copy is coplanar with the original (no z-fighting: only one side is ever drawn), no
    vertex, UV, weight or silhouette changes. Only the lining is copied, never the outer wall, so the
    scorecard's body-through population is not inflated by inward-facing outer-wall duplicates.
    """
    marked = visible_backfaces(v, faces, z_ankle)
    out = [list(f) for f in faces] + [list(reversed(faces[fi])) for fi in sorted(marked)]
    added = int(len(marked))
    return out, {"added": added, "faces_before": len(faces),
                 "faces_after": len(out),
                 "z_min_mm": float((z_ankle - COVER_BAND) * 1000.0),
                 "band_mm": float(COVER_BAND * 1000.0)}


def enclose_shell(v, faces, body_v, body_f, ankle):
    """Grow ONE side about its sole until the foot is inside it (bounded, shape-preserving).

    The authored boot is a low-profile shell: at the recipe's 3 % length ease it sits INSIDE the
    foot over the instep (measured 37 % of foot vertices outside the shoe, up to 22.8 mm), which is
    why the foot renders in front of it. A conform would fold the boot around the toes; a uniform
    scale about the sole plane keeps the authored shape exactly (a similarity) and just gives the
    foot room. The smallest scale in [1, ENCLOSE_CAP] whose outward foot rays are covered within
    ENCLOSE_MISS is used, so the change is the minimum the geometry needs.
    """
    if not len(faces):
        return v.copy(), {"scale": 1.0, "uncovered": 0.0}
    tri = []
    for f in faces:
        for k in range(1, len(f) - 1):
            tri.append((int(f[0]), int(f[k]), int(f[k + 1])))
    tri = np.array(tri)
    # Body surface + per-vertex normals, restricted to this side's leg/foot.
    keep = [f for f in body_f if max(body_v[i, 2] for i in f) > ankle - 0.20]
    btri = []
    for f in keep:
        for k in range(1, len(f) - 1):
            btri.append((int(f[0]), int(f[k]), int(f[k + 1])))
    if not btri:
        return v.copy(), {"scale": 1.0, "uncovered": 0.0}
    bn = np.zeros_like(body_v)
    bc = np.zeros(len(body_v))
    for t in btri:
        p = body_v[list(t)]
        n = np.cross(p[1] - p[0], p[2] - p[0])
        ln = np.linalg.norm(n)
        if ln < 1e-12:
            continue
        n /= ln
        for i in t:
            bn[i] += n
            bc[i] += 1
    bn /= np.maximum(bc, 1)[:, None]
    lo = v.min(0)
    hi = v.max(0)
    anchor = np.array([0.5 * (lo[0] + hi[0]), 0.5 * (lo[1] + hi[1]), lo[2]])
    body_bvh = BVHTree.FromPolygons([tuple(p) for p in body_v],
                                    [tuple(t) for t in btri], all_triangles=True, epsilon=0.0)
    # The foot's own surface on this side: vertices below the ankle with a real normal.
    cx = 0.5 * (body_v[:, 0].min() + body_v[:, 0].max())
    side = 1.0 if anchor[0] > cx else -1.0
    pts = [i for i in range(len(body_v))
           if body_v[i, 2] <= ankle + 0.01 and (body_v[i, 0] - cx) * side > 0
           and bc[i] > 0]
    best = (1.0, float(len(pts)))
    for k in np.arange(ENCLOSE_MIN, ENCLOSE_CAP + 1e-9, 0.02):
        q = anchor + float(k) * (v - anchor)
        shoe_bvh = BVHTree.FromPolygons([tuple(p) for p in q],
                                        [tuple(t) for t in tri], all_triangles=True, epsilon=0.0)
        miss = 0
        for i in pts:
            hit, _n, _idx, _d = shoe_bvh.ray_cast(body_v[i], bn[i], 0.12)
            if hit is None:
                miss += 1
        best = (float(k), float(miss) / max(len(pts), 1))
        if best[1] <= ENCLOSE_MISS:
            break
    k = enclose_scale(best[0])
    out = anchor + k * (v - anchor)
    moved = np.linalg.norm(out - v, axis=1)
    return out, {"scale": float(k), "uncovered": float(best[1]),
                 "foot_points": len(pts), "moved": int((moved > 1e-9).sum()),
                 "max_move_mm": float(moved.max() * 1000.0)}


# ------------------------------------------------------------------------------------- authored textures
def role_of(mat, img):
    nt = mat.node_tree
    roles = set()
    for n in nt.nodes:
        if n.bl_idname != "ShaderNodeTexImage" or n.image != img:
            continue
        for lk in n.outputs[0].links:
            to = lk.to_node
            if to.bl_idname == "ShaderNodeNormalMap":
                roles.add("normal")
            elif to.bl_idname == "ShaderNodeSeparateColor":
                names = {l.to_socket.name for l in to.outputs[0].links}
                names |= {l.to_socket.name for l in to.outputs[1].links}
                names |= {l.to_socket.name for l in to.outputs[2].links}
                roles.add("orm" if ("Roughness" in names or "Metallic" in names) else "mask")
            elif to.bl_idname == "ShaderNodeBsdfPrincipled":
                sock = lk.to_socket.name
                if sock == "Base Color":
                    roles.add("basecolor")
                elif sock == "Roughness":
                    roles.add("roughness")
                elif sock == "Metallic":
                    roles.add("metallic")
    if not roles:
        return "other"
    for k in ("basecolor", "normal", "orm", "roughness", "metallic", "mask"):
        if k in roles:
            return k
    return sorted(roles)[0]


def save_png(img, dst, size):
    w, h = int(img.size[0]), int(img.size[1])
    if w == 0 or h == 0:
        raise SystemExit("image %r has no pixels" % img.name)
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    ni = bpy.data.images.new("~tmp_shoe_export", w, h, alpha=True)
    ni.pixels.foreach_set(px)
    tw, th = int(size[0]), int(size[1])
    if (tw, th) != (w, h):
        ni.scale(tw, th)
    ni.filepath_raw = dst
    ni.file_format = "PNG"
    ni.save()
    bpy.data.images.remove(ni)
    return tw, th


def exported_size(role, size):
    w, h = int(size[0]), int(size[1])
    if role in ("basecolor",):
        cap = 2048
    else:
        cap = 1024
    return (min(w, cap), min(h, cap))


def export_textures(item, mats, tex_root):
    """Write the authored maps to `clothes-fit/shoe-authored-textures/<Item>/` (base 2048, ORM/normal 1024)."""
    root = os.path.abspath(tex_root)
    if not os.path.isdir(root):
        os.makedirs(root)
    item_dir = os.path.join(root, item)
    if not os.path.isdir(item_dir):
        os.makedirs(item_dir)
    records, mapping = [], {}
    for mat in mats:
        if mat is None or mat.node_tree is None:
            continue
        seen = set()
        for n in mat.node_tree.nodes:
            if n.bl_idname != "ShaderNodeTexImage" or n.image is None:
                continue
            img = n.image
            role = role_of(mat, img)
            if (img.name, role) in seen:
                continue
            seen.add((img.name, role))
            tw, th = exported_size(role, img.size)
            dst = os.path.join(item_dir, "%s_%s_%d.png" % (item, role, tw))
            tw2, th2 = save_png(img, dst, (tw, th))
            if not os.path.isfile(dst):
                raise SystemExit("texture export wrote no file: %s" % dst)
            with open(dst, "rb") as fh:
                magic = fh.read(8).hex().upper()
            new = bpy.data.images.load(dst, check_existing=False)
            new.colorspace_settings.name = ("sRGB" if role in ("basecolor", "other", "mask")
                                            else "Non-Color")
            new.name = "%s_%s_%d.png" % (item, role, tw2)
            mapping[(img.name, role)] = new
            records.append({"role": role, "blender_image": img.name, "size": [tw2, th2],
                            "source_packed": bool(img.packed_file),
                            "staged": dst, "bytes": os.path.getsize(dst), "png_magic": magic})
            log(item, role, img.name, "%dx%d" % (tw2, th2), os.path.basename(dst))
    return mapping, records


def authored_material(item, src_mat, mapping):
    """The source node tree, re-pointed at the exported PNGs; named `<Item>_authored`."""
    mat = src_mat.copy()
    mat.name = "%s_authored" % item
    for n in mat.node_tree.nodes:
        if n.bl_idname != "ShaderNodeTexImage" or n.image is None:
            continue
        role = role_of(mat, n.image)
        new = mapping.get((n.image.name, role))
        if new is not None:
            n.image = new
    return mat


# ----------------------------------------------------------------------------------------------- build
def make_object(name, v, faces, uv, material):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(x) for x in v], [], [tuple(f) for f in faces])
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if material is not None:
        me.materials.append(material)
    lay = me.uv_layers.new(name="UVMap")
    for p in me.polygons:
        for li in p.loop_indices:
            vi = me.loops[li].vertex_index
            lay.data[li].uv = (float(uv[vi][0]), float(uv[vi][1]))
    for p in me.polygons:
        p.use_smooth = True
    return ob


def pose(rig, name, deg):
    pb = rig.pose.bones.get(name)
    if pb is None:
        return False
    R = Matrix.Rotation(math.radians(deg), 4, "X")
    M = pb.bone.matrix_local
    pb.matrix_basis = M.inverted() @ R @ M
    return True


def clear_action(rig):
    if rig.animation_data:
        rig.animation_data_clear()


def walk_pose(rig):
    clear_action(rig)
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    pose(rig, "LeftUpLeg", 30.0)
    pose(rig, "LeftLeg", 40.0)
    pose(rig, "LeftFoot", 15.0)
    pose(rig, "LeftToeBase", 22.0)
    pose(rig, "RightUpLeg", -18.0)
    pose(rig, "RightLeg", 10.0)
    bpy.context.view_layer.update()


def rest_pose(rig):
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()


def eval_world(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    eo = ob.evaluated_get(dg)
    me = eo.to_mesh()
    mw = np.array(eo.matrix_world, dtype=np.float64)
    n = len(me.vertices)
    co = np.empty(n * 3)
    me.vertices.foreach_get("co", co)
    out = co.reshape(n, 3) @ mw[:3, :3].T + mw[:3, 3]
    eo.to_mesh_clear()
    return out


def ankle_of(rig):
    ankle = 0.0
    for bn in ("LeftFoot", "RightFoot"):
        pb = rig.pose.bones.get(bn)
        if pb is not None:
            ankle = max(ankle, float((rig.matrix_world @ pb.bone.head_local).z))
    return ankle if ankle > 0.0 else FOOT_Z


def foot_frames(body_v):
    cx = 0.5 * (body_v[:, 0].min() + body_v[:, 0].max())
    frames = {}
    for si, side in ((0, -1), (1, 1)):
        m = (body_v[:, 2] <= FOOT_Z) & ((body_v[:, 0] - cx) * side > 0)
        frames[si] = foot_frame(body_v[m])
    return frames


def skin_foot_toe(ob, rig, fr, side, indices, ball_at=None):
    """Foot/ToeBase only, ball smoothstep BALL_BAND wide (55 mm; the prototype's 40 mm read 1.55 p99).

    `indices` is THIS side's vertex slice: a pair shares one object, and assigning the smoothstep to
    every vertex would give each foot's weights to both shoes (sum 2.0).
    """
    foot, toe = side + "Foot", side + "ToeBase"
    v = np.array([x.co for x in ob.data.vertices])
    u = v @ np.array(fr["a"])
    ball = fr["ball"] if ball_at is None else ball_at
    half = 0.5 * BALL_BAND
    lo = np.clip((u - (ball - half)) / BALL_BAND, 0.0, 1.0)
    wt = lo * lo * (3.0 - 2.0 * lo)
    gf = ob.vertex_groups.get(foot) or ob.vertex_groups.new(name=foot)
    gt = ob.vertex_groups.get(toe) or ob.vertex_groups.new(name=toe)
    for i in indices:
        if wt[i] > 1e-4:
            gt.add([int(i)], float(wt[i]), "REPLACE")
        if wt[i] < 1 - 1e-4:
            gf.add([int(i)], float(1.0 - wt[i]), "REPLACE")
    if not any(md.type == "ARMATURE" for md in ob.modifiers):
        md = ob.modifiers.new("Armature", "ARMATURE")
        md.object = rig
        md.use_vertex_groups = True
    return wt


def build_cell(item, tag, body, rig, src, cfg, layout, material, groups, meta):
    """One `<Item>_<tag>`: A0/A1 world geometry, collar, weights, rest+walk, template-local mesh."""
    fr = meta["frames"]
    ease = float(cfg["ease"])
    parts, uvs, face_all, map_src, offs, wide = [], [], [], [], [0], []
    for si, g in enumerate(groups):
        f = fr[si]
        s, R, t = similarity_from_source(g["v"], f, ease)
        av = g["sv"] * s @ np.array(R).T + np.array(t)
        w = av @ np.array(f["b"])
        sh_w = float(w.max() - w.min())
        kw_need = f["width"] / max(sh_w, 1e-9)
        kw = sole_plane_widen(kw_need, cfg["cap"]) if cfg["widen"] else 1.0
        if cfg["widen"]:
            av = widen_about_sole(av, f, kw)
        parts.append(av)
        uvs.append(g["suv"])
        face_all.append([[i + offs[-1] for i in f2] for f2 in g["sf"]])
        map_src.append(g["svmap"] + meta["soff"][si])
        offs.append(offs[-1] + len(av))
        wide.append({"side": si, "scale": float(s), "ease": ease,
                     "shoe_width_mm": sh_w * 1000.0, "foot_width_mm": f["width"] * 1000.0,
                     "kw_needed": float(kw_need), "kw": float(kw),
                     "kw_capped": bool(kw_need > cfg["cap"]), "widened": bool(cfg["widen"])})
        log(tag, item, "side", si, "scale %.4f" % s, "kw %.4f%s"
            % (kw, " CAPPED" if kw_need > cfg["cap"] else ""))
    v = np.vstack(parts)
    uv = np.vstack(uvs)
    faces = [f for ff in face_all for f in ff]
    # ENCLOSURE (off by default): grow each side, about its sole plane, until the foot is inside.
    enclose_stats = [{"scale": 1.0, "uncovered": 0.0} for _ in (0, 1)]
    if cfg.get("enclose", False):
        v2 = v.copy()
        for si in (0, 1):
            sl = np.arange(offs[si], offs[si + 1])
            local_faces = [[i - offs[si] for i in fac] for fac in faces
                           if offs[si] <= min(fac) and max(fac) < offs[si + 1]]
            v2[sl], st = enclose_shell(v2[sl], local_faces, meta["body_v"], meta["body_f"],
                                       meta["ankle"])
            enclose_stats[si] = st
        v = v2
    gap_before = collar_gap(v, faces, meta["body_v"], meta["body_f"], meta["ankle"], fr[0]) \
        if cfg["collar"] else {"ring_n": 0}
    # The metric is per side; summarise both rings for the report.
    gaps_before = [collar_gap(v[offs[si]:offs[si + 1]],
                              [[i - offs[si] for i in fac] for fac in faces
                               if offs[si] <= min(fac) and max(fac) < offs[si + 1]],
                              meta["body_v"], meta["body_f"], meta["ankle"], fr[si])
                   for si in (0, 1)]
    if cfg["collar"]:
        v2 = v.copy()
        collar_stats = []
        for si in (0, 1):
            sl = np.arange(offs[si], offs[si + 1])
            local_faces = [[i - offs[si] for i in fac] for fac in faces
                           if offs[si] <= min(fac) and max(fac) < offs[si + 1]]
            v2[sl], st = fit_collar(v2[sl], local_faces, meta["body_v"], meta["body_f"],
                                    meta["ankle"], fr[si])
            collar_stats.append(st)
        gaps_after = [collar_gap(v2[offs[si]:offs[si + 1]],
                                 [[i - offs[si] for i in fac] for fac in faces
                                  if offs[si] <= min(fac) and max(fac) < offs[si + 1]],
                                 meta["body_v"], meta["body_f"], meta["ankle"], fr[si])
                      for si in (0, 1)]
        v = v2
    else:
        collar_stats = [{"moved": 0, "boot": False} for _ in (0, 1)]
        gaps_after = gaps_before

    # SHAFT-FRONT COVER (off by default): flip the see-through backfaces in the shaft band.
    cover_stats = {"flipped": 0}
    if cfg.get("cover", False):
        faces, cover_stats = cover_backfaces(v, faces, meta["ankle"])

    # STRAP CONFORM (opt-in per registry row; Black_Thongs today). Two modes, behind the SAME flag:
    #   True     - lift the AUTHORED band over the foot (THONGSTRAP2; still the fallback);
    #   "yband"  - DELETE the authored band and build a clean swept Y-strap per foot (THONGSTRAP3).
    # The sole is never touched in either mode. OFF (False) for every other shoe_rigid row.
    strap_stats = {"enabled": False}
    strap_mode = shoe_strap.mode(item)
    if strap_mode == shoe_strap.YB_MODE:
        cen_x = 0.5 * (float(meta["body_v"][:, 0].min()) + float(meta["body_v"][:, 0].max()))
        new_v, new_uv, new_f, new_offs, new_map = [], [], [], [0], []
        side_stats = []
        for si in (0, 1):
            sl = np.arange(offs[si], offs[si + 1])
            block_f = [[int(i) - offs[si] for i in f] for f in faces
                       if offs[si] <= min(f) and max(f) < offs[si + 1]]
            sv2, suv2, sf2, st2 = shoe_strap.build_yband_side(
                v[sl], uv[sl], block_f, meta["body_v"], meta["body_f"], fr[si], cen_x,
                -1.0 if si == 0 else 1.0)
            new_v.append(sv2)
            new_uv.append(suv2)
            new_f += [[int(i) + new_offs[-1] for i in f] for f in sf2]
            new_offs.append(new_offs[-1] + len(sv2))
            new_map.append(np.full(len(sv2), -1, dtype=np.int32))
            side_stats.append(st2)
        v = np.vstack(new_v)
        uv = np.vstack(new_uv)
        faces = new_f
        offs = new_offs
        map_src = new_map
        worst = max([s.get("inside_frac_after", 0.0) for s in side_stats] or [0.0])
        strap_stats = {"enabled": True, "mode": shoe_strap.YB_MODE, "sides": side_stats,
                       "inside_frac_after": worst,
                       "signed_after_mm": {"p05": min([s["signed_after_mm"]["p05"] for s in side_stats]),
                                           "p50": float(np.mean([s["signed_after_mm"]["p50"]
                                                                 for s in side_stats])),
                                           "p95": max([s["signed_after_mm"]["p95"]
                                                       for s in side_stats])},
                       "max_gap_mm": max([s["max_gap_mm"] for s in side_stats])}
        log(item, tag, "Y-band", "strap n %d/%d" % (side_stats[0]["strap_n"], side_stats[1]["strap_n"]),
            "inside %.3f/%.3f" % (side_stats[0]["inside_frac_after"],
                                  side_stats[1]["inside_frac_after"]),
            "max gap %.1f/%.1f mm" % (side_stats[0]["max_gap_mm"], side_stats[1]["max_gap_mm"]))
    elif strap_mode is True:
        v, strap_stats = shoe_strap.conform_strap(v, faces, meta["body_v"], meta["body_f"])
        log(item, tag, "strap conform", "inside %.3f -> %.3f" % (strap_stats["inside_frac_before"],
                                                                strap_stats["inside_frac_after"]),
            "max move %.1f mm" % strap_stats["max_move_mm"])

    name = "%s_%s" % (item, tag)
    ob = make_object(name, v, faces, uv, material)
    for si, side in ((0, "Right"), (1, "Left")):
        skin_foot_toe(ob, rig, fr[si], side, np.arange(offs[si], offs[si + 1]))
    sums, ninf = [], []
    for vert in ob.data.vertices:
        gs = [g.weight for g in vert.groups if g.weight > 0.0]
        sums.append(sum(gs))
        ninf.append(len(gs))
    weights = {"sum_min": float(np.min(sums)), "sum_max": float(np.max(sums)),
               "max_influences": int(np.max(ninf)), "vertices": len(sums)}
    rest_pose(rig)
    rest = eval_world(ob)
    walk_pose(rig)
    walk = eval_world(ob)
    rest_pose(rig)
    # Convert the authored/world mesh into the TEMPLATE object's local space. `stage_fit` copies
    # these coordinates verbatim and keeps the template's parent/transform, so the world placement
    # and the armature deformation are reproduced exactly.
    M = np.array(layout, dtype=np.float64)
    local = (v - M[:3, 3]) @ np.linalg.inv(M[:3, :3]).T
    for i in range(len(ob.data.vertices)):
        ob.data.vertices[i].co = (float(local[i, 0]), float(local[i, 1]), float(local[i, 2]))
    ob.data.update()
    ob.matrix_world = Matrix(layout)
    ob.parent = None
    local_coords = [(float(x.co.x), float(x.co.y), float(x.co.z)) for x in ob.data.vertices]
    import hashlib

    def co_sha1(points):
        h = hashlib.sha1()
        for p in points:
            h.update(("%.9f %.9f %.9f\n" % (p[0], p[1], p[2])).encode("ascii"))
        return h.hexdigest()

    data = {
        "object": name, "item": item, "tag": tag, "source_object": meta["source_object"],
        "n": int(len(v)), "faces": int(len(faces)),
        "ease": ease, "cap": float(cfg["cap"]), "widen": bool(cfg["widen"]),
        "collar": bool(cfg["collar"]), "wide": wide,
        "enclose": bool(cfg.get("enclose", False)),
        "cover": bool(cfg.get("cover", False)),
        "enclose_fit": enclose_stats, "cover_fit": cover_stats,
        "weights": weights,
        "collar_before": {"per": gaps_before,
                          "mean_mm": float(np.nanmean([g.get("gap_mean", np.nan)
                                                       for g in gaps_before])),
                          "p95_mm": float(np.nanmax([g.get("gap_p95", np.nan)
                                                     for g in gaps_before]))},
        "collar_after": {"per": gaps_after,
                         "mean_mm": float(np.nanmean([g.get("gap_mean", np.nan)
                                                      for g in gaps_after])),
                         "p95_mm": float(np.nanmax([g.get("gap_p95", np.nan)
                                                    for g in gaps_after]))},
        "collar_fit": collar_stats,
        "local_sha1": co_sha1(local_coords),
        "world_sha1": co_sha1([tuple(x) for x in v]),
        "strap_conform": strap_stats,
    }
    data["_npz"] = {"world_v": v, "faces": np.array(faces, dtype=object), "uv": uv,
                    "map_src": np.concatenate(map_src), "src_cat": meta["src_cat"],
                    "offs": np.array(offs), "body_v": meta["body_v"],
                    "body_f": np.array(meta["body_f"], dtype=object),
                    "ankle": meta["ankle"], "rest": rest, "walk": walk,
                    "foot": np.array(json.dumps([{k: (np.asarray(x[k]).tolist()
                                                     if isinstance(x[k], np.ndarray) else x[k])
                                                  for k in ("a", "b", "z0", "zax", "u0", "u1", "len",
                                                            "width", "instep", "ball", "w0")}
                                                 for x in (fr[0], fr[1])]))}
    return ob, data


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", required=True, help="AUTHORED blend (clothes-base.blend)")
    ap.add_argument("--template", required=True, help="build's fitted.blend; layout + local space")
    ap.add_argument("--spec", required=True, help="JSON {item: {source,ease,widen,cap,collar}}")
    ap.add_argument("--items", required=True)
    ap.add_argument("--races", default="M,F")
    ap.add_argument("--out", required=True)
    ap.add_argument("--tex-root", required=True)
    ap.add_argument("--cells-out", required=True)
    ap.add_argument("--report", required=True)
    args = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])
    items = [s.strip() for s in args.items.split(",") if s.strip()]
    races = [s.strip() for s in args.races.split(",") if s.strip()]
    args.out = os.path.abspath(args.out)
    args.source = os.path.abspath(args.source)
    args.template = os.path.abspath(args.template)
    os.makedirs(args.out, exist_ok=True)
    with open(args.spec, encoding="utf-8") as fh:
        spec = json.load(fh)
    if not os.path.isfile(args.source):
        raise SystemExit("authored blend not found: %s" % args.source)
    if not os.path.isfile(args.template):
        raise SystemExit("template blend not found: %s" % args.template)

    # The template is opened FIRST only to record each object's matrix_world: the recipe must know
    # the build's local space before it builds world geometry. Nothing in it is written.
    bpy.ops.wm.open_mainfile(filepath=args.template, load_ui=False)
    layouts = {}
    for item in items:
        for tag in races:
            name = "%s_%s" % (item, tag)
            ob = bpy.data.objects.get(name)
            if ob is None:
                raise SystemExit("template %s has no %s; the equip fit must run first"
                                 % (args.template, name))
            layouts[(item, tag)] = [list(row) for row in ob.matrix_world]
    log("template layouts", len(layouts))

    bpy.ops.wm.open_mainfile(filepath=args.source, load_ui=False)
    log("authored opened", args.source)
    report = {"source": args.source, "template": args.template, "items": items, "races": races,
              "textures": {}, "cells": {}}
    built = {}
    for item in items:
        cfg = dict(spec.get(item) or {})
        if not cfg:
            raise SystemExit("no spec for %r" % item)
        cfg.setdefault("ease", 1.06)
        cfg.setdefault("widen", True)
        cfg.setdefault("cap", WIDEN_CAP)
        cfg.setdefault("collar", True)
        cfg.setdefault("enclose", False)
        cfg.setdefault("cover", False)
        src_name = cfg.get("source") or DEFAULT_SOURCE.get(item, item)
        src = bpy.data.objects.get(src_name)
        if src is None:
            raise SystemExit("%s: authored object %r is not in %s" % (item, src_name, args.source))
        mats = [m for m in src.data.materials if m is not None]
        if not mats or mats[0].node_tree is None:
            raise SystemExit("%s: authored object %r has no material with a node tree"
                             % (item, src_name))
        mapping, tex_records = export_textures(item, mats, args.tex_root)
        material = authored_material(item, mats[0], mapping)
        report["textures"][item] = tex_records
        src_v, src_f = ev_mesh(src)
        e = np.array([[ed.vertices[0], ed.vertices[1]] for ed in src.data.edges])
        isl = islands(len(src_v), e)
        groups = pair_split(src_v, src_f, isl)
        me_src = src.data
        uvl = src.data.uv_layers.active
        for g in groups:
            cuv = [[tuple(uvl.data[me_src.polygons[fi].loop_indices[c]].uv)
                    for c in range(len(me_src.polygons[fi].vertices))] for fi in g["fidx"]]
            g["sv"], g["sf"], g["suv"], g["svmap"] = split_by_uv(g["v"], g["f"], cuv)
            log(item, "split", len(g["v"]), "->", len(g["sv"]), "verts")
        src_cat = np.vstack([g["v"] for g in groups])
        soff = [0, len(groups[0]["v"])]
        for tag in races:
            body = bpy.data.objects.get(BODY_NAME[tag])
            rig = bpy.data.objects.get(RIG_NAME[tag])
            if body is None or rig is None:
                raise SystemExit("%s: no body/rig %s/%s" % (item, BODY_NAME[tag], RIG_NAME[tag]))
            bv, bf = ev_mesh(body)
            meta = {"frames": foot_frames(bv), "body_v": bv, "body_f": bf,
                    "ankle": ankle_of(rig), "soff": soff, "src_cat": src_cat,
                    "source_object": src.name}
            ob, data = build_cell(item, tag, body, rig, src, cfg, layouts[(item, tag)],
                                  material, groups, meta)
            np.savez_compressed(os.path.join(args.out, "%s_%s.npz" % (item, tag)),
                                **data.pop("_npz"))
            built[(item, tag)] = ob
            report["cells"]["%s|%s" % (item, tag)] = data
            log("cell", data["object"], "n", data["n"], "collar",
                "%.1f->%.1f mm" % (data["collar_before"].get("mean_mm") or 0.0,
                                   data["collar_after"].get("mean_mm") or 0.0),
                "w", "%.6f..%.6f" % (data["weights"]["sum_min"], data["weights"]["sum_max"]))
    # The AUTHORED base also carries the shipped `<Item>_<tag>` objects (it is the record snapshot),
    # so a freshly built object can land as `.001`. The staging source must carry the exact name.
    for (item, tag), ob in built.items():
        want = "%s_%s" % (item, tag)
        old = bpy.data.objects.get(want)
        if old is not None and old is not ob:
            bpy.data.objects.remove(old, do_unlink=True)
        ob.name = want
        ob.data.name = want
    # The staging source carries ONLY the cells and their rigs: stage_fit reads coords, UVs,
    # weights, material names and the rig's bone set; bodies are not needed.
    keep = {"Hips", "Hips_Female"} | {ob.name for ob in built.values()}
    for ob in list(bpy.data.objects):
        if ob.name not in keep:
            bpy.data.objects.remove(ob, do_unlink=True)
    for ob in built.values():
        if ob.name not in bpy.context.scene.collection.objects:
            bpy.context.scene.collection.objects.link(ob)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=args.cells_out, copy=True)
    log("SAVED", args.cells_out)
    with open(args.report, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
    total = len(report["cells"])
    bad = [k for k, c in report["cells"].items()
           if not (0.999 <= c["weights"]["sum_min"] and c["weights"]["sum_max"] <= 1.001)]
    strap_bad = [k for k, c in report["cells"].items()
                 if (c.get("strap_conform") or {}).get("enabled")
                 and c["strap_conform"]["inside_frac_after"] > 0.02]
    log("SHOE_RIGID_SAVED|%s|cells=%d|weights_bad=%d" % (args.cells_out, total, len(bad)))
    if bad:
        raise SystemExit("weight sums outside 0.999..1.001 for %s" % ", ".join(bad))
    if strap_bad:
        raise SystemExit("strap conform left >2%% of the strap inside the foot for %s"
                         % ", ".join(strap_bad))


if __name__ == "__main__":
    main()
