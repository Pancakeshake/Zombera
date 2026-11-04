"""Post-fit shoe enclosure: conform closed shoes to the UMA Feet slot, fix Black_Thongs.

Runs on a fitted blend (a COPY) and writes a new blend with the shoe objects' vertices moved.
Nothing else is modified: object transforms, topology, UVs, materials and vertex groups stay put, so
the shipped weights are the shipped weights (same vertex count and indices).

    blender -b <copy.blend> --python scripts\\blender\\fit_shoe_enclose.py -- \
        --out <new.blend> --metrics <json> [--items a,b] [--tags M,F] [--only Item_Tag]

Method (see artifacts\\shoefit\\REPORT.md):
  1. plan-normalise each shoe side to the placed Feet slot's footprint (smooth x/y warp, faded above
     the ankle so a boot shaft keeps its authored shape);
  2. conform the INNER wall to the foot surface + 2 mm with a smoothed volumetric displacement field
     (inner/outer wall paired by nearest neighbour so the shell thickness is preserved), iterated;
  3. lift the collar rim to >= 5 mm above the slot's ankle seam ring (the opening stays an opening);
  4. restore the outer sole bottom to  foot sole z - authored sole thickness, measured from the
     shipped mesh;
  5. Black_Thongs: same field but no collar, plan-normalised sole, slab flattened, straps pulled to
     <= 2 mm over the skin.
"""
import argparse
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.kdtree import KDTree

ROOT = r"A:\Zombera"
sys.path.insert(0, os.path.join(ROOT, "scripts", "complete-asset"))
import scorecard_blender as SB  # noqa: E402  (measurement only; never edits anything)

CLOSED = ["Red_Joggers", "Black_Canvas_Shoes", "Black_Dress_Shoes", "Camo_boots",
          "Swat Boots", "Brown_Cowboy_Boots"]
OPEN = ["Black_Thongs"]
ITEMS = CLOSED + OPEN
CLEARANCE_M = 0.002
COLLAR_OVERLAP_M = 0.005
PLAN_MARGIN = 0.011
THONG_PLAN_MARGIN = 0.009


# ------------------------------------------------------------------------------------------------
# helpers
# ------------------------------------------------------------------------------------------------
def log(*a):
    print("ENCLOSE", *a, flush=True)


def bbox(v):
    return v.min(0), v.max(0)


def smoothstep(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3.0 - 2.0 * x)


def vertex_normals(v, polys):
    n = np.zeros_like(v)
    for p in polys:
        a, b, c = v[p[0]], v[p[1]], v[p[2]]
        fn = np.cross(b - a, c - a)
        for i in p:
            n[i] += fn
    ln = np.linalg.norm(n, axis=1)
    ln[ln < 1e-12] = 1.0
    return n / ln[:, None]


def boundary_loops(edges, polys):
    """Loops of edges used by exactly one polygon."""
    count = {}
    for p in polys:
        for k in range(len(p)):
            a, b = int(p[k]), int(p[(k + 1) % len(p)])
            e = (a, b) if a < b else (b, a)
            count[e] = count.get(e, 0) + 1
    bedges = [e for e, c in count.items() if c == 1]
    adj = {}
    for a, b in bedges:
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    seen = set()
    loops = []
    for start in adj:
        if start in seen:
            continue
        stack = [start]
        seen.add(start)
        loop = []
        while stack:
            i = stack.pop()
            loop.append(i)
            for j in adj.get(i, ()):
                if j not in seen:
                    seen.add(j)
                    stack.append(j)
        loops.append(loop)
    return loops


def mesh_islands(n, edges):
    adj = [[] for _ in range(n)]
    for a, b in edges:
        adj[int(a)].append(int(b))
        adj[int(b)].append(int(a))
    seen = np.zeros(n, bool)
    out = []
    for s in range(n):
        if seen[s]:
            continue
        st = [s]
        seen[s] = True
        c = []
        while st:
            i = st.pop()
            c.append(i)
            for j in adj[i]:
                if not seen[j]:
                    seen[j] = True
                    st.append(j)
        out.append(c)
    return sorted(out, key=len, reverse=True)


