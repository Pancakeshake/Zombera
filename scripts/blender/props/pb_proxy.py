"""Geometry-driven proxy low-poly build for prop_bake --strategy proxy.

No object names, material indices or hand-placed shapes: every decision comes from
the source geometry (loose parts -> clusters -> measured shape fit -> proxy primitive).
The module is imported by prop_bake.py inside Blender.
"""
import math
import os
import time

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

from pb_common import log, tri_count

ITEM_FRAC = 0.03          # parts smaller than this * prop diagonal are "items"
CLUTTER_FRAC = 0.02       # items within this * diagonal of each other cluster
MICRO_FRAC = 0.0025       # same rule as the existing pipeline
OVERLAP_FRAC = 0.5        # large-large merge only when they deeply interpenetrate
PANEL_FRAC = 0.12         # smallest extent / largest extent for a flat panel
TUBE_FRAC = 0.14          # two small extents / largest for a tube
ROUND_MIN = 0.78          # 2D hull area / enclosing circle area for a cylinder
FILL_MIN = 0.25           # source area / OBB area for a box
CLUTTER_MIN_PARTS = 8
CLUTTER_FLAT = 0.40

EPS = 1e-6
KIND_IDS = {"box": 1, "panel": 2, "tube": 3, "cylinder": 4,
            "surface_clutter": 5, "complex": 6}
KIND_NAMES = {v: k for k, v in KIND_IDS.items()}


# --------------------------------------------------------------------------- geometry


def _hull_area(points):
    """Monotone-chain convex hull area for a small 2D point sample."""
    pts = sorted({(round(float(x), 6), round(float(y), 6)) for x, y in points})
    if len(pts) < 3:
        return 0.0

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lower = []
    for p in pts:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0:
            lower.pop()
        lower.append(p)
    upper = []
    for p in reversed(pts):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0:
            upper.pop()
        upper.append(p)
    hull = lower[:-1] + upper[:-1]
    area = 0.0
    for i in range(len(hull)):
        x0, y0 = hull[i]
        x1, y1 = hull[(i + 1) % len(hull)]
        area += x0 * y1 - x1 * y0
    return abs(area) * 0.5


def _pca(pts):
    c = pts.mean(axis=0)
    q = pts - c
    cov = q.T @ q / max(1, len(q))
    _w, v = np.linalg.eigh(cov)
    axes = v[:, np.argsort(-_w)]
    if np.linalg.det(axes) < 0.0:
        axes[:, 2] *= -1.0
    proj = q @ axes
    mn, mx = proj.min(axis=0), proj.max(axis=0)
    ext = mx - mn
    order = np.argsort(-ext)
    axes = axes[:, order]
    proj = q @ axes
    mn, mx = proj.min(axis=0), proj.max(axis=0)
    ext = mx - mn
    center = c + axes @ ((mn + mx) * 0.5)
    return center, axes, mn, mx, ext


def _surface_fill(verts, tris, ext):
    a = verts[tris[:, 0]]
    b = verts[tris[:, 1]]
    c = verts[tris[:, 2]]
    area = 0.5 * float(np.linalg.norm(np.cross(b - a, c - a), axis=1).sum())
    obb = 2.0 * (ext[0] * ext[1] + ext[1] * ext[2] + ext[0] * ext[2])
    return area / max(obb, EPS)


def _round_score(pts, axes, sample=2000):
    """Best (axis index, compactness, radius) for a prism axis."""
    if len(pts) > sample:
        idx = np.linspace(0, len(pts) - 1, sample).astype(np.int64)
        sub = pts[idx]
    else:
        sub = pts
    best = (2, 0.0, 0.0)
    for axis in range(3):
        others = [i for i in range(3) if i != axis]
        uv = sub @ axes[:, others]
        uv = uv - uv.mean(axis=0)
        r = np.linalg.norm(uv, axis=1)
        rmax = float(r.max()) if len(r) else 0.0
        if rmax <= EPS:
            continue
        area = _hull_area(uv)
        score = area / (math.pi * rmax * rmax)
        if score > best[1]:
            best = (axis, score, rmax)
    return best


def _clean_arrays(verts, faces):
    verts = np.asarray(verts, dtype=np.float64)
    faces = [tuple(int(i) for i in f) for f in faces if len(f) >= 3]
    return verts, faces


def _bm_arrays(bm, triangulate=True):
    if triangulate:
        bmesh.ops.triangulate(bm, faces=list(bm.faces))
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    verts = np.array([tuple(v.co) for v in bm.verts], dtype=np.float64)
    faces = [tuple(v.index for v in f.verts) for f in bm.faces]
    return _clean_arrays(verts, faces)


def _basis(axis):
    axis = np.asarray(axis, dtype=np.float64)
    axis = axis / max(np.linalg.norm(axis), EPS)
    helper = np.array([0.0, 0.0, 1.0])
    if abs(float(np.dot(axis, helper))) > 0.95:
        helper = np.array([0.0, 1.0, 0.0])
    u = np.cross(axis, helper)
    u /= max(np.linalg.norm(u), EPS)
    v = np.cross(axis, u)
    return u, v


# --------------------------------------------------------------------------- proxy meshes


def _box_proxy(center, axes, ext, bevel=0):
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for vert in bm.verts:
        local = np.array(tuple(vert.co), dtype=np.float64) * np.asarray(ext, dtype=np.float64)
        vert.co = Vector(tuple(center + axes @ local))
    if bevel > 0:
        bmesh.ops.bevel(bm, geom=list(bm.edges), offset=float(bevel),
                        segments=1, affect='EDGES', clamp_overlap=True)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    out = _bm_arrays(bm)
    bm.free()
    return out


