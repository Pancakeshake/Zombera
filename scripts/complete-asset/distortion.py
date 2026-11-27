"""Shape-distortion metric for fitted garments.

WHY THIS FILE EXISTS
--------------------
`scorecard.py` scores a garment on orientation, clearance, body-through and tear. Every one of
those can read GOOD on a garment a person calls a distorted mess, because none of them asks
"is this still the shape that was authored?".  This module asks exactly that: it registers a
stage onto the authored source with a best SIMILARITY transform (uniform scale + rotation +
translation, Procrustes/Umeyama, det=+1) and reports what is left.

The similarity group is the point. A garment that has been scaled uniformly and moved onto the
body leaves nothing behind; a garment that has been squashed 1.4x along its length and 0.7x
across it, sheared, or bent, leaves a residual. So a residual is *non-similarity deformation*,
which is what "distorted" means here.

Two transforms are fitted:
  * similarity  - one scale for all axes (Umeyama).  `resid_mm` is what it cannot explain.
  * affine      - a full 3x3 linear map + translation, by least squares.  Its singular values
                  give the anisotropy `sv_max/sv_min`; >1 means the stage was scaled by
                  different factors on different axes (the boot `plan_separate` rail).

CORRESPONDENCE
--------------
Callers choose it and it is recorded in the report:
  * "index"   - same vertex count and the pipeline preserved vertex order. Only valid along the
                pipeline chain (retopo -> padded -> cut -> assembled -> fit), never across the
                authored source, whose topology is different.
  * "nearest" - for each stage vertex, the nearest source vertex, fitted on those pairs. Used for
                source -> any stage, because the retopo changes the vertex count.

Reported per stage: per-vertex residual p50/p95/max in mm, per-edge length ratio p5/p95, per-face
normal deviation p95 in degrees, per region, plus the fitted scale/rotation/translation and the
affine anisotropy. Regions are named by garment class (shoes/pants/shirt) and defined from the
body's own landmarks, so a region means the same thing at every stage.

PURE NUMPY, OPTIONAL BPY. The metric functions take arrays. `bpy_arrays()` is the only function
that touches Blender and is imported lazily, so this file imports cleanly in the host Python and
inside `scorecard_blender.py`.

USAGE (no Blender)
------------------
    import distortion as D
    rep = D.compare(src_v, dst_v, src_faces, dst_faces, src_edges, dst_edges,
                    landmarks=D.landmarks(body_v, bones), kind="pants",
                    correspondence="nearest")

USAGE (Blender)
---------------
    v, e, f = D.bpy_arrays("White_Shirt")          # evaluated, world metres
"""
from __future__ import annotations

import math

import numpy as np

DEG = 180.0 / math.pi


# ---------------------------------------------------------------------------------------------
# correspondence
# ---------------------------------------------------------------------------------------------
def nearest_vertex(src, dst, chunk=512):
    """Index into `src` of the nearest source vertex for every `dst` vertex."""
    src = np.asarray(src, dtype=np.float64)
    dst = np.asarray(dst, dtype=np.float64)
    out = np.empty(len(dst), dtype=np.int64)
    ss = (src * src).sum(1)
    for i in range(0, len(dst), chunk):
        d = dst[i:i + chunk]
        dist2 = (d * d).sum(1)[:, None] + ss[None, :] - 2.0 * d @ src.T
        out[i:i + chunk] = np.argmin(dist2, axis=1)
    return out


def _closest_on_triangles(p, A, B, C):
    """Closest point on each triangle (A,B,C) to the batch of points p. (P,3) x (F,3).

    Returns (pts (P,F,3), dist2 (P,F), inside (P,F)). Inside the prism of a face the plane
    projection is the answer; otherwise the closest point lies on one of the three edges.
    """
    P = len(p)
    F = len(A)
    pp = p[:, None, :]
    ab = B - A
    ac = C - A
    n = np.cross(ab, ac)
    nn = np.maximum((n * n).sum(1), 1e-20)
    ap = pp - A[None]
    t = (ap * n[None]).sum(2) / nn[None]
    proj = pp - n[None] * t[..., None]
    v0 = ab[None]
    v1 = ac[None]
    v2 = proj - A[None]
    d00 = (v0 * v0).sum(2)
    d01 = (v0 * v1).sum(2)
    d11 = (v1 * v1).sum(2)
    d20 = (v2 * v0).sum(2)
    d21 = (v2 * v1).sum(2)
    den = d00 * d11 - d01 * d01
    den = np.where(np.abs(den) < 1e-20, 1e-20, den)
    bv = (d11 * d20 - d01 * d21) / den
    bw = (d00 * d21 - d01 * d20) / den
    inside = (bv >= -1e-9) & (bw >= -1e-9) & (bv + bw <= 1 + 1e-9) & (nn[None] > 1e-20)

    def seg(a, b):
        e = b - a
        ee = np.maximum((e * e).sum(1), 1e-20)
        tt = np.clip(((pp - a[None]) * e[None]).sum(2) / ee[None], 0.0, 1.0)
        q = a[None] + e[None] * tt[..., None]
        return q, ((pp - q) ** 2).sum(2)

    q1, d1 = seg(A, B)
    q2, d2 = seg(B, C)
    q3, d3 = seg(C, A)
    qs = np.stack([q1, q2, q3], 2)              # (P,F,3,3)
    ds = np.stack([d1, d2, d3], 2)              # (P,F,3)
    k = np.argmin(ds, 2)
    qe = np.take_along_axis(qs, k[..., None, None].repeat(3, 3), 2)[:, :, 0, :]
    de = np.take_along_axis(ds, k[..., None], 2)[:, :, 0]
    dist = np.where(inside, ((pp - proj) ** 2).sum(2), de)
    pts = np.where(inside[..., None], proj, qe)
    return pts, dist, inside


