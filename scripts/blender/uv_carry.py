"""A16: carry points from the QR frame (<g>, unit box) onto <g>_M when the two meshes share no polygon
order (Backpack, Swat Armour, Swat Pants, Swat_Gloves, Denim_Jacket, Police_Shirt, Police_Hat).

Both meshes keep the same UVMap islands, so a point rides its <g> triangle to a texture coordinate,
then the <g>_M triangle holding that coordinate gives its place in the body frame (barycentric, normal
offset kept). Mirrored and
stacked islands put one coordinate on several <g>_M triangles; each <g> island picks the one <g>_M island
whose hits sit nearest a guess seeded from vertices whose coordinate is unambiguous. No distance is ever measured between the two frames."""
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.geometry import barycentric_transform
from bpy_extras.mesh_utils import mesh_linked_uv_islands

UV_EPS = 1e-4   # texture-space distance that still counts as the same coordinate
MIN_SEEDS = 12


def side(obj, co):
    """Per-loop 3D points and UVs of obj (world coords co per vertex), fan-triangulated."""
    me = obj.data
    uv = me.uv_layers.get("UVMap") or me.uv_layers.active
    if uv is None:
        return None
    uvs = np.zeros(len(me.loops) * 2)
    uv.data.foreach_get("uv", uvs)
    lv = np.zeros(len(me.loops), dtype=np.int64)
    me.loops.foreach_get("vertex_index", lv)
    tris, tri_poly = [], []
    for poly in me.polygons:
        ls = list(poly.loop_indices)
        tris += [(ls[0], ls[i], ls[i + 1]) for i in range(1, len(ls) - 1)]
        tri_poly += [poly.index] * (len(ls) - 2)
    island = np.zeros(len(me.polygons), dtype=np.int64)
    for k, polys in enumerate(mesh_linked_uv_islands(me)):
        island[polys] = k
    p3 = [Vector(co[v]) for v in lv]
    p2 = [Vector((u, v, 0.0)) for u, v in uvs.reshape(-1, 2)]
    return {"tris": tris, "island": island[tri_poly], "p3": p3, "p2": p2, "lv": lv,
            "tree3": BVHTree.FromPolygons(p3, tris), "tree2": BVHTree.FromPolygons(p2, tris)}


def uv_hits(s, uv):
    """Every 3D point of side s whose texture coordinate is uv (several on stacked islands)."""
    hits = s["tree2"].find_nearest_range(uv, UV_EPS) or [s["tree2"].find_nearest(uv)]
    out = []
    for loc, _n, ti, _d in hits:
        a, b, c = s["tris"][ti]
        out.append((np.array(barycentric_transform(loc, s["p2"][a], s["p2"][b], s["p2"][c],
                                                   s["p3"][a], s["p3"][b], s["p3"][c])), ti))
    return out


def seed_pairs(src, dst):
    """(<g> points, <g>_M points) for the <g>_M vertices whose coordinate names one <g> point."""
    pairs = []
    for vi, co in enumerate(dst["vco"]):
        pts = [p for li in dst["loops_of"][vi] for p, _ in uv_hits(src, dst["p2"][li])]
        if pts and np.ptp(np.array(pts), axis=0).max() < 1e-3:
            pairs.append((np.mean(pts, axis=0), co))
    return np.array([p for p, _ in pairs]).reshape(-1, 3), np.array([q for _, q in pairs]).reshape(-1, 3)


def local_guess(points, a, b, k=8):
    """Where each point should land: an affine a -> b plus a Gaussian blend of its k nearest seeds'
    residuals, so a strap or a leg posed apart from the rest still gets its own offset."""
    from mathutils.kdtree import KDTree
    ones = lambda x: np.column_stack([x, np.ones(len(x))])
    m = np.linalg.lstsq(ones(a), b, rcond=None)[0]
    resid = b - ones(a) @ m
    tree = KDTree(len(a))
    for i, c in enumerate(a):
        tree.insert(Vector(c), i)
    tree.balance()
    out = ones(np.asarray(points, float)) @ m
    for n, p in enumerate(points):
        found = tree.find_n(Vector(p), k)
        d = np.array([f[2] for f in found])
        w = np.exp(-(d / max(d.max() * 0.5, 1e-9)) ** 2)
        out[n] += w @ resid[[f[1] for f in found]] / w.sum()
    return out, float(np.median(np.linalg.norm(resid, axis=1)))


def locate(src, dst, p):
    """(<g> island, every <g>_M hit of p's texture coordinate, p's signed offset off <g>)."""
    loc, normal, ti, _d = src["tree3"].find_nearest(Vector(p))
    a, b, c = src["tris"][ti]
    uv = barycentric_transform(loc, src["p3"][a], src["p3"][b], src["p3"][c], src["p2"][a], src["p2"][b], src["p2"][c])
    hits = [h for h in uv_hits(dst, uv) if np.isfinite(h[0]).all()]  # zero-area UV triangles give nan
    return src["island"][ti], hits, (Vector(p) - loc).dot(normal)