def _prism_proxy(center, axis, radius, hmin, hmax, sides):
    axis = np.asarray(axis, dtype=np.float64)
    axis = axis / max(np.linalg.norm(axis), EPS)
    u, v = _basis(axis)
    mid = (hmin + hmax) * 0.5
    bm = bmesh.new()
    rings = []
    for h in (hmin, hmax):
        ring = []
        for k in range(sides):
            a = 2.0 * math.pi * k / sides
            p = center + axis * (h - mid) + (u * math.cos(a) + v * math.sin(a)) * radius
            ring.append(bm.verts.new(Vector(tuple(p))))
        rings.append(ring)
    for k in range(sides):
        k2 = (k + 1) % sides
        bm.faces.new((rings[0][k], rings[0][k2], rings[1][k2], rings[1][k]))
    bm.faces.new(tuple(reversed(rings[0])))
    bm.faces.new(tuple(rings[1]))
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    out = _bm_arrays(bm)
    bm.free()
    return out


def _plane_proxy(center, axes, ext):
    u = axes[:, 0] * (float(ext[0]) * 0.5)
    v = axes[:, 1] * (float(ext[1]) * 0.5)
    corners = [center - u - v, center + u - v, center + u + v, center - u + v]
    verts = np.array([tuple(c) for c in corners], dtype=np.float64)
    return verts, [(0, 1, 2), (0, 2, 3)]


def _curve_amplitude(pts, center, axes, stations=6):
    local = (pts - center) @ axes
    u, w = local[:, 0], local[:, 2]
    if len(u) < 4 or float(u.max() - u.min()) <= EPS:
        return 0.0
    edges = np.linspace(float(u.min()), float(u.max()), stations + 1)
    means = []
    for s in range(stations):
        mask = (u >= edges[s]) & (u <= edges[s + 1])
        if mask.any():
            means.append(float(w[mask].mean()))
    return (max(means) - min(means)) if len(means) > 1 else 0.0


def _panel_grid_proxy(pts, center, axes, ext, grid):
    """A glazed panel as a grid whose nodes follow the measured surface."""
    e0, e1, e2 = float(ext[0]), float(ext[1]), float(ext[2])
    local = (pts - center) @ axes
    if grid <= 1:
        w = float(local[:, 2].mean())
        corners = [center - axes[:, 0] * e0 / 2 - axes[:, 1] * e1 / 2 + axes[:, 2] * w,
                   center + axes[:, 0] * e0 / 2 - axes[:, 1] * e1 / 2 + axes[:, 2] * w,
                   center + axes[:, 0] * e0 / 2 + axes[:, 1] * e1 / 2 + axes[:, 2] * w,
                   center - axes[:, 0] * e0 / 2 + axes[:, 1] * e1 / 2 + axes[:, 2] * w]
        verts = np.array([tuple(c) for c in corners], dtype=np.float64)
        return verts, [(0, 1, 2), (0, 2, 3)]
    su = e0 / (grid - 1)
    sv = e1 / (grid - 1)
    iu = np.clip(np.round((local[:, 0] + e0 / 2) / max(su, EPS)).astype(np.int64), 0, grid - 1)
    iv = np.clip(np.round((local[:, 1] + e1 / 2) / max(sv, EPS)).astype(np.int64), 0, grid - 1)
    sums = np.zeros((grid, grid))
    counts = np.zeros((grid, grid))
    np.add.at(sums, (iu, iv), local[:, 2])
    np.add.at(counts, (iu, iv), 1.0)
    w = np.where(counts > 0, sums / np.maximum(counts, 1.0), np.nan)
    mean = float(local[:, 2].mean())
    for _ in range(grid * 2):
        if not np.isnan(w).any():
            break
        p = np.pad(w, 1, mode='edge')
        neigh = np.nanmean(np.stack([p[0:-2, 1:-1], p[2:, 1:-1],
                                     p[1:-1, 0:-2], p[1:-1, 2:]], axis=0), axis=0)
        w = np.where(np.isnan(w), np.where(np.isnan(neigh), mean, neigh), w)
    w = np.where(np.isnan(w), mean, w)
    verts = []
    for j in range(grid):
        for i in range(grid):
            verts.append(tuple(center + axes @ np.array(
                [-e0 / 2 + i * su, -e1 / 2 + j * sv, w[j, i]])))
    faces = []
    for j in range(grid - 1):
        for i in range(grid - 1):
            a = j * grid + i
            faces.append((a, a + 1, a + grid + 1))
            faces.append((a, a + grid + 1, a + grid))
    return _clean_arrays(verts, faces)


def _ribbon_proxy(pts, axes, stations):
    """Segmented mid-surface strip for a curved panel."""
    local = (pts - pts.mean(axis=0)) @ axes
    u, v, w = local[:, 0], local[:, 1], local[:, 2]
    umin, umax = float(u.min()), float(u.max())
    if umax - umin <= EPS:
        return None
    edges = np.linspace(umin, umax, stations + 1)
    rails = []
    for s in range(stations + 1):
        lo = edges[s] - (edges[1] - edges[0]) * 0.5 if s < len(edges) else edges[s]
        hi = edges[s] + (edges[1] - edges[0]) * 0.5
        mask = (u >= lo) & (u <= hi)
        if not mask.any():
            continue
        vv, ww = v[mask], w[mask]
        rails.append((float(u[mask].mean()), float(vv.min()), float(vv.max()),
                      float(ww.mean())))
    if len(rails) < 2:
        return None
    bm = bmesh.new()
    base = pts.mean(axis=0)
    rows = []
    for (uc, v0, v1, wc) in rails:
        rows.append((bm.verts.new(Vector(tuple(base + axes @ np.array([uc, v0, wc])))),
                     bm.verts.new(Vector(tuple(base + axes @ np.array([uc, v1, wc]))))))
    for s in range(len(rows) - 1):
        a, b = rows[s]
        c, d = rows[s + 1]
        bm.faces.new((a, c, d, b))
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    out = _bm_arrays(bm)
    bm.free()
    return out