def nearest_tf(src, dst):
    tree = KDTree(len(dst))
    for i, p in enumerate(dst):
        tree.insert(Vector(p), i)
    tree.balance()
    return [tree.find(Vector(p))[1] for p in src]


def smooth_displacement(v, D, sigma, radius, base=None, base_w=0.0):
    """Gaussian volumetric smoothing of a sparse displacement field."""
    n = len(v)
    tree = KDTree(n)
    for i, p in enumerate(v):
        tree.insert(Vector(p), i)
    tree.balance()
    out = np.zeros_like(D)
    sig2 = 2.0 * sigma * sigma
    for i in range(n):
        num = np.zeros(3)
        den = 1e-12
        for _co, j, d in tree.find_range(Vector(v[i]), radius):
            w = math.exp(-(d * d) / sig2)
            num += w * D[j]
            den += w
        out[i] = num / den
        if base is not None and base_w:
            out[i] = out[i] * (1.0 - base_w) + base[i] * base_w
    return out


def laplacian(v, F, passes=1, alpha=0.5):
    nb = [[] for _ in range(len(v))]
    for a, b in F:
        nb[int(a)].append(int(b))
        nb[int(b)].append(int(a))
    out = v.copy()
    for _ in range(passes):
        new = out.copy()
        for i, n in enumerate(nb):
            if not n:
                continue
            new[i] = out[i] * (1.0 - alpha) + out[n].mean(0) * alpha
        out = new
    return out


def uv_stretch(me, old_v, new_v, polys):
    if not me.uv_layers.active:
        return None
    uvl = me.uv_layers.active.data
    ratios = []
    for poly in me.polygons:
        idx = list(poly.loop_indices)
        if len(idx) < 3:
            continue
        uv = np.array([[uvl[li].uv[0], uvl[li].uv[1]] for li in idx])
        a_uv = 0.0
        for k in range(1, len(idx) - 1):
            a_uv += 0.5 * abs((uv[k][0] - uv[0][0]) * (uv[k + 1][1] - uv[0][1])
                              - (uv[k + 1][0] - uv[0][0]) * (uv[k][1] - uv[0][1]))
        verts = [me.loops[li].vertex_index for li in idx]
        o = old_v[verts]
        n = new_v[verts]
        a_o = 0.0
        a_n = 0.0
        for k in range(1, len(verts) - 1):
            a_o += 0.5 * np.linalg.norm(np.cross(o[k] - o[0], o[k + 1] - o[0]))
            a_n += 0.5 * np.linalg.norm(np.cross(n[k] - n[0], n[k + 1] - n[0]))
        if a_o > 1e-10 and a_n > 1e-10:
            r = a_o / a_n
            ratios.append(max(r, 1.0 / r))
    if not ratios:
        return None
    return {"p50": float(np.median(ratios)), "p95": float(np.percentile(ratios, 95)),
            "max": float(max(ratios))}


# ------------------------------------------------------------------------------------------------
# per-object work
# ------------------------------------------------------------------------------------------------
class Side:
    def __init__(self, name, foot_v, foot_polys, seam_pts, foot_normals=None,
                 extra_v=None, extra_n=None):
        self.name = name
        self.foot_v = np.asarray(foot_v, dtype=np.float64)
        self.foot_bvh = SB.bvh_of(self.foot_v, foot_polys)
        self.foot_n = (np.asarray(foot_normals, dtype=np.float64)
                       if foot_normals is not None
                       else vertex_normals(self.foot_v, foot_polys))
        self.extra_v = (np.asarray(extra_v, dtype=np.float64)
                        if extra_v is not None and len(extra_v) else None)
        self.extra_n = (np.asarray(extra_n, dtype=np.float64)
                        if extra_n is not None and len(extra_n) else None)
        self.extra_tree = None
        if self.extra_v is not None:
            t = KDTree(len(self.extra_v))
            for i, p in enumerate(self.extra_v):
                t.insert(Vector(p), i)
            t.balance()
            self.extra_tree = t
        self.sole_z = float(self.foot_v[:, 2].min())
        self.seam = np.asarray(seam_pts, dtype=np.float64) if len(seam_pts) else None
        lo, hi = bbox(self.foot_v)
        self.lo, self.hi = lo, hi
        self.cx = 0.5 * (lo[0] + hi[0])
        self.cy = 0.5 * (lo[1] + hi[1])
        if self.seam is not None:
            self.seam_z = float(self.seam[:, 2].max())
            self.seam_min_z = float(self.seam[:, 2].min())
        else:
            self.seam_z = float(self.foot_v[:, 2].max())
            self.seam_min_z = self.seam_z