def closest_on_surface(src, faces, dst, k=10):
    """For every `dst` point, the closest point on the source triangle surface.

    Returns (points (N,3), face_index (N,), distance (N,)). This is the correspondence that
    survives retopology: a vertex-to-vertex map on a remeshed garment reports the vertex spacing
    of the two meshes (tens of mm), not the shape difference.

    Only the triangles incident to the k nearest source vertices are tested. On a garment shell
    the closest surface point is on a triangle of a near vertex; testing all triangles is ~100x
    slower for the same answer in practice (checked on the shoe pair: identical to 1e-6 m).
    """
    src = np.asarray(src, dtype=np.float64)
    dst = np.asarray(dst, dtype=np.float64)
    tri = []
    for fi, f in enumerate(faces):
        if len(f) == 3:
            tri.append((f[0], f[1], f[2], fi))
        elif len(f) == 4:
            tri += [(f[0], f[1], f[2], fi), (f[0], f[2], f[3], fi)]
    T = np.array(tri, dtype=np.int64) if tri else np.zeros((0, 4), dtype=np.int64)
    if not len(T):
        raise ValueError("no triangles")
    A, B, C = src[T[:, 0]], src[T[:, 1]], src[T[:, 2]]
    inc = {}
    for t in range(len(T)):
        for vi in T[t, :3]:
            inc.setdefault(int(vi), []).append(t)
    k = max(1, min(k, len(src)))
    out_p = np.empty_like(dst)
    out_f = np.empty(len(dst), dtype=np.int64)
    out_d = np.empty(len(dst))
    ss = (src * src).sum(1)
    for i in range(0, len(dst), 256):
        d = dst[i:i + 256]
        dist2 = (d * d).sum(1)[:, None] + ss[None, :] - 2.0 * d @ src.T
        near = np.argpartition(dist2, k - 1, axis=1)[:, :k]
        for j in range(len(d)):
            cand = set()
            for vi in near[j]:
                cand.update(inc.get(int(vi), ()))
            if not cand:
                cand = set(range(len(T)))
            idx = np.fromiter(cand, dtype=np.int64)
            q, dd, _ins = _closest_on_triangles(d[j][None, :], A[idx], B[idx], C[idx])
            b = int(np.argmin(dd[0]))
            out_p[i + j] = q[0, b]
            out_d[i + j] = math.sqrt(max(dd[0, b], 0.0))
            out_f[i + j] = T[idx[b], 3]
    return out_p, out_f, out_d


def fit_surface(src, src_faces, dst, iterations=3):
    """ICP: similarity dst->src fitted on closest-SURFACE pairs. Returns (s,R,t,cp,resid_mm)."""
    src = np.asarray(src, dtype=np.float64)
    dst = np.asarray(dst, dtype=np.float64)
    ls = math.sqrt(((src - src.mean(0)) ** 2).sum(1).mean())
    ld = math.sqrt(((dst - dst.mean(0)) ** 2).sum(1).mean())
    s, R, t = max(ls / max(ld, 1e-9), 1e-6), np.eye(3), src.mean(0) - dst.mean(0)
    cp = None
    for _ in range(iterations):
        moved = apply_similarity(dst, s, R, t)
        cp, _fi, d = closest_on_surface(src, src_faces, moved)
        s, R, t = similarity(dst, cp)
    resid = np.linalg.norm(apply_similarity(dst, s, R, t) - cp, axis=1) * 1000.0
    return s, R, t, cp, resid
    return 1 if v >= 0 else -1