def _heightfield_proxy(pts, center, axes, mn, mx, grid):
    local = (pts - center) @ axes
    ext = mx - mn
    eps = max(1e-4, 0.0005 * float(np.linalg.norm(ext)))
    du = ext[0] / grid
    dv = ext[1] / grid
    gi = np.clip(((local[:, 0] - mn[0]) / max(du, EPS)).astype(np.int64), 0, grid - 1)
    gj = np.clip(((local[:, 1] - mn[1]) / max(dv, EPS)).astype(np.int64), 0, grid - 1)
    top = np.full((grid, grid), -1e9)
    bot = np.full((grid, grid), 1e9)
    np.maximum.at(top, (gi, gj), local[:, 2])
    np.minimum.at(bot, (gi, gj), local[:, 2])
    wmin, wmax = float(local[:, 2].min()), float(local[:, 2].max())
    top[top < -1e8] = wmin
    bot[bot > 1e8] = wmin

    def fill(a, fn, empty):
        for _ in range(grid):
            p = np.pad(a, 1, mode='edge')
            neigh = np.stack([p[0:-2, 1:-1], p[2:, 1:-1], p[1:-1, 0:-2],
                              p[1:-1, 2:]], axis=0)
            cand = fn(neigh, axis=0)
            a = np.where(a == empty, cand, a)
        return a

    top = fill(top, np.max, -1e9)
    bot = fill(bot, np.min, 1e9)
    # 3x3 max expands the envelope; the grid top then follows the item tops.
    for _ in range(1):
        p = np.pad(top, 1, mode='edge')
        top = np.maximum.reduce([p[0:-2, 0:-2], p[0:-2, 1:-1], p[0:-2, 2:],
                                 p[1:-1, 0:-2], p[1:-1, 1:-1], p[1:-1, 2:],
                                 p[2:, 0:-2], p[2:, 1:-1], p[2:, 2:]])
    top = top + eps
    bot = bot - eps

    us = mn[0] + np.arange(grid) * du
    vs = mn[1] + np.arange(grid) * dv
    bm = bmesh.new()
    tv = [[None] * grid for _ in range(grid)]
    bv = [[None] * grid for _ in range(grid)]
    for j in range(grid):
        for i in range(grid):
            tv[j][i] = bm.verts.new(Vector(tuple(center + axes @ np.array(
                [us[i], vs[j], top[j, i]]))))
            bv[j][i] = bm.verts.new(Vector(tuple(center + axes @ np.array(
                [us[i], vs[j], bot[j, i]]))))
    for j in range(grid - 1):
        for i in range(grid - 1):
            bm.faces.new((tv[j][i], tv[j][i + 1], tv[j + 1][i + 1], tv[j + 1][i]))
            bm.faces.new((bv[j][i], bv[j + 1][i], bv[j + 1][i + 1], bv[j][i + 1]))
    for j in range(grid - 1):
        bm.faces.new((tv[j][0], bv[j][0], bv[j + 1][0], tv[j + 1][0]))
        bm.faces.new((tv[j][-1], tv[j + 1][-1], bv[j + 1][-1], bv[j][-1]))
    for i in range(grid - 1):
        bm.faces.new((tv[0][i], tv[0][i + 1], bv[0][i + 1], bv[0][i]))
        bm.faces.new((tv[-1][i], bv[-1][i], bv[-1][i + 1], tv[-1][i + 1]))
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    out = _bm_arrays(bm)
    bm.free()
    return out, float(wmax - wmin)


# --------------------------------------------------------------------------- segmentation


def _components(me):
    n = len(me.vertices)
    parent = np.arange(n, dtype=np.int32)

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    ev = np.empty(len(me.edges) * 2, dtype=np.int32)
    me.edges.foreach_get("vertices", ev)
    for k in range(0, len(ev), 2):
        a = find(int(ev[k]))
        b = find(int(ev[k + 1]))
        if a != b:
            parent[b] = a
    roots = np.array([find(i) for i in range(n)], dtype=np.int32)
    _uniq, inv = np.unique(roots, return_inverse=True)
    return inv.astype(np.int32)


def _object_parts(ob, micro):
    me = ob.data
    t0 = time.time()
    inv = _components(me)
    ncomp = int(inv.max()) + 1 if len(inv) else 0
    co = np.empty(len(me.vertices) * 3, dtype=np.float64)
    me.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    mw = np.array(ob.matrix_world, dtype=np.float64)
    co = co @ mw[:3, :3].T + mw[:3, 3]
    me.calc_loop_triangles()
    tri = np.empty(len(me.loop_triangles) * 3, dtype=np.int32)
    me.loop_triangles.foreach_get("vertices", tri)
    tri = tri.reshape(-1, 3)

    lo = np.full((ncomp, 3), np.inf)
    hi = np.full((ncomp, 3), -np.inf)
    np.minimum.at(lo, inv, co)
    np.maximum.at(hi, inv, co)
    span = np.linalg.norm(np.where(np.isfinite(lo), hi - lo, 0.0), axis=1)
    tri_of_vert = inv[tri[:, 0]]
    tri_count_c = np.bincount(tri_of_vert, minlength=ncomp)
    major = np.nonzero((span >= micro) & (tri_count_c > 0))[0]

    vorder = np.argsort(inv, kind='stable')
    vcount = np.bincount(inv, minlength=ncomp)
    vstart = np.concatenate([[0], np.cumsum(vcount)])
    torder = np.argsort(tri_of_vert, kind='stable')
    tcount = np.bincount(tri_of_vert, minlength=ncomp)
    tstart = np.concatenate([[0], np.cumsum(tcount)])

    parts = []
    for c in major:
        vids = vorder[vstart[c]:vstart[c + 1]]
        tids = torder[tstart[c]:tstart[c + 1]]
        parts.append({
            "vids": vids, "tids": tids, "lo": lo[c], "hi": hi[c],
            "span": float(span[c]), "tris": int(tri_count_c[c]),
        })
    log("PROXY PARTS object=%s verts=%d tris=%d comps=%d major=%d micro=%d %.1fs" % (
        ob.name, len(me.vertices), len(tri), ncomp, len(major), ncomp - len(major),
        time.time() - t0))
    return co, tri, parts