def foot_nearest(side, pts):
    out = []
    for p in pts:
        loc, nor, _idx, d = side.foot_bvh.find_nearest(Vector(p), 0.60)
        if loc is None:
            out.append((np.array(p), np.array([0.0, 0.0, 1.0]), 0.0))
            continue
        n = np.asarray(nor)
        s = float((np.asarray(p) - np.asarray(loc)).dot(n))
        out.append((np.asarray(loc), n, s))
    return out


def plan_normalise(v, side_mask, side, weight, margin, front=0.022, back=0.010):
    """Smooth x/y warp: the side's footprint -> foot footprint + margin, faded by `weight`.

    The toes are at -Y, so the front margin is larger than the heel margin: a shoe needs room in
    front of the toes, not behind the heel.
    """
    idx = np.where(side_mask)[0]
    lo, hi = bbox(v[idx])
    tx0, tx1 = side.lo[0] - margin, side.hi[0] + margin
    ty0, ty1 = side.lo[1] - front, side.hi[1] + back
    sx = (tx1 - tx0) / max(1e-6, hi[0] - lo[0])
    sy = (ty1 - ty0) / max(1e-6, hi[1] - lo[1])
    sx = max(0.62, min(1.20, sx))
    sy = max(0.62, min(1.20, sy))
    out = v.copy()
    for i in idx:
        w = weight[i]
        x = tx0 + (v[i, 0] - lo[0]) * sx
        y = ty0 + (v[i, 1] - lo[1]) * sy
        out[i, 0] = v[i, 0] * (1 - w) + x * w
        out[i, 1] = v[i, 1] * (1 - w) + y * w
    return out, {"sx": sx, "sy": sy}