def _sdof(v):
    return 1 if v >= 0 else -1


def similarity(dst, src, weights=None):
    """Least-squares similarity mapping dst -> src. Returns (s, R, t).

    Umeyama (1991), with det(R) forced to +1: a reflection can fit a near-symmetric body as well
    as a rotation and silently mirrors the mesh, so it is never allowed (see AGENTS.md, export
    findings #2). `weights` is an optional per-pair weight.
    """
    dst = np.asarray(dst, dtype=np.float64)
    src = np.asarray(src, dtype=np.float64)
    if weights is None:
        w = np.full(len(dst), 1.0 / len(dst))
    else:
        w = np.asarray(weights, dtype=np.float64)
        w = w / w.sum()
    md = (dst * w[:, None]).sum(0)
    ms = (src * w[:, None]).sum(0)
    d = dst - md
    s = src - ms
    cov = (s * w[:, None]).T @ d                       # 3x3
    U, S, Vt = np.linalg.svd(cov)
    Dm = np.diag([1.0, 1.0, _sdof(np.linalg.det(U @ Vt))])
    R = U @ Dm @ Vt                                    # maps dst into src orientation
    var = (w * (d * d).sum(1)).sum()
    scale = float(np.trace(np.diag(S) @ Dm) / max(var, 1e-12))
    t = ms - scale * (R @ md)
    return scale, R, t


def affine(dst, src, weights=None):
    """Full affine dst -> src by weighted least squares. Returns (A, t)."""
    dst = np.asarray(dst, dtype=np.float64)
    src = np.asarray(src, dtype=np.float64)
    if weights is None:
        w = np.full(len(dst), 1.0 / len(dst))
    else:
        w = np.asarray(weights, dtype=np.float64)
        w = w / w.sum()
    md = (dst * w[:, None]).sum(0)
    ms = (src * w[:, None]).sum(0)
    X = np.hstack([dst - md, np.ones((len(dst), 1))])
    WX = X * w[:, None]
    G = X.T @ WX + np.eye(4) * 1e-9
    B = WX.T @ (src - ms)
    sol = np.linalg.solve(G, B)
    return sol[:3].T, ms - sol[:3].T @ md


def apply_similarity(v, s, R, t):
    return (s * (np.asarray(v, dtype=np.float64) @ R.T)) + t


# ---------------------------------------------------------------------------------------------
# per-vertex / per-edge / per-face
# ---------------------------------------------------------------------------------------------
def vertex_residual(src, dst, correspondence="nearest", pairs=None, src_faces=None):
    """Align `dst` onto `src`; return (residual_mm for every dst vertex, fitted params, pairs).

    "surface" (preferred for source->stage): ICP on closest-point-on-source-surface pairs. This is
              the only correspondence that survives a retopo, where vertex-to-vertex measures the
              two meshes' vertex spacing rather than the shape difference.
    "nearest": vertex-to-vertex.
    "index":   pairs are (dst_i, src_i); requires equal counts.
    """
    if correspondence == "surface":
        if src_faces is None:
            raise ValueError("surface correspondence needs src_faces")
        s, R, t, cp, resid = fit_surface(src, src_faces, dst)
        return resid, {"scale": s, "R": R.tolist(), "t": t.tolist(),
                       "correspondence": "surface", "pairs": cp}
    if correspondence == "index":
        if len(src) != len(dst):
            raise ValueError("index correspondence needs equal counts: %d vs %d" % (len(src), len(dst)))
        idx = np.arange(len(dst))
    elif pairs is not None:
        idx = np.asarray(pairs, dtype=np.int64)
    else:
        idx = nearest_vertex(src, dst)
    s, R, t = similarity(dst, src[idx])
    moved = apply_similarity(dst, s, R, t)
    resid = np.linalg.norm(moved - src[idx], axis=1) * 1000.0
    return resid, {"scale": s, "R": R.tolist(), "t": t.tolist(),
                   "correspondence": correspondence, "pairs": idx}