def island_pick(found, guesses, dst, miss=1.0):
    """<g> island -> the <g>_M island its points land nearest their guesses (a point with no hit there
    costs miss metres), so a stacked strap or glove moves as one piece."""
    nears = {}
    for (isle, hits, _off), guess in zip(found, guesses):
        near = {}
        for x, tj in hits:
            j = dst["island"][tj]
            near[j] = min(near.get(j, miss), float(np.linalg.norm(x - guess)))
        nears.setdefault(isle, []).append(near)
    pick = {}
    for isle, rows in nears.items():
        cost = {j: sum(r.get(j, miss) for r in rows) for r in rows for j in r}
        if cost:
            pick[isle] = min(cost, key=cost.get)
    return pick


def carry(points, src_obj, src_co, dst_obj, dst_co, edges=()):
    """(coords in the <g>_M frame, offsets off <g>, info), or None when either side has no UVMap or too
    few <g>_M vertices have an unambiguous coordinate. uv_coverage is the share of <g>_M corners whose
    coordinate lies on <g>'s layout. edges (vertex index pairs of points) adds a stretch count, edges over
    3x their scaled <g> length; that is shape, not map error (true maps of pants and boots show 1-2%)."""
    src, dst = side(src_obj, src_co), side(dst_obj, dst_co)
    if src is None or dst is None:
        return None
    dst["vco"] = np.asarray(dst_co, float)
    dst["loops_of"] = [[] for _ in range(len(dst_co))]
    for li, v in enumerate(dst["lv"]):
        dst["loops_of"][v].append(li)
    a, b = seed_pairs(src, dst)
    if len(a) < MIN_SEEDS:
        return None
    coverage = np.mean([src["tree2"].find_nearest(q)[3] <= UV_EPS for q in dst["p2"]])
    scale = np.sqrt(((b - b.mean(0)) ** 2).sum() / max(((a - a.mean(0)) ** 2).sum(), 1e-12))
    guesses, resid = local_guess(points, a, b)
    found = [locate(src, dst, p) for p in points]
    pick = island_pick(found, guesses, dst)
    out, offsets, ambiguous = [], [], 0
    for (isle, hits, off), guess in zip(found, guesses):
        offsets.append(abs(off))
        ambiguous += len(hits) > 1
        if not hits:
            out.append(guess)
            continue
        mine = [h for h in hits if dst["island"][h[1]] == pick.get(isle)] or hits
        x, tj = min(mine, key=lambda h: np.linalg.norm(h[0] - guess))
        da, db, dc = (dst["p3"][k] for k in dst["tris"][tj])
        out.append(x + np.array((db - da).cross(dc - da).normalized()) * off * scale)
    out = np.array(out)
    info = {"uv_coverage": round(float(coverage), 4), "uv_seeds": len(a), "uv_affine_resid_mm": round(resid * 1000, 2), "uv_ambiguous": int(ambiguous),
            "uv_scale": round(float(scale), 4)}
    if len(edges):
        e = np.asarray(edges)
        pts = np.asarray(points, float)
        ratio = np.linalg.norm(out[e[:, 0]] - out[e[:, 1]], axis=1) / np.maximum(
            np.linalg.norm(pts[e[:, 0]] - pts[e[:, 1]], axis=1) * scale, 1e-9)
        info.update(uv_edge_p99=round(float(np.percentile(ratio, 99)), 2), uv_torn_edges=int((ratio > 3).sum()),
                    uv_edges=len(e))
    return out, np.array(offsets), info


def self_check():
    """Grids A and B share UVs (stacked islands), C has its own. The copy is doubled, raised and lists its
    quads backwards, so only the UVs pair the two, and only the C-seeded affine tells A from B."""
    import bpy
    grid = [(x / 3, y / 3, 0.0) for y in range(4) for x in range(4)]
    quads = [(y * 4 + x, y * 4 + x + 1, y * 4 + x + 5, y * 4 + x + 4) for y in range(3) for x in range(3)]
    shift = [(0, 0, 0), (10, 0, 0), (0, 10, 0)]
    co = [(x + dx, y + dy, z + dz) for dx, dy, dz in shift for x, y, z in grid]
    uvs = [(x + 2 * (k == 2), y) for k in range(3) for x, y, _ in grid]
    faces = [tuple(v + 16 * k for v in q) for k in range(3) for q in quads]

    def make(name, pts, polys):
        me = bpy.data.meshes.new(name)
        me.from_pydata(pts, [], polys)
        uv = me.uv_layers.new(name="UVMap")
        for loop in me.loops:
            uv.data[loop.index].uv = uvs[loop.vertex_index]
        return bpy.data.objects.new(name, me)

    dst_co = [(x * 2 + 1, y * 2, z * 2 + 5) for x, y, z in co]
    src, dst = make("uvc_src", co, faces), make("uvc_dst", dst_co, faces[::-1])
    out, off, info = carry([(0.25, 0.5, 0.1)], src, np.array(co), dst, np.array(dst_co))
    assert np.allclose(out[0], (1.5, 1.0, 5.2), atol=1e-6), (out, info)
    assert abs(off[0] - 0.1) < 1e-6 and info["uv_ambiguous"] == 1 and info["uv_seeds"] == 16, (off, info)
    for o in (src, dst):
        me = o.data
        bpy.data.objects.remove(o)
        bpy.data.meshes.remove(me)