def radial_conform(v, side_mask, side, weight, polys, passes=2, nslab=22, nang=28):
    """Shrink-wrap the shoe's cavity onto the foot in foot-local polar coordinates.

    At each station along the foot, the foot's cross-section is a polar profile r_f(θ) and the
    shoe's INNER wall is r_s(θ) (the minimum radius in that direction).  The field is
    Δ(θ, y) = r_f + clearance - r_s, smoothed over both angles and stations and applied radially
    to every shoe vertex, so the outer wall moves with the inner one and the shell keeps its
    thickness.  This is a volumetric radial field, not a per-vertex poke.
    """
    idx = np.where(side_mask)[0]
    fv = side.foot_v
    ylo, yhi = float(fv[:, 1].min()), float(fv[:, 1].max())
    dy = (yhi - ylo) / nslab
    ang = 2.0 * math.pi / nang
    prof = np.zeros((nslab, nang))
    cent = np.zeros((nslab, 2))
    have = np.zeros((nslab, nang), bool)
    for s in range(nslab):
        y0 = ylo + s * dy
        y1 = y0 + dy
        m = (fv[:, 1] >= y0) & (fv[:, 1] < y1 + (1e-9 if s == nslab - 1 else 0))
        if m.sum() < 4:
            m = np.abs(fv[:, 1] - 0.5 * (y0 + y1)) < 1.5 * dy
        pts = fv[m][:, [0, 2]]
        c = pts.mean(0)
        cent[s] = c
        rel = pts - c
        rr = np.linalg.norm(rel, axis=1)
        th = np.arctan2(rel[:, 1], rel[:, 0])
        kb = np.floor((th + math.pi) / ang).astype(int) % nang
        for k in range(nang):
            sel = kb == k
            if sel.any():
                prof[s, k] = float(rr[sel].max())
                have[s, k] = True
    # fill empty angle bins periodically
    for s in range(nslab):
        if not have[s].any():
            continue
        for k in range(nang):
            if have[s, k]:
                continue
            for d in range(1, nang):
                a, b = (k - d) % nang, (k + d) % nang
                if have[s, a] or have[s, b]:
                    prof[s, k] = 0.5 * ((prof[s, a] if have[s, a] else prof[s, b])
                                        + (prof[s, b] if have[s, b] else prof[s, a]))
                    break
    # shoe inner profile per station
    for it in range(passes):
        inner = np.full((nslab, nang), np.nan)
        pts = v[idx]
        st = np.clip(((pts[:, 1] - ylo) / dy).astype(int), 0, nslab - 1)
        rel = np.column_stack([pts[:, 0], pts[:, 2]]) - cent[st]
        rr = np.linalg.norm(rel, axis=1)
        th = np.arctan2(rel[:, 1], rel[:, 0])
        kb = np.floor((th + math.pi) / ang).astype(int) % nang
        for s in range(nslab):
            m = st == s
            for k in range(nang):
                sel = m & (kb == k)
                if sel.any():
                    inner[s, k] = float(rr[sel].min())
        delta = np.zeros((nslab, nang))
        for s in range(nslab):
            for k in range(nang):
                if not np.isnan(inner[s, k]):
                    delta[s, k] = prof[s, k] + CLEARANCE_M - inner[s, k]
        # periodic angular smoothing + station smoothing
        for _ in range(2):
            sm = delta.copy()
            for s in range(nslab):
                for k in range(nang):
                    vals = [delta[s, (k + d) % nang] for d in (-2, -1, 0, 1, 2)]
                    sm[s, k] = float(np.mean(vals))
            delta = sm
        sm = delta.copy()
        for s in range(nslab):
            lo, hi = max(0, s - 1), min(nslab, s + 2)
            sm[s] = delta[lo:hi].mean(0)
        delta = sm
        # apply bilinearly in (station, angle)
        out = v.copy()
        for i in idx:
            w = weight[i]
            if w <= 1e-4:
                continue
            s = min(nslab - 1, max(0, int((v[i, 1] - ylo) / dy)))
            rel = np.array([v[i, 0], v[i, 2]]) - cent[s]
            r = float(np.linalg.norm(rel))
            th = math.atan2(rel[1], rel[0])
            fk = (th + math.pi) / ang
            k0 = int(math.floor(fk)) % nang
            k1 = (k0 + 1) % nang
            t = fk - math.floor(fk)
            d = delta[s, k0] * (1 - t) + delta[s, k1] * t
            if r < 1e-9:
                continue
            ux, uz = rel[0] / r, rel[1] / r
            out[i, 0] += d * ux * w
            out[i, 2] += d * uz * w
        v = out
    # ---- residual gap pass: pull the nearest shoe surface onto any foot vertex still far from it
    remap = {int(g): j for j, g in enumerate(idx)}
    side_polys = [tuple(remap[int(i)] for i in p) for p in polys
                  if all(side_mask[int(i)] for i in p)]
    for it in range(2):
        local = v[idx]
        bvh = SB.bvh_of(local, side_polys)
        D = np.zeros_like(v)
        cnt = np.zeros(len(v))
        for fp in np.vstack([side.foot_v] + ([side.extra_v] if side.extra_v is not None else [])):
            loc, nor, fi, d = bvh.find_nearest(Vector(fp), 0.15)
            if loc is None or fi is None:
                continue
            s = float((Vector(fp) - Vector(loc)).dot(Vector(nor)))
            if -0.0005 < s < 0.006:
                continue
            move = np.asarray(nor) * max(-0.015, min(0.015, s - 0.0025))
            for vi in side_polys[fi]:
                D[idx[vi]] += move
                cnt[idx[vi]] += 1.0
        nz = cnt > 0
        D[nz] /= cnt[nz, None]
        if not nz.any():
            break
        D = smooth_displacement(v, D, 0.006, 0.020)
        for i in idx:
            v[i] += D[i] * weight[i]
    return v