def edge_ratio(src, dst, src_edges, dst_edges=None, correspondence="index", pairs=None):
    """Per-edge length ratio dst/src, carried through the correspondence.

    index:   dst_edges must be src_edges (same topology and index order).
    nearest: each SOURCE edge's two ends are mapped to their nearest dst vertex; the ratio is the
             length of that destination chord over the source edge. A chord, not necessarily a
             mesh edge - it is still the local stretch at that point.
    """
    src = np.asarray(src, dtype=np.float64)
    dst = np.asarray(dst, dtype=np.float64)
    e = np.asarray(src_edges, dtype=np.int64)
    if correspondence == "index":
        if dst_edges is None:
            raise ValueError("index edge_ratio needs dst_edges")
        f = np.asarray(dst_edges, dtype=np.int64)
        if len(f) != len(e):
            raise ValueError("index edge_ratio needs matching edge counts")
        ls = np.linalg.norm(src[e[:, 0]] - src[e[:, 1]], axis=1)
        ld = np.linalg.norm(dst[f[:, 0]] - dst[f[:, 1]], axis=1)
    else:
        m = nearest_vertex(dst, src)                   # src vertex -> nearest dst vertex
        ls = np.linalg.norm(src[e[:, 0]] - src[e[:, 1]], axis=1)
        ld = np.linalg.norm(dst[m[e[:, 0]]] - dst[m[e[:, 1]]], axis=1)
    ok = ls > 1e-9
    return ld[ok] / ls[ok]


def edge_ratio_nearest(src, dst, src_edges, dst_edges):
    """Length ratio for every DST edge against the nearest SOURCE edge by midpoint.

    Matching by midpoint keeps this a local per-edge ratio without needing a vertex map; it is the
    right choice when the two meshes have different topology.
    """
    src = np.asarray(src, dtype=np.float64)
    dst = np.asarray(dst, dtype=np.float64)
    se = np.asarray(src_edges, dtype=np.int64)
    de = np.asarray(dst_edges, dtype=np.int64)
    sm = 0.5 * (src[se[:, 0]] + src[se[:, 1]])
    sl = np.linalg.norm(src[se[:, 0]] - src[se[:, 1]], axis=1)
    dm = 0.5 * (dst[de[:, 0]] + dst[de[:, 1]])
    dl = np.linalg.norm(dst[de[:, 0]] - dst[de[:, 1]], axis=1)
    m = nearest_vertex(sm, dm)
    ok = sl[m] > 1e-9
    return dl[ok] / sl[m][ok]


def face_normals(v, faces):
    """Unit face normals; degenerate faces get a zero vector (filtered by the caller)."""
    out = np.zeros((len(faces), 3))
    for i, f in enumerate(faces):
        if len(f) < 3:
            continue
        p = v[list(f)]
        n = np.cross(p[1] - p[0], p[2] - p[0])
        ln = np.linalg.norm(n)
        if ln > 1e-12:
            out[i] = n / ln
    return out


def face_centres(v, faces):
    return np.array([v[list(f)].mean(0) if len(f) else (0, 0, 0) for f in faces])


def normal_deviation(src, dst, src_faces, dst_faces=None, correspondence="index"):
    """Angle in degrees between corresponding face normals; p95/max are reported by the caller."""
    ns = face_normals(src, src_faces)
    if correspondence == "index":
        if dst_faces is None:
            raise ValueError("index normal_deviation needs dst_faces")
        nd = face_normals(dst, dst_faces)
        if len(nd) != len(ns):
            raise ValueError("index normal_deviation needs matching face counts")
    else:
        nd = face_normals(dst, dst_faces)
        cs = face_centres(src, src_faces)
        cd = face_centres(dst, dst_faces)
        m = nearest_vertex(cs, cd)
        ns = ns[m]
    good = (np.linalg.norm(ns, axis=1) > 0.5) & (np.linalg.norm(nd, axis=1) > 0.5)
    dot = np.clip((ns[good] * nd[good]).sum(1), -1.0, 1.0)
    # folded: the authored sources carry inconsistent winding, so a signed angle reports 180 deg
    # on a correctly-shaped face. Orientation is the scorecard's job, shape is this module's.
    return np.degrees(np.arccos(np.abs(dot)))