def _gap(lo_i, hi_i, lo_j, hi_j):
    return max(0.0, float(np.maximum(lo_i - hi_j, lo_j - hi_i).max()))


def _overlap_ratio(i, j, lo, hi):
    ov = np.minimum(hi[i], hi[j]) - np.maximum(lo[i], lo[j])
    if np.any(ov <= 0.0):
        return 0.0
    viol = float(np.prod(ov))
    vol_i = float(np.prod(hi[i] - lo[i]))
    vol_j = float(np.prod(hi[j] - lo[j]))
    return viol / max(min(vol_i, vol_j), EPS)


def _cluster_parts(parts, item_frac, clutter_tol, D):
    n = len(parts)
    parent = np.arange(n)
    item = np.array([p["span"] < item_frac * D for p in parts], dtype=bool)
    lo = np.array([p["lo"] for p in parts])
    hi = np.array([p["hi"] for p in parts])

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(i, j):
        a, b = find(i), find(j)
        if a != b:
            parent[b] = a
            return 1
        return 0

    merged = 0
    items = np.nonzero(item)[0]
    for a in range(len(items)):
        i = int(items[a])
        rest = items[a + 1:]
        if not len(rest):
            continue
        gap = np.maximum(lo[i] - hi[rest], lo[rest] - hi[i]).max(axis=1)
        for j in rest[gap <= clutter_tol]:
            merged += union(i, int(j))
    large = np.nonzero(~item)[0]
    for a in range(len(large)):
        i = int(large[a])
        rest = large[a + 1:]
        if not len(rest):
            continue
        mask = (np.all(lo[i] <= hi[rest], axis=1)
                & np.all(lo[rest] <= hi[i], axis=1))
        for j in rest[mask]:
            if _overlap_ratio(i, int(j), lo, hi) >= OVERLAP_FRAC:
                merged += union(i, int(j))
    groups = {}
    for i in range(n):
        groups.setdefault(find(i), []).append(i)
    out = list(groups.values())
    log("PROXY CLUSTER parts=%d items=%d groups=%d merged=%d" % (
        n, int(item.sum()), len(out), merged))
    return out


# --------------------------------------------------------------------------- fitting


def _cluster_inputs(parts, ids, verts, tris):
    vids = np.unique(np.concatenate([parts[k]["vids"] for k in ids]))
    tids = np.concatenate([parts[k]["tids"] for k in ids])
    remap = np.full(len(verts), -1, dtype=np.int64)
    remap[vids] = np.arange(len(vids))
    local_tris = remap[tris[tids]]
    return verts[vids], local_tris, vids, tids


def _sample_pts(pts, limit=2000):
    if len(pts) <= limit:
        return pts
    idx = np.linspace(0, len(pts) - 1, limit).astype(np.int64)
    return pts[idx]


def _fit_points(proxy_verts, proxy_faces, pts):
    if not proxy_faces:
        return 999.0, 999.0
    tree = BVHTree.FromPolygons(
        [Vector(tuple(p)) for p in proxy_verts],
        [tuple(f) for f in proxy_faces], all_triangles=True)
    dists = []
    for p in _sample_pts(pts):
        hit = tree.find_nearest(Vector(tuple(p)))
        dists.append(hit[3] if hit[0] is not None else 999.0)
    if not dists:
        return 999.0, 999.0
    return max(dists), float(sum(dists) / len(dists))


def _new_object(name, verts, faces, mat=None):
    me = bpy.data.meshes.new(name)
    me.from_pydata([tuple(float(x) for x in p) for p in verts], [],
                   [tuple(int(i) for i in f) for f in faces])
    me.validate()
    me.update()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    if mat is not None:
        me.materials.append(mat)
        for p in me.polygons:
            p.material_index = 0
    return ob


def _decimate_proxy(pts, tris_local, verts, target):
    """Small collapse decimation with its own budget, for `complex` clusters."""
    try:
        ob = _new_object("pb_complex_tmp", verts, [tuple(t) for t in tris_local])
        bpy.ops.object.select_all(action='DESELECT')
        ob.select_set(True)
        bpy.context.view_layer.objects.active = ob
        ratio = min(1.0, float(target) / max(1, len(tris_local)))
        m = ob.modifiers.new("dec", 'DECIMATE')
        m.decimate_type = 'COLLAPSE'
        m.ratio = ratio
        m.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=m.name)
        me = ob.data
        out_v = np.array([tuple(v.co) for v in me.vertices], dtype=np.float64)
        me.calc_loop_triangles()
        out_t = np.empty(len(me.loop_triangles) * 3, dtype=np.int64)
        me.loop_triangles.foreach_get("vertices", out_t)
        out_t = out_t.reshape(-1, 3)
        data = ob.data
        bpy.data.objects.remove(ob, do_unlink=True)
        bpy.data.meshes.remove(data)
        return out_v, [tuple(int(i) for i in t) for t in out_t]
    except Exception as exc:  # noqa: BLE001 - fall back to an OBB
        log("PROXY complex fallback %s" % exc)
        center, axes, _mn, _mx, ext = _pca(pts)
        return _box_proxy(center, axes, ext)


# --------------------------------------------------------------------------- classification


def _classify(pts, tris_local, ext, D):
    e = np.sort(ext)[::-1]
    e0 = max(float(e[0]), EPS)
    e1 = float(e[1])
    e2 = float(e[2])
    center, axes, mn, mx, _ext = _pca(pts)
    fill = _surface_fill(pts, tris_local, ext)
    axis, round_score, radius = _round_score(pts, axes)
    info = {"dims": [float(v) for v in ext], "fill": fill,
            "round": float(round_score), "round_axis": int(axis),
            "radius": float(radius)}
    if e2 <= max(0.003 * D, PANEL_FRAC * e0) and e1 >= 0.30 * e0:
        kind = "panel"
    elif e1 <= TUBE_FRAC * e0 and e2 <= TUBE_FRAC * e0 and e0 >= 0.04 * D:
        kind = "tube"
    elif round_score >= ROUND_MIN and e0 <= 1.55 * max(e1, EPS):
        kind = "cylinder"
    elif fill >= FILL_MIN:
        kind = "box"
    else:
        kind = "complex"
    return kind, info, center, axes, mn, mx