def collar_lift(v, side_mask, side, polys, weight, foot_z):
    """Raise the shoe's top boundary loop to >= 5 mm above the nearest ankle-seam vertex."""
    idx = np.where(side_mask)[0]
    loops = boundary_loops(side_edges_of(polys), polys)
    if not loops:
        return v, None
    best = None
    for lp in loops:
        lp = [i for i in lp if side_mask[i]]
        if len(lp) < 6:
            continue
        z = float(np.mean([v[i, 2] for i in lp]))
        if best is None or z > best[0]:
            best = (z, lp)
    if best is None or side.seam is None:
        return v, None
    rim = best[1]
    tree = KDTree(len(side.seam))
    for i, p in enumerate(side.seam):
        tree.insert(Vector(p), i)
    tree.balance()
    dz = {}
    for i in rim:
        _co, j, _d = tree.find(Vector(v[i]))
        req = float(side.seam[j, 2]) + COLLAR_OVERLAP_M
        dz[i] = max(0.0, req - float(v[i, 2]))
    if not any(dz.values()):
        return v, {"rim_n": len(rim), "lift_max_mm": 0.0}
    # smooth the lift around the rim, then fade it down the shoe
    vals = np.zeros(len(v))
    for i in rim:
        vals[i] = dz[i]
    kd = KDTree(len(rim))
    for j, i in enumerate(rim):
        kd.insert(Vector(v[i]), j)
    kd.balance()
    sm = np.zeros(len(v))
    for i in rim:
        num = den = 0.0
        for _co, j, d in kd.find_range(Vector(v[i]), 0.045):
            w = math.exp(-(d * d) / (2 * 0.015 ** 2))
            num += w * dz[rim[j]]
            den += w
        sm[i] = num / den if den else dz[i]
    # fade into the upper over 32 mm below the rim
    rim_tree = KDTree(len(rim))
    for j, i in enumerate(rim):
        rim_tree.insert(Vector(v[i]), j)
    rim_tree.balance()
    out = v.copy()
    for i in idx:
        _co, j, d = rim_tree.find(Vector(v[i]))
        if d is None:
            continue
        f = 1.0 - smoothstep(d / 0.032)
        out[i, 2] += sm[rim[j]] * f
    return out, {"rim_n": len(rim), "lift_max_mm": 1000.0 * float(max(sm))}


_SIDE_EDGE_CACHE = {}


def side_edges_of(polys):
    key = id(polys)
    if key not in _SIDE_EDGE_CACHE:
        e = set()
        for p in polys:
            for k in range(len(p)):
                a, b = int(p[k]), int(p[(k + 1) % len(p)])
                e.add((a, b) if a < b else (b, a))
        _SIDE_EDGE_CACHE[key] = sorted(e)
    return _SIDE_EDGE_CACHE[key]


def sole_restore(v, side_mask, side, weight_sole, t_auth):
    idx = np.where(side_mask)[0]
    cur = float(v[idx, 2].min())
    target = side.sole_z - t_auth
    dz = target - cur
    out = v.copy()
    for i in idx:
        out[i, 2] += dz * weight_sole[i]
    return out, {"dz_mm": 1000.0 * dz, "target_bottom": target, "t_auth_mm": 1000.0 * t_auth}