# ---------------------------------------------------------------------------------------------
# landmarks + regions
# ---------------------------------------------------------------------------------------------
def landmarks(body, bones=None):
    """Body landmarks in world metres, from the mesh (bones refine ankle/knee/shoulder)."""
    body = np.asarray(body, dtype=np.float64)
    lo, hi = body.min(0), body.max(0)
    h = float(hi[2] - lo[2])
    torso = body[(np.abs(body[:, 2] - (lo[2] + 0.55 * h)) < 0.10 * h)]
    cx = float(np.median(body[:, 0])) if len(body) else 0.0
    lm = {"lo": lo.tolist(), "hi": hi.tolist(), "height": h, "cx": cx,
          "z_ankle": lo[2] + 0.045 * h, "z_knee": lo[2] + 0.28 * h,
          "z_hip": lo[2] + 0.52 * h, "z_shoulder": lo[2] + 0.80 * h,
          "z_neck": lo[2] + 0.86 * h, "z_waist": lo[2] + 0.60 * h,
          "crotch_z": lo[2] + 0.50 * h, "waist_width": float(torso[:, 0].max() - torso[:, 0].min()) if len(torso) else 0.4,
          "feet": [], "arms": {}}
    # narrowest torso band: the body's own waist
    best = None
    z0 = lo[2] + 0.50 * h
    z1 = lo[2] + 0.72 * h
    for z in np.arange(z0, z1, 0.005):
        band = body[(np.abs(body[:, 2] - z) < 0.005) & (np.abs(body[:, 0] - cx) < 0.28)]
        if len(band) < 8:
            continue
        w = float(band[:, 0].max() - band[:, 0].min())
        if best is None or w < best[0]:
            best = (w, z)
    if best:
        lm["waist_width"], lm["z_waist"] = best
    if bones:
        def head(n):
            return np.array(bones[n]["head"]) if n in bones else None

        def tail(n):
            return np.array(bones[n]["tail"]) if n in bones else None
        if head("Hips") is not None:
            lm["z_hip"] = float(head("Hips")[2])
        up = [head("LeftUpLeg"), head("RightUpLeg")]
        if all(p is not None for p in up):
            lm["crotch_z"] = float(min(p[2] for p in up))
            lm["z_hip"] = float(max(p[2] for p in up))
        if head("LeftLeg") is not None:
            lm["z_knee"] = float(head("LeftLeg")[2])
        if head("LeftArm") is not None:
            lm["z_shoulder"] = float(head("LeftArm")[2])
        if head("Neck") is not None:
            lm["z_neck"] = float(head("Neck")[2])
        for side in ("Left", "Right"):
            a = head(side + "Foot")
            t = tail(side + "ToeBase")
            if a is None or t is None:
                continue
            fwd = np.array([t[0] - a[0], t[1] - a[1], 0.0])
            n = np.linalg.norm(fwd)
            if n < 1e-6:
                continue
            fwd /= n
            acr = np.array([-fwd[1], fwd[0], 0.0])
            lm["feet"].append({"side": side, "ankle": a.tolist(), "toe": t.tolist(),
                               "fwd": fwd.tolist(), "acr": acr.tolist()})
            lm["z_ankle"] = float(a[2])
        for side in ("Left", "Right"):
            a, w = head(side + "Arm"), head(side + "Hand")
            if a is not None and w is not None:
                lm["arms"][side] = {"shoulder": a.tolist(), "wrist": w.tolist()}
    return lm


def region_masks(coords, kind, lm):
    """Named region masks for one stage's vertices (world metres).

    pants:  waist/hip/thigh/knee/ankle by the garment's own z quantiles, so a garment that has
            been moved down still reports its own bands. `Kind.PANTS_REGION_Z` records the cuts.
    shirt:  hem/torso/shoulders/collar by z, sleeves by proximity to the shoulder->wrist segment.
    shoes:  per foot, from the foot's own forward/across frame: sole (low z), collar (high z),
            toe (front of the footprint), heel (back), vamp (the rest).
    """
    coords = np.asarray(coords, dtype=np.float64)
    z = coords[:, 2]
    zlo, zhi = float(z.min()), float(z.max())
    span = max(zhi - zlo, 1e-9)
    q = (z - zlo) / span
    out = {}
    if kind == "pants":
        cuts = {"waist": (0.94, 1.01), "hip": (0.80, 0.94), "thigh": (0.55, 0.80),
                "knee": (0.28, 0.55), "ankle": (0.0, 0.12)}
        out.update({k: (q >= a) & (q < b) for k, (a, b) in cuts.items()})
    elif kind == "shirt":
        cx = float(np.median(coords[:, 0]))
        half = max(float(coords[:, 0].max() - coords[:, 0].min()) / 2.0, 1e-9)
        out["hem"] = q <= 0.08
        out["torso"] = (q > 0.08) & (q <= 0.55)
        out["shoulders"] = (q > 0.55) & (q <= 0.80)
        out["collar"] = (q > 0.80) & (np.abs(coords[:, 0] - cx) < 0.35 * half)
        sleeve = np.zeros(len(coords), dtype=bool)
        for side, a in (lm.get("arms") or {}).items():
            s = np.array(a["shoulder"])
            w = np.array(a["wrist"])
            ab = w - s
            t = np.clip(((coords - s) @ ab) / max(ab @ ab, 1e-12), 0.0, 1.0)
            d = np.linalg.norm(coords - (s + t[:, None] * ab), axis=1)
            sleeve |= (d < 0.16) & (t > 0.12) & (q > 0.15)
        out["sleeves"] = sleeve
    elif kind == "shoes":
        feet = lm.get("feet") or []
        for name in ("toe", "vamp", "heel", "sole", "collar"):
            out[name] = np.zeros(len(coords), dtype=bool)
        if not feet:
            for name in out:
                out[name] = q >= 0.0
            return out
        ankles = np.array([f["ankle"] for f in feet])
        owner = np.argmin(np.linalg.norm(coords[:, None, :] - ankles[None, :, :], axis=2), axis=1)
        for fi, f in enumerate(feet):
            m = owner == fi
            if not m.any():
                continue
            p = coords[m]
            an = np.array(f["ankle"])
            fwd = np.array(f["fwd"])
            u = (p - an) @ fwd
            zz = p[:, 2]
            zu, zl = zz.max(), zz.min()
            hh = max(zu - zl, 1e-9)
            umax = max(u.max(), 1e-9)
            low = zz <= zl + 0.18 * hh
            high = zz >= zu - 0.25 * hh
            front = u >= 0.62 * umax
            back = u <= 0.22 * umax
            sub = {name: np.zeros(len(p), dtype=bool) for name in out}
            sub["sole"] = low
            sub["collar"] = high
            sub["toe"] = front & ~low & ~high
            sub["heel"] = back & ~low & ~high
            sub["vamp"] = ~(low | high | front | back)
            for name in out:
                idx = np.where(m)[0]
                out[name][idx] = sub[name]
    elif kind == "gloves":
        out["hands"] = np.ones(len(coords), dtype=bool)
    else:
        raise ValueError("unknown garment class %r" % kind)
    return out