def _levels(kind, info, rank):
    if kind == "box":
        return [12, 24, 48]
    if kind == "panel":
        return [2, 12, 24]
    if kind == "tube":
        return [20, 28, 36]
    if kind == "cylinder":
        base = 8 if rank < 0.5 else (12 if rank < 0.85 else 16)
        return [4 * n - 4 for n in (base, max(base, 10), max(base, 12), 16)]
    if kind == "surface_clutter":
        return [4 * (g - 1) ** 2 + 8 * (g - 1) for g in (4, 5, 6, 7, 8)]
    return [32, 64, 128, 256]


def _proxy_for(kind, level, center, axes, mn, mx, ext, info, pts, verts, tris_local, D):
    e = ext
    # Pull closed primitives a hair inside the source.  A proxy that sticks out
    # widens the silhouette; an inset surface also gives the bake ray a clean
    # crossing instead of a coplanar one.
    pad = -max(0.004, 0.0008 * D)
    if kind == "box":
        # Closed boxes must sit OUTSIDE the shell: an inset face's outward bake
        # ray hits the inside of the wall (measured 0.3-24 mm, mean 3.5 mm) and
        # samples the liner/inside UV, which is how the donut boxes went white.
        pad = abs(pad) + 0.001
        bevel = 0.0 if level == 0 else min(e) * (0.04 if level == 1 else 0.09)
        return _box_proxy(center, axes, [float(v) + 2.0 * pad for v in e], bevel)
    if kind == "panel":
        # A flat panel is a thin box; a curved one is a segmented strip.
        if level >= 1 and len(pts) > 16:
            stations = (3, 4, 6, 8)[min(level, 3)]
            curve = _curve_amplitude(pts, center, axes, stations + 2)
            if curve > 0.02 * e[0]:
                ribbon = _ribbon_proxy(pts, axes, stations)
                if ribbon is not None:
                    return ribbon
        thickness = max(float(e[2]) + 2.0 * pad, 0.002)
        return _box_proxy(center, axes, [float(e[0]) + 2.0 * pad,
                                         float(e[1]) + 2.0 * pad, thickness])
    if kind == "tube":
        sides = 6 if level == 0 else (8 if level == 1 else 10)
        axis = int(np.argmax(e))
        hmin, hmax = mn[axis] - pad, mx[axis] + pad
        radius = max(float(e[(axis + 1) % 3]), float(e[(axis + 2) % 3])) * 0.5 + pad
        return _prism_proxy(center, axes[:, axis], radius, hmin, hmax, sides)
    if kind == "cylinder":
        sides = (8, 10, 12, 16)[min(level, 3)]
        axis = int(info["round_axis"])
        hmin, hmax = mn[axis] - pad, mx[axis] + pad
        radius = float(info["radius"]) + pad + 0.0005
        return _prism_proxy(center, axes[:, axis], radius, hmin, hmax, sides)
    if kind == "surface_clutter":
        grid = (4, 5, 6, 7, 8)[min(level, 4)]
        return _heightfield_proxy(pts, center, axes, mn, mx, grid)[0]
    lvl = (32, 64, 128, 256)[min(level, 3)]
    v, f = _decimate_proxy(pts, tris_local, verts, lvl)
    if len(v):
        v = center + (v - center) * 0.995
    return v, f


# --------------------------------------------------------------------------- public build


def _dummy_materials(n):
    mats = []
    for i in range(n):
        mat = bpy.data.materials.new("pb_group_%03d" % i)
        mat.use_nodes = False
        mats.append(mat)
    return mats


def _add_proxy(proxy_objs, verts, faces, name, mat, kind):
    if not faces:
        return None
    ob = _new_object(name, verts, faces, mat)
    attr = ob.data.attributes.new("pb_kind", 'INT', 'FACE')
    attr.data.foreach_set("value", [KIND_IDS.get(kind, 0)] * len(ob.data.polygons))
    proxy_objs.append(ob)
    return ob