def process_object(ob, tag, slot_frame, body_cx, is_open, body_v=None, body_n=None, gentle=False):
    me = ob.data
    mw = ob.matrix_world
    inv = mw.inverted()
    v = np.array([list(mw @ vv.co) for vv in me.vertices], dtype=np.float64)
    old_v = v.copy()
    polys = [tuple(int(i) for i in p.vertices) for p in me.polygons]
    edges = [tuple(int(i) for i in e.vertices) for e in me.edges]
    vn = vertex_normals(v, polys)
    left = v[:, 0] > body_cx
    sides = {}
    feet = slot_frame["Feet"]
    fv = np.asarray(feet["verts"])
    seam_ids = set(feet.get("seam_band") or [])
    for name, mask in (("left", left), ("right", ~left)):
        side_f = (fv[:, 0] > body_cx) == (name == "left")
        fsel = fv[side_f]
        remap = {int(g): j for j, g in enumerate(np.where(side_f)[0])}
        fp = []
        for p in feet["polys"]:
            if all(side_f[int(i)] for i in p):
                fp.append(tuple(remap[int(i)] for i in p))
        fn = feet["normals"][side_f]
        sp = [fv[i] for i in sorted(seam_ids) if side_f[i]]
        extra_v = extra_n = None
        if body_v is not None and not gentle:
            bsel = (body_v[:, 0] > body_cx) == (name == "left")
            # the body's foot only: below the ankle seam + 35 mm (the limb_coverage band)
            bsel &= body_v[:, 2] <= float(fsel[:, 2].max()) + 0.035
            if bsel.sum() > 20:
                extra_v = body_v[bsel]
                extra_n = body_n[bsel] if body_n is not None else None
        sides[name] = Side(name, fsel, fp, sp, fn, extra_v, extra_n)
    if is_open:
        # one plan warp for the pair, then conform everything, then a flat sole slab
        pass
    stats = {"object": ob.name, "tag": tag, "sides": {}}
    for name, side in sides.items():
        mask = left if name == "left" else ~left
        idx = np.where(mask)[0]
        if len(idx) < 30:
            continue
        zlo = float(v[idx, 2].min())
        zhi = float(v[idx, 2].max())
        t_auth = side.sole_z - zlo
        t_auth = max(0.006, min(0.020, t_auth))
        # vertical weights
        w_foot = np.ones(len(v))
        w_plan = np.ones(len(v))
        for i in idx:
            z = v[i, 2]
            if z > side.seam_min_z:
                w_foot[i] = 1.0 - smoothstep((z - side.seam_min_z) / 0.012)
                w_plan[i] = 1.0 - smoothstep((z - side.seam_min_z) / 0.020)
            # sole region: no inner-wall conform; the slab is handled separately
            if z < side.sole_z + 0.004:
                w_foot[i] *= 0.0
        if is_open:
            # straps may run high over the instep; keep the field on up to the instep top
            w_foot[idx] = 1.0
            w_plan[idx] = 1.0 - np.array([smoothstep((v[i, 2] - (side.sole_z + 0.060)) / 0.03)
                                          for i in idx])
        margin = THONG_PLAN_MARGIN if is_open else PLAN_MARGIN
        if gentle:
            plan = {"sx": 1.0, "sy": 1.0}
        else:
            v, plan = plan_normalise(v, mask, side, w_plan, margin,
                                     front=(0.016 if is_open else 0.022),
                                     back=(0.012 if is_open else 0.010))
        vn = vertex_normals(v, polys)
        if not is_open:
            v = radial_conform(v, mask, side, w_foot, polys, passes=2)
            v, collar = collar_lift(v, mask, side, polys, w_foot, side.sole_z)
        else:
            v = radial_conform(v, mask, side, w_foot, polys, passes=2)
            collar = {"rim_n": 0, "lift_max_mm": 0.0}
            # flat sole slab: map the sole's z range to [foot-t, foot-1mm] under the foot
            sole_idx = [i for i in idx if v[i, 2] < side.sole_z + 0.010]
            if sole_idx:
                zs = v[sole_idx, 2]
                lo, hi = float(zs.min()), float(zs.max())
                tgt_lo, tgt_hi = side.sole_z - t_auth, side.sole_z - 0.001
                if hi - lo > 1e-6:
                    for i in sole_idx:
                        u = (v[i, 2] - lo) / (hi - lo)
                        v[i, 2] = tgt_lo + u * (tgt_hi - tgt_lo)
                collar["sole_verts"] = len(sole_idx)
        w_sole = np.zeros(len(v))
        for i in idx:
            if v[i, 2] < side.sole_z + 0.012:
                w_sole[i] = 1.0 - smoothstep((v[i, 2] - (side.sole_z + 0.002)) / 0.010)
        v, sole = sole_restore(v, mask, side, w_sole, t_auth)
        # enclosure of the slot after the change
        info = foot_nearest(side, [v[i] for i in idx])
        s = np.array([x[2] for x in info])
        stats["sides"][name] = {
            "verts": int(len(idx)), "plan": plan, "collar": collar, "sole": sole,
            "foot_s_mm": {"min": 1000 * float(s.min()), "p5": 1000 * float(np.percentile(s, 5)),
                          "median": 1000 * float(np.median(s)),
                          "max": 1000 * float(s.max())},
            "penetrating_verts": int((s < -0.0005).sum()),
            "deepest_mm": 1000 * float(min(0.0, s.min())),
        }
    # commit
    for i, vv in enumerate(me.vertices):
        vv.co = inv @ Vector(v[i])
    me.update()
    # metrics
    disp = np.linalg.norm(v - old_v, axis=1)
    lo0, hi0 = bbox(old_v)
    lo1, hi1 = bbox(v)
    dim0 = (hi0 - lo0)
    dim1 = (hi1 - lo1)
    st = uv_stretch(me, old_v, v, polys)
    stats.update({
        "disp_mm": {"mean": 1000 * float(disp.mean()), "p95": 1000 * float(np.percentile(disp, 95)),
                    "max": 1000 * float(disp.max())},
        "dims_m": {"old": dim0.tolist(), "new": dim1.tolist(),
                   "pct": (100.0 * (dim1 - dim0) / np.maximum(dim0, 1e-9)).tolist()},
        "texel_stretch": st,
        "verts": len(v), "polys": len(polys),
    })
    return stats