# ---------------------------------------------------------------------------------------------
# specific measures
# ---------------------------------------------------------------------------------------------
def _pct(a, p):
    return float(np.percentile(a, p)) if len(a) else None


def ring_metrics(coords, mask):
    """Cuff ring: circularity 4*pi*A/P^2 from the XY convex hull, radial stretch max_r/min_r."""
    p = np.asarray(coords)[mask]
    if len(p) < 8:
        return None
    xy = p[:, :2]
    c = xy.mean(0)
    r = np.linalg.norm(xy - c, axis=1)
    hull = _convex_hull(xy)
    area = abs(_poly_area(hull)) if len(hull) >= 3 else 0.0
    per = float(np.linalg.norm(np.diff(np.vstack([hull, hull[:1]]), axis=0), axis=1).sum()) if len(hull) >= 3 else 0.0
    circ = (4.0 * math.pi * area / (per * per)) if per > 1e-9 else None
    return {"n": int(len(p)), "radius_mean_mm": float(r.mean() * 1000.0),
            "stretch": float(r.max() / max(r.min(), 1e-9)),
            "circularity": circ, "perimeter_mm": per * 1000.0,
            "z": float(p[:, 2].mean())}


def _convex_hull(xy):
    pts = sorted(set(map(tuple, np.round(xy, 9).tolist())))
    if len(pts) <= 2:
        return np.array(pts)

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lower, upper = [], []
    for p in pts:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0:
            lower.pop()
        lower.append(p)
    for p in reversed(pts):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0:
            upper.pop()
        upper.append(p)
    return np.array(lower[:-1] + upper[:-1])


def _poly_area(poly):
    if len(poly) < 3:
        return 0.0
    x, y = poly[:, 0], poly[:, 1]
    return 0.5 * float(np.dot(x, np.roll(y, -1)) - np.dot(y, np.roll(x, -1)))


def sole_thickness(verts, faces, sole_mask, grid=(9, 17)):
    """Median 1st->2nd upward hit over the sole footprint, in mm (same definition as the fit's
    `boot_sole_thickness`). Vertical ray-triangle casts, pure numpy."""
    v = np.asarray(verts, dtype=np.float64)
    fp = v[sole_mask]
    if len(fp) < 8 or not faces:
        return None
    x0, x1 = fp[:, 0].min(), fp[:, 0].max()
    y0, y1 = fp[:, 1].min(), fp[:, 1].max()
    z0 = fp[:, 2].min()
    h = fp[:, 2].max() - z0
    if x1 - x0 < 1e-6 or y1 - y0 < 1e-6 or h < 1e-6:
        return None
    tri = []
    for f in faces:
        if len(f) == 3:
            tri.append(f)
        elif len(f) == 4:
            tri += [[f[0], f[1], f[2]], [f[0], f[2], f[3]]]
    T = np.asarray(tri, dtype=np.int64)
    if not len(T):
        return None
    A = v[T[:, 0]]
    B = v[T[:, 1]]
    C = v[T[:, 2]]
    e1, e2 = B - A, C - A
    vals = []
    for ix in range(grid[0]):
        for iy in range(grid[1]):
            px = x0 + (x1 - x0) * (ix + 0.5) / grid[0]
            py = y0 + (y1 - y0) * (iy + 0.5) / grid[1]
            # Möller-Trumbore, vertical ray (0,0,1) from z0-0.02
            o = np.array([px, py, z0 - 0.02])
            d = np.array([0.0, 0.0, 1.0])
            pv = np.cross(d, e2)
            det = (e1 * pv).sum(1)
            ok = np.abs(det) > 1e-12
            if not ok.any():
                continue
            inv = np.zeros_like(det)
            inv[ok] = 1.0 / det[ok]
            tv = o - A
            uu = (tv * pv).sum(1) * inv
            qv = np.cross(tv, e1)
            vv = (d * qv).sum(1) * inv
            tt = (e2 * qv).sum(1) * inv
            hit = ok & (uu >= 0) & (uu <= 1) & (vv >= 0) & (uu + vv <= 1) & (tt > 0)
            if not hit.any():
                continue
            zs = np.sort(o[2] + tt[hit])
            if len(zs) < 2:
                continue
            first = zs[0]
            if first - z0 > 0.30 * h:
                continue
            second = zs[1]
            vals.append(second - first)
    if not vals:
        return None
    return float(np.median(vals) * 1000.0)