def build(sources, glass_sources, box, micro, bvh, min_tris, max_tris, out_dir):
    """Build proxy objects for every opaque source and the glass panels.

    Returns dict with `proxies` (objects), `glass` (object), `clusters`, `groups`,
    `predicted_total`, `glass_tris`, `kind_counts`, `kind_tris`.
    """
    t0 = time.time()
    D = float(box["diagonal_m"])
    item_frac = ITEM_FRAC
    clutter_tol = CLUTTER_FRAC * D
    target = int(round(0.5 * (min_tris + max_tris)))
    mats = _dummy_materials(len(sources))
    proxy_objs = []
    clusters = []
    group_clusters = [[] for _ in sources]
    cid = 0
    for oi, ob in enumerate(sources):
        verts, tris, parts = _object_parts(ob, micro)
        if not parts:
            log("PROXY SKIP object=%s no major parts" % ob.name)
            continue
        part_groups = _cluster_parts(parts, item_frac, clutter_tol, D)
        chosen = []
        for ids in part_groups:
            pts_all, tris_local, _vids, _tids = _cluster_inputs(parts, ids, verts, tris)
            if len(ids) < 2:
                chosen.append((ids, pts_all, tris_local))
                continue
            center, axes, mn, mx, ext = _pca(pts_all)
            e = np.sort(ext)[::-1]
            flat = float(e[2]) <= CLUTTER_FLAT * max(float(e[0]), EPS)
            if len(ids) >= CLUTTER_MIN_PARTS and flat:
                chosen.append((ids, pts_all, tris_local))
            else:
                for k in ids:
                    p2, t2, _v2, _t2 = _cluster_inputs(parts, [k], verts, tris)
                    chosen.append(([k], p2, t2))
        for ids, pts, tl in chosen:
            center, axes, mn, mx, ext = _pca(pts)
            kind, info, center, axes, mn, mx = _classify(pts, tl, ext, D)
            e = np.sort(ext)[::-1]
            if (len(ids) >= CLUTTER_MIN_PARTS
                    and float(e[2]) <= CLUTTER_FLAT * max(float(e[0]), EPS)):
                kind = "surface_clutter"
            src_tris = int(sum(parts[k]["tris"] for k in ids))
            imp = (0.6 * float(np.prod(e[:2])) + 0.3 * e[0] * e[2]
                   + 0.1 * e[1] * e[2])
            clusters.append({
                "id": cid, "object": ob.name, "group": oi, "kind": kind,
                "parts": len(ids), "source_tris": src_tris,
                "dims_mm": [round(float(v) * 1000.0, 2) for v in ext],
                "fill": round(info["fill"], 4), "round": round(info["round"], 4),
                "importance": float(imp), "_pts": pts, "_tris": tl, "_ext": ext,
                "_center": center, "_axes": axes, "_mn": mn, "_mx": mx,
                "_info": info, "level": 0, "levels": None, "rank": 0.0,
            })
            group_clusters[oi].append(cid)
            cid += 1
    if not clusters:
        raise RuntimeError("proxy build found no clusters")

    # A pile of small items that lives entirely inside another cluster's proxy
    # (crumbs on a cake, sprinkles on a bun) must not get its own slab: that slab
    # would overlap the host and bake over it.  Bake the items into the host
    # group instead; the host's top then carries them as texture/normal.
    deferred_sources = {}
    deferred = set()
    for c in clusters:
        if c["kind"] != "surface_clutter":
            continue
        pts = c["_pts"]
        for o in clusters:
            if o is c or o["group"] == c["group"] or o["kind"] == "surface_clutter":
                continue
            local = (pts - o["_center"]) @ o["_axes"]
            inside = np.all(np.abs(local) <= o["_ext"] * 0.5 + 0.001, axis=1)
            if float(inside.mean()) >= 0.5:
                deferred.add(c["id"])
                deferred_sources.setdefault(o["group"], set()).add(c["group"])
                log("PROXY DEFER clutter id=%d group=%s -> host group=%s (%.0f%% inside)" % (
                    c["id"], c["object"], o["object"], 100.0 * float(inside.mean())))
                break
    if deferred:
        clusters = [c for c in clusters if c["id"] not in deferred]
        for g in group_clusters:
            g[:] = [i for i in g if i not in deferred]

    imps = np.array([c["importance"] for c in clusters])
    order = np.argsort(imps)
    ranks = np.empty(len(clusters))
    ranks[order] = np.arange(len(clusters)) / max(1, len(clusters) - 1)
    for c, r in zip(clusters, ranks):
        c["rank"] = float(r)
        c["levels"] = _levels(c["kind"], c["_info"], float(r))
        v0, f0 = _proxy_for(
            c["kind"], 0, c["_center"], c["_axes"], c["_mn"], c["_mx"],
            c["_ext"], c["_info"], c["_pts"], c["_pts"], c["_tris"], D)
        c["geoms"] = [(v0, f0)]
        c["tris_list"] = [len(f0)]
        if (c["kind"] in ("box", "panel", "cylinder", "tube")
                and c["source_tris"] >= 50
                and max(c["_ext"]) >= 0.01 * D):
            fmax0, _ = _fit_points(v0, f0, c["_pts"])
            if fmax0 > 0.18 * max(c["_ext"]):
                cv, cf = _decimate_proxy(c["_pts"], c["_tris"], c["_pts"], 32)
                cmax, _ = _fit_points(cv, cf, c["_pts"])
                if cmax < fmax0 * 0.85:
                    log("PROXY RECLASS id=%d kind=%s->complex fit_mm=%.2f->%.2f" % (
                        c["id"], c["kind"], fmax0 * 1000.0, cmax * 1000.0))
                    c["kind"] = "complex"
                    c["levels"] = [32, 64, 128, 256]
                    c["geoms"] = [(cv, cf)]
                    c["tris_list"] = [len(cf)]
        for lvl in range(1, len(c["levels"])):
            verts, faces = _proxy_for(
                c["kind"], lvl, c["_center"], c["_axes"], c["_mn"], c["_mx"],
                c["_ext"], c["_info"], c["_pts"], c["_pts"], c["_tris"], D)
            c["geoms"].append((verts, faces))
            c["tris_list"].append(len(faces))

    # ---- allocate the opaque budget by projected area
    base = sum(c["tris_list"][0] for c in clusters)
    glass_verts, glass_faces, glass_records = _build_glass(glass_sources, D)
    glass_tris = len(glass_faces)
    total = base
    budget_target = target
    log("PROXY BUDGET base=%d glass=%d target=%d band=[%d,%d]" % (
        base, glass_tris, budget_target, min_tris, max_tris))
    if total + glass_tris > max_tris:
        drop = []
        for c in sorted(clusters, key=lambda x: (x["importance"], x["source_tris"])):
            if total + glass_tris <= max_tris:
                break
            drop.append(c["id"])
            total -= c["tris_list"][0]
        if drop:
            log("PROXY BUDGET drop clusters=%d" % len(drop))
            dropped = set(drop)
            clusters = [c for c in clusters if c["id"] not in dropped]
            for g in group_clusters:
                g[:] = [i for i in g if i not in dropped]
    for _round in range(500):
        if total + glass_tris >= budget_target:
            break
        progressed = False
        for c in sorted(clusters, key=lambda x: -x["importance"]):
            nxt = c["level"] + 1
            if nxt >= len(c["tris_list"]):
                continue
            delta = c["tris_list"][nxt] - c["tris_list"][c["level"]]
            if delta <= 0:
                c["level"] = nxt
                continue
            if total + glass_tris + delta > max_tris:
                continue
            c["level"] = nxt
            total += delta
            progressed = True
            if total + glass_tris >= budget_target:
                break
        if not progressed:
            break
    log("PROXY BUDGET allocated low=%d glass=%d total=%d target=%d" % (
        total, glass_tris, total + glass_tris, budget_target))

    # ---- build the proxies at the chosen level
    for c in clusters:
        verts, faces = c["geoms"][c["level"]]
        c["proxy_tris"] = len(faces)
        fmax, fmean = _fit_points(verts, faces, c["_pts"])
        c["fit_max_mm"] = round(fmax * 1000.0, 4)
        c["fit_mean_mm"] = round(fmean * 1000.0, 4)
        pmax = 0.0
        for p in verts:
            hit = bvh.find_nearest(Vector(tuple(p)))
            d = hit[3] if hit[0] is not None else 999.0
            pmax = max(pmax, d)
        c["proxy_max_mm"] = round(pmax * 1000.0, 4)
        _add_proxy(proxy_objs, verts, faces,
                   "proxy_%03d_%s_%03d" % (c["group"], c["kind"], c["id"]),
                   mats[c["group"]], c["kind"])
        log("PROXY CLUSTER id=%d group=%s kind=%s parts=%d src_tris=%d proxy_tris=%d "
            "level=%d fit_max_mm=%.2f fit_mean_mm=%.2f dims_mm=%s" % (
                c["id"], c["object"], c["kind"], c["parts"], c["source_tris"],
                c["proxy_tris"], c["level"], c["fit_max_mm"], c["fit_mean_mm"],
                c["dims_mm"]))

    group_boxes = {}
    group_obbs = {}
    for c in clusters:
        verts = c["geoms"][c["level"]][0]
        if not len(verts):
            continue
        group_boxes.setdefault(c["group"], []).append(
            [verts.min(axis=0).tolist(), verts.max(axis=0).tolist()])
        group_obbs.setdefault(c["group"], []).append({
            "center": [float(x) for x in c["_center"]],
            "axes": [[float(x) for x in row] for row in np.array(c["_axes"]).T],
            "ext": [float(x) + 0.004 for x in c["_ext"]],
        })

    for c in clusters:
        c.pop("_pts", None)
        c.pop("_tris", None)
        c.pop("_center", None)
        c.pop("_axes", None)
        c.pop("_mn", None)
        c.pop("_mx", None)
        c.pop("_ext", None)
        c.pop("_info", None)
        c.pop("geoms", None)

    glass = _make_glass_object(glass_verts, glass_faces, glass_records)
    kind_counts, kind_tris = {}, {}
    for c in clusters:
        kind_counts[c["kind"]] = kind_counts.get(c["kind"], 0) + 1
        kind_tris[c["kind"]] = kind_tris.get(c["kind"], 0) + c["proxy_tris"]
    predicted = sum(c["proxy_tris"] for c in clusters) + glass_tris
    group_rays = {}
    group_kinds = {}
    for c in clusters:
        g = c["group"]
        group_rays[g] = max(group_rays.get(g, 0.0),
                            max(c["fit_max_mm"], c["proxy_max_mm"]) / 1000.0)
        group_kinds.setdefault(g, set()).add(c["kind"])
    log("PROXY DONE clusters=%d proxy_low=%d glass=%d total=%d kinds=%s %.1fs" % (
        len(clusters), predicted - glass_tris, glass_tris, predicted, kind_counts,
        time.time() - t0))
    return {
        "proxies": proxy_objs,
        "glass": glass,
        "clusters": clusters,
        "groups": group_clusters,
        "glass_tris": glass_tris,
        "glass_records": glass_records,
        "predicted_low": predicted - glass_tris,
        "predicted_total": predicted,
        "kind_counts": kind_counts,
        "kind_tris": kind_tris,
        "group_rays": group_rays,
        "group_boxes": group_boxes,
        "group_obbs": group_obbs,
        "group_kinds": {int(k): sorted(v) for k, v in group_kinds.items()},
        "extra_sources": {int(k): sorted(v) for k, v in deferred_sources.items()},
        "seconds": round(time.time() - t0, 2),
        "target": budget_target,
    }