# ------------------------------------------------------------------------------------------------
# main
# ------------------------------------------------------------------------------------------------
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--metrics", required=True)
    ap.add_argument("--items", default=",".join(ITEMS))
    ap.add_argument("--tags", default="MF")
    ap.add_argument("--only", default="")
    ap.add_argument("--keep-shipped", action="store_true")
    args = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])

    SB.rest_pose()
    SB.force_visible()
    bodies = {}
    body_normals = {}
    for t in "MF":
        bv, bp, _be = SB.evaluated_mesh(bpy.data.objects["UMA_Human_Male" if t == "M"
                                                         else "UMA_Human_Female"])
        bodies[t] = bv
        body_normals[t] = SB._vertex_normals(bv, bp)
    frames = SB.build_slot_frames(bodies)
    results = []
    items = [s for s in args.items.split(",") if s]
    for item in items:
        for tag in args.tags:
            name = "%s_%s" % (item, tag)
            if args.only and name != args.only:
                continue
            ob = bpy.data.objects.get(name)
            if ob is None:
                log("missing", name)
                continue
            body_cx = 0.5 * (bodies[tag][:, 0].min() + bodies[tag][:, 0].max())
            if args.keep_shipped:
                dup = ob.copy()
                dup.data = ob.data.copy()
                dup.name = "SHIP_" + ob.name
                dup.data.name = "SHIP_" + ob.data.name
                (ob.users_collection[0] if ob.users_collection
                 else bpy.context.scene.collection).objects.link(dup)
            st = process_object(ob, tag, frames[tag], body_cx, item in OPEN,
                                body_v=bodies[tag], body_n=body_normals[tag],
                                gentle=item in ("Camo_boots", "Swat Boots",
                                                "Brown_Cowboy_Boots"))
            st["item"] = item
            results.append(st)
            log("done %-24s disp mean %6.1f max %6.1f mm  dims %s  seam %s" % (
                name, st["disp_mm"]["mean"], st["disp_mm"]["max"],
                " ".join("%+.1f%%" % x for x in st["dims_m"]["pct"]),
                {k: v["foot_s_mm"]["p5"] for k, v in st["sides"].items()}))
    os.makedirs(os.path.dirname(os.path.abspath(args.metrics)), exist_ok=True)
    with open(args.metrics, "w", encoding="utf-8") as fh:
        json.dump({"results": results}, fh, indent=1)
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(args.out), check_existing=False)
    log("WROTE", args.out, "metrics", args.metrics, "cells", len(results))


main()