def shoe_measures(verts, lm, side=None, region=None):
    """Length/width/height, sole thickness, toe-spring and heel height per foot."""
    v = np.asarray(verts, dtype=np.float64)
    out = {}
    feet = lm.get("feet") or []
    if not feet:
        return out
    ankles = np.array([f["ankle"] for f in feet])
    owner = np.argmin(np.linalg.norm(v[:, None, :] - ankles[None, :, :], axis=2), axis=1)
    for fi, f in enumerate(feet):
        if side and f["side"] != side:
            continue
        m = owner == fi
        if m.sum() < 8:
            continue
        p = v[m]
        an = np.array(f["ankle"])
        fwd, acr = np.array(f["fwd"]), np.array(f["acr"])
        u = (p - an) @ fwd
        w = (p - an) @ acr
        z = p[:, 2]
        rd = {"n": int(m.sum()), "length_m": float(u.max() - u.min()),
              "width_m": float(w.max() - w.min()), "height_m": float(z.max() - z.min())}
        rd["toe_spring_mm"] = float((np.percentile(z[u >= 0.90 * u.max()], 90) - z.min()) * 1000.0) if (u >= 0.90 * u.max()).any() else None
        heel = (u <= 0.22 * u.max()) & (z > z.min() + 0.18 * (z.max() - z.min()))
        rd["heel_height_m"] = float(z[heel].max() - z.min()) if heel.any() else None
        sole_full = m & (v[:, 2] <= z.min() + 0.18 * (z.max() - z.min()))
        rd["sole_thickness_mm"] = sole_thickness(v, (region or {}).get("faces") or [], sole_full)
        out[f["side"]] = rd
    return out


def island_labels(edges, nv):
    """Union-find island id per vertex (pure numpy)."""
    par = np.arange(nv, dtype=np.int64)

    def find(a):
        while par[a] != a:
            par[a] = par[par[a]]
            a = par[a]
        return a

    for a, b in np.asarray(edges):
        ra, rb = find(int(a)), find(int(b))
        if ra != rb:
            par[rb] = ra
    return np.array([find(i) for i in range(nv)])


def island_gaps(verts, labels, max_gap_mm=4.0, limit_pairs=4000):
    """For every pair of islands that touch (min vertex gap <= max_gap_mm) in this stage, the gap.

    Returns a dict keyed 'i:j' -> min distance in mm. Comparing the same key across stages shows
    which islands move apart: a seam that was closed and is now open.
    """
    v = np.asarray(verts, dtype=np.float64)
    ids = sorted(set(labels.tolist()))
    groups = {i: v[labels == i] for i in ids}
    out = {}
    for ai, i in enumerate(ids):
        for j in ids[ai + 1:]:
            a, b = groups[i], groups[j]
            if len(a) * len(b) > 4000000:
                continue
            d = np.sqrt(((a[:, None, :] - b[None, :, :]) ** 2).sum(2)).min()
            if d * 1000.0 <= max_gap_mm:
                out["%d:%d" % (i, j)] = float(d * 1000.0)
            if len(out) > limit_pairs:
                return out
    return out


# ---------------------------------------------------------------------------------------------
# one-call comparison
# ---------------------------------------------------------------------------------------------
PANTS_REGION_Z = {"waist": (0.94, 1.01), "hip": (0.80, 0.94), "thigh": (0.55, 0.80),
                  "knee": (0.28, 0.55), "ankle": (0.0, 0.12)}