def _glass_groups(ob):
    """Adjacent glass faces whose normals agree (<=8 deg) form one panel."""
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=1e-5)
    bm.faces.ensure_lookup_table()
    bm.faces.index_update()
    bm.normal_update()
    mw = np.array(ob.matrix_world, dtype=np.float64)
    n = len(bm.faces)
    parent = np.arange(n)

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    edge_faces = {}
    for f in bm.faces:
        for e in f.edges:
            edge_faces.setdefault(e.index, []).append(f.index)
    cos_th = math.cos(math.radians(8.0))
    for faces in edge_faces.values():
        for a in range(len(faces)):
            fa = bm.faces[faces[a]]
            for b in range(a + 1, len(faces)):
                fb = bm.faces[faces[b]]
                if fa.normal.dot(fb.normal) >= cos_th:
                    ra, rb = find(fa.index), find(fb.index)
                    if ra != rb:
                        parent[rb] = ra
    groups = {}
    for i in range(n):
        groups.setdefault(find(i), []).append(i)
    out = []
    for ids in groups.values():
        idx, verts, tris = {}, [], []
        area = 0.0
        for i in ids:
            f = bm.faces[i]
            area += f.calc_area()
            face_ids = []
            for v in f.verts:
                p = tuple(mw[:3, :3] @ np.array(v.co) + mw[:3, 3])
                if p not in idx:
                    idx[p] = len(verts)
                    verts.append(p)
                face_ids.append(idx[p])
            for k in range(1, len(face_ids) - 1):
                tris.append((face_ids[0], face_ids[k], face_ids[k + 1]))
        if tris:
            arr = np.array(verts, dtype=np.float64)
            out.append((arr, tris, area, arr.min(axis=0), arr.max(axis=0)))
    bm.free()
    return out


def _planar_chunks(pts, D, depth=0):
    if len(pts) < 3:
        return []
    center, axes, _mn, _mx, ext = _pca(pts)
    e = np.sort(ext)[::-1]
    if e[2] <= max(0.02 * e[0], 0.01 * D) or depth >= 4:
        return [(pts, center, axes, ext)]
    local = (pts - center) @ axes
    split = float(np.median(local[:, 0]))
    left = pts[local[:, 0] <= split]
    right = pts[local[:, 0] > split]
    if len(left) < 3 or len(right) < 3:
        return [(pts, center, axes, ext)]
    return (_planar_chunks(left, D, depth + 1)
            + _planar_chunks(right, D, depth + 1))