def compare(src, dst, src_faces, dst_faces, src_edges, dst_edges, landmarks, kind,
            correspondence="nearest", dst_edges_index=None, src_islands=None, regions=None):
    """Full distortion report for one stage against the source.

    `landmarks` is D.landmarks(body, bones) in the STAGE's world frame.
    `regions`, when given, is a dict of masks over the STAGE's vertices (the caller may carry
    labels across from a body-frame stage, which is how the anatomy labels stay valid when the
    source itself sits in an arbitrary display frame).
    Edge ratios are reported only when the correspondence allows it: index when the caller passes
    `dst_edges_index` (the stage's own edges, matching the source's index order), else source
    edges carried through the nearest map.
    """
    resid, fit = vertex_residual(src, dst, correspondence, src_faces=src_faces)
    moved = apply_similarity(dst, fit["scale"], np.array(fit["R"]), np.array(fit["t"]))
    target = fit["pairs"]
    if correspondence != "surface":
        target = src[np.asarray(target, dtype=np.int64)]
    A, _at = affine(dst, target)
    sv = np.linalg.svd(A, compute_uv=False)
    try:
        if correspondence == "index":
            er = edge_ratio(src, dst, src_edges, dst_edges=dst_edges_index,
                            correspondence="index")
        else:
            er = edge_ratio_nearest(src, dst, src_edges, dst_edges)
    except ValueError:
        er = np.array([])
    try:
        if correspondence == "index":
            nd = normal_deviation(src, dst, src_faces, dst_faces, "index")
        else:
            nd = normal_deviation(src, moved, src_faces, dst_faces, "nearest")
    except ValueError:
        nd = np.array([])
    regs = region_masks(moved, kind, landmarks) if regions is None else regions
    rep = {
        "correspondence": correspondence,
        "resid_mm": {"p50": _pct(resid, 50), "p95": _pct(resid, 95), "max": float(resid.max()),
                     "mean": float(resid.mean())},
        "edge_ratio": {"p5": _pct(er, 5), "p50": _pct(er, 50), "p95": _pct(er, 95),
                       "n": int(len(er))},
        "normal_deg": {"p95": _pct(nd, 95), "max": float(nd.max()) if len(nd) else None,
                       "n": int(len(nd))},
        "fit": {"scale": fit["scale"], "R": fit["R"], "t": fit["t"]},
        "affine": {"A": A.tolist(), "sv": sv.tolist(),
                   "anisotropy": float(sv.max() / max(sv.min(), 1e-9))},
        "region_resid_mm": {k: {"n": int(m.sum()),
                                "p50": _pct(resid[m], 50),
                                "p95": _pct(resid[m], 95),
                                "max": float(resid[m].max()) if m.any() else None}
                            for k, m in regs.items()},
    }
    return rep, resid, moved, fit


# ---------------------------------------------------------------------------------------------
# optional Blender side
# ---------------------------------------------------------------------------------------------
def bpy_arrays(name):
    """Evaluated world-space (verts, edges, faces) for an object in the open blend."""
    import bpy
    ob = bpy.data.objects.get(name)
    if ob is None:
        raise KeyError(name)
    dg = bpy.context.evaluated_depsgraph_get()
    eo = ob.evaluated_get(dg)
    me = eo.to_mesh()
    mw = np.array(eo.matrix_world, dtype=np.float64)
    n = len(me.vertices)
    co = np.empty(n * 3)
    me.vertices.foreach_get("co", co)
    v = co.reshape(n, 3) @ mw[:3, :3].T + mw[:3, 3]
    ne = len(me.edges)
    e = np.empty(ne * 2, dtype=np.int32)
    me.edges.foreach_get("vertices", e)
    faces = [list(p.vertices) for p in me.polygons]
    eo.to_mesh_clear()
    return v, e.reshape(ne, 2), faces


if __name__ == "__main__":
    # self-check: a known similarity must leave zero residual, a squash must not
    rng = np.random.default_rng(7)
    a = rng.normal(size=(200, 3))
    R = np.linalg.qr(rng.normal(size=(3, 3)))[0]
    if np.linalg.det(R) < 0:
        R[:, 0] *= -1
    b = 1.7 * a @ R.T + np.array([2.0, -3.0, 0.5])
    r, _ = vertex_residual(a, b, "index")
    print("similarity residual p95 mm =", _pct(r, 95))
    c = b.copy()
    c[:, 0] *= 1.6
    r2, _ = vertex_residual(a, c, "index")
    print("squashed residual p95 mm =", _pct(r2, 95))
    A, _t = affine(a, c)
    sv = np.linalg.svd(A, compute_uv=False)
    print("affine anisotropy =", sv.max() / sv.min())