def _build_glass(glass_sources, D):
    """Rebuild glass as low-poly panels that stay on their own source faces.

    Each normal-connected group is collapsed to a few triangles.  Collapse only
    moves vertices along source edges/interiors, and the result is clamped to the
    group's own AABB, so no glass proxy can extend past the source glass.
    """
    all_users, all_faces, records = [], [], []
    for ob in glass_sources:
        obj_pts = np.array([tuple(ob.matrix_world @ v.co) for v in ob.data.vertices])
        obj_min = obj_pts.min(axis=0)
        obj_max = obj_pts.max(axis=0)
        for verts, tris, area, gmin, gmax in _glass_groups(ob):
            if len(tris) < 1 or area < 1e-8:
                continue
            center, axes, _mn, _mx, ext = _pca(verts)
            e = np.sort(ext)[::-1]
            e0, e1 = max(float(e[0]), EPS), float(e[1])
            if e0 < 0.03 * D or e1 < 0.03 * D or e0 * e1 < 0.003:
                continue  # bevel slivers, mullion crumbs
            local = (verts - center) @ axes
            a_mat = np.c_[local[:, 0], local[:, 1], np.ones(len(local))]
            coef, _res, _rank, _sv = np.linalg.lstsq(a_mat, local[:, 2], rcond=None)
            resid = float(np.abs(local[:, 2] - a_mat @ coef).max())
            span = max(e0, e1)
            curved = resid > 0.001
            target = 2 if not curved else max(4, min(16, 2 + int(
                math.ceil(resid / max(0.01 * span, EPS))) * 2))
            if len(tris) > target:
                v, f = _decimate_proxy(verts, tris, verts, target)
            else:
                v, f = verts, tris
            if not f:
                continue
            # Stay inside the source glass object's own extent.
            v = np.clip(v, obj_min, obj_max)
            v = np.clip(v, gmin, gmax)
            base = len(all_users)
            all_users.extend([tuple(q) for q in v])
            all_faces.extend([tuple(base + i for i in face) for face in f])
            records.append({"id": len(records), "object": ob.name, "tris": len(f),
                            "dims_mm": [round(float(x) * 1000.0, 2) for x in ext],
                            "center_mm": [round(float(x) * 1000.0, 2) for x in center],
                            "curved": curved})
            log("PROXY GLASS id=%d source=%s tris=%d dims_mm=%s curved=%s" % (
                records[-1]["id"], ob.name, len(f), records[-1]["dims_mm"], curved))
    log("PROXY GLASS panels=%d tris=%d" % (len(records), len(all_faces)))
    return np.array(all_users, dtype=np.float64), all_faces, records


def _make_glass_object(verts, faces, records):
    if not faces:
        return None
    ob = _new_object("proxy_glass", verts, faces)
    ob.data.uv_layers.new(name="UVMap")
    # cheap planar UVs: the glass material has no texture, export only needs the layer
    for loop in ob.data.loops:
        co = ob.data.vertices[loop.vertex_index].co
        ob.data.uv_layers.active.data[loop.index].uv = (co.x * 0.2 + 0.5,
                                                        co.y * 0.2 + 0.5)
    return ob


# --------------------------------------------------------------------------- bake pieces


def split_pieces(low, poly_group, atlas):
    """One low object per source group, all sharing the joined UVs + atlas."""
    pieces = []
    n = len(low.data.polygons)
    if len(poly_group) != n:
        raise RuntimeError("poly_group length %d != polygons %d" % (len(poly_group), n))
    for gi in sorted(set(poly_group)):
        bm = bmesh.new()
        bm.from_mesh(low.data)
        bm.faces.ensure_lookup_table()
        if len(bm.faces) != n:
            raise RuntimeError("bmesh face count changed")
        kill = [bm.faces[i] for i in range(n) if poly_group[i] != gi]
        if kill:
            bmesh.ops.delete(bm, geom=kill, context='FACES')
        me = bpy.data.meshes.new("pb_piece_%03d" % gi)
        bm.to_mesh(me)
        bm.free()
        if len(me.polygons) == 0:
            bpy.data.meshes.remove(me)
            continue
        ob = bpy.data.objects.new("pb_piece_%03d" % gi, me)
        bpy.context.scene.collection.objects.link(ob)
        me.materials.clear()
        me.materials.append(atlas["mat"])
        for p in me.polygons:
            p.material_index = 0
        pieces.append({"group": int(gi), "low": ob})
    log("PROXY PIECES groups=%d tris=%s" % (
        len(pieces), [tri_count(p["low"]) for p in pieces]))
    return pieces


def poly_groups(low):
    """Read the per-face source-group id from the temporary group materials."""
    out = []
    names = {}
    for slot in low.material_slots:
        mat = slot.material
        if mat is not None and mat.name.startswith("pb_group_"):
            names[mat.name] = int(mat.name.rsplit("_", 1)[1])
    if not names:
        return None
    for p in low.data.polygons:
        mat = low.material_slots[p.material_index].material if low.material_slots else None
        if mat is None or mat.name not in names:
            out.append(-1)
        else:
            out.append(names[mat.name])
    log("PROXY GROUPS faces=%d source_groups=%d" % (len(out), len(names)))
    return out


def drop_group_materials(low):
    for mat in list(bpy.data.materials):
        if mat.name.startswith("pb_group_"):
            try:
                bpy.data.materials.remove(mat)
            except RuntimeError:
                pass


def parse_bbox(report_box):
    return {
        "min": [float(v) for v in report_box["min"]],
        "max": [float(v) for v in report_box["max"]],
        "size": [float(v) for v in report_box["size"]],
        "diagonal_m": float(report_box["diagonal_m"]),
    }
