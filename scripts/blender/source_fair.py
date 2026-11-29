"""A10 wave 4: fair a coarse garment source before retopo: subdivide, even planar rims, Taubin interior,
then hold every vertex within --max-dev of the subdivided surface so the silhouette stays put."""

import argparse
import json
import sys
from collections import deque

import numpy as np


def boundary_loops(faces):
    count = {}
    for face in faces:
        for a, b in zip(face, face[1:] + face[:1]):
            key = (min(a, b), max(a, b))
            count[key] = count.get(key, 0) + 1
    links = {}
    for a, b in (key for key, n in count.items() if n == 1):
        links.setdefault(a, []).append(b)
        links.setdefault(b, []).append(a)
    loops, used = [], set()
    for start in links:
        if start in used:
            continue
        loop, prev, cur = [start], None, start
        used.add(start)
        while True:
            nxt = next((v for v in links[cur] if v != prev and v not in used), None)
            if nxt is None:
                break
            loop.append(nxt)
            used.add(nxt)
            prev, cur = cur, nxt
        if len(loop) >= 3:
            loops.append(np.array(loop))
    return loops


def fair_rim(points, iters):
    centre = points.mean(axis=0)
    normal = np.linalg.svd(points - centre)[2][2]
    points = points - np.outer((points - centre) @ normal, normal)
    radius = np.linalg.norm(points - centre, axis=1).mean()
    for _ in range(iters):
        points = points + 0.5 * ((np.roll(points, 1, axis=0) + np.roll(points, -1, axis=0)) / 2 - points)
    return centre + (points - centre) * radius / np.linalg.norm(points - centre, axis=1).mean()


def ring_hops(count, edges, seeds):
    neighbours = [[] for _ in range(count)]
    for a, b in edges:
        neighbours[a].append(b)
        neighbours[b].append(a)
    hops = np.full(count, 10 ** 6)
    nearest = np.zeros(count, dtype=int)
    queue = deque(seeds)
    hops[seeds] = 0
    nearest[seeds] = seeds
    while queue:
        v = queue.popleft()
        for n in neighbours[v]:
            if hops[n] > hops[v] + 1:
                hops[n], nearest[n] = hops[v] + 1, nearest[v]
                queue.append(n)
    return hops, nearest


def small_parts(count, edges, minimum):
    """Vertices of connected parts with fewer than `minimum` vertices (loose pull tabs on the boots)."""
    left, drop = set(range(count)), []
    while left:
        hops, _ = ring_hops(count, edges, np.array([min(left)]))
        part = np.flatnonzero(hops < 10 ** 6)
        left -= set(part.tolist())
        if len(part) < minimum:
            drop.extend(part.tolist())
    return drop


def taubin(co, edges, fixed, iters, lam=0.5, mu=-0.53):
    degree = np.bincount(edges.ravel(), minlength=len(co)).clip(min=1)[:, None]
    a, b = edges.T
    free = ~fixed[:, None]
    for factor in [lam, mu] * iters:
        sums = np.zeros_like(co)
        np.add.at(sums, a, co[b])
        np.add.at(sums, b, co[a])
        co = co + free * factor * (sums / degree - co)
    return co


def fair(co, faces, edges, rim_iters, rim_rings, smooth_iters):
    loops = boundary_loops(faces)
    target = co.copy()
    for loop in loops:
        target[loop] = fair_rim(co[loop], rim_iters)
    fixed = np.zeros(len(co), dtype=bool)
    if loops:
        seeds = np.concatenate(loops)
        fixed[seeds] = True
        hops, nearest = ring_hops(len(co), edges, seeds)
        co = co + (target - co)[nearest] * np.clip(1 - hops / (rim_rings + 1), 0, 1)[:, None]
    return taubin(co, edges, fixed, smooth_iters), len(loops)


def fair_openings(co, faces, edges, rings, iters):
    """Taubin the band within `rings` edge hops of each opening, rims included; the rest stays put."""
    loops = boundary_loops(faces)
    if not loops or rings <= 0:
        return co.copy(), loops, 0
    hops, _ = ring_hops(len(co), edges, np.concatenate(loops))
    return taubin(co, edges, hops > rings, iters), loops, int((hops <= rings).sum())


def smooth_region(co, edges, points, radius, iters):
    """Taubin only the vertices within `radius` of any of `points` (toe breaks on the boots)."""
    near = np.zeros(len(co), dtype=bool)
    for p in points:
        near |= np.linalg.norm(co - p, axis=1) <= radius
    return taubin(co, edges, ~near, iters), int(near.sum())


def self_check():
    rng = np.random.default_rng(1)
    around, rings = 32, 4
    angle = np.arange(around) * 2 * np.pi / around
    co = np.array([(np.cos(t), np.sin(t), z) for z in np.linspace(0, 0.1, rings) for t in angle]) * [0.06, 0.06, 1]
    top = np.arange(around) + around * (rings - 1)
    co[top, 2] += rng.normal(0, 0.005, around)
    co[top, :2] *= 1 + rng.normal(0, 0.05, around)[:, None]
    faces = [(r * around + i, r * around + (i + 1) % around, (r + 1) * around + (i + 1) % around, (r + 1) * around + i)
             for r in range(rings - 1) for i in range(around)]
    edges = np.array(sorted({(min(a, b), max(a, b)) for f in faces for a, b in zip(f, f[1:] + f[:1])}))

    def radius_std(points):
        return np.linalg.norm(points[:, :2] - points[:, :2].mean(axis=0), axis=1).std()

    out, loops = fair(co, faces, edges, 20, 2, 5)
    rim = out[top]
    normal = np.linalg.svd(rim - rim.mean(axis=0))[2][2]
    assert loops == 2, loops
    assert np.abs((rim - rim.mean(axis=0)) @ normal).max() < 1e-4
    # Low-frequency noise (an oval) is shape, and the fairing keeps it, so 3x, not the full noise.
    assert radius_std(rim) * 3 < radius_std(co[top]), (radius_std(rim), radius_std(co[top]))
    # Two loose quads beside the cylinder are dropped; the cylinder is kept.
    loose = np.array([[0, 1], [1, 2], [2, 3], [3, 0], [4, 5], [5, 6], [6, 7], [7, 4]]) + len(co)
    assert small_parts(len(co) + 8, np.vstack([edges, loose]), 16) == list(range(len(co), len(co) + 8))
    folded = co.copy()
    folded[around:2 * around, :2] *= 0.6  # pinch the ring next to the bottom rim into a fold
    band, band_loops, touched = fair_openings(folded, faces, edges, 1, 10)
    pinch = lambda c: np.abs(radius_std(c[around:2 * around]) - 0) + np.abs(np.linalg.norm(c[around:2 * around, :2], axis=1).mean() - np.linalg.norm(c[:around, :2], axis=1).mean())
    assert len(band_loops) == 2 and touched == 4 * around and pinch(band) < pinch(folded)
    region, count = smooth_region(co, edges, [co[0]], 1e-9, 3)
    assert count == 1 and np.allclose(region[1:], co[1:])
    print("SELF_CHECK ok=True", flush=True)


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    p = argparse.ArgumentParser()
    p.add_argument("--input")
    p.add_argument("--object")
    p.add_argument("--out")
    p.add_argument("--levels", type=int, default=2)
    p.add_argument("--rim-iters", type=int, default=20)
    p.add_argument("--rim-rings", type=int, default=3)
    p.add_argument("--smooth-iters", type=int, default=10)
    p.add_argument("--max-dev", type=float, default=0.006, help="metres from the subdivided source surface")
    p.add_argument("--min-part-verts", type=int, default=0, help="delete connected parts smaller than this; 0 = keep all")
    p.add_argument("--smooth-points", default="", metavar="X,Y,Z;...", help="world points whose --smooth-radius gets extra Taubin")
    p.add_argument("--smooth-radius", type=float, default=0.05)
    p.add_argument("--smooth-region-iters", type=int, default=10)
    p.add_argument("--self-check", action="store_true")
    opts = p.parse_args(argv)
    if opts.self_check:
        return self_check()

    import bpy
    from mathutils import Vector
    from mathutils.bvhtree import BVHTree

    bpy.ops.wm.open_mainfile(filepath=opts.input)
    obj = bpy.data.objects[opts.object]
    before = len(obj.data.vertices)
    dropped = []
    if opts.min_part_verts:
        import bmesh
        mesh = obj.data
        dropped = small_parts(len(mesh.vertices), np.array([tuple(e.vertices) for e in mesh.edges], dtype=int).reshape(-1, 2),
                              opts.min_part_verts)
        bm = bmesh.new()
        bm.from_mesh(mesh)
        bm.verts.ensure_lookup_table()
        bmesh.ops.delete(bm, geom=[bm.verts[i] for i in dropped], context="VERTS")
        bm.to_mesh(mesh)
        bm.free()
    for other in bpy.context.view_layer.objects:
        other.select_set(other == obj)
    bpy.context.view_layer.objects.active = obj
    if opts.levels:
        mod = obj.modifiers.new("fair_subsurf", "SUBSURF")
        mod.levels = mod.render_levels = opts.levels
        bpy.ops.object.modifier_move_to_index(modifier=mod.name, index=0)
        bpy.ops.object.modifier_apply(modifier=mod.name)

    mesh = obj.data
    co = np.empty(len(mesh.vertices) * 3)
    mesh.vertices.foreach_get("co", co)
    co = co.reshape(-1, 3)
    faces = [tuple(poly.vertices) for poly in mesh.polygons]
    edges = np.array([tuple(edge.vertices) for edge in mesh.edges], dtype=int).reshape(-1, 2)
    reference = BVHTree.FromPolygons(co.tolist(), faces)
    co, loops = fair(co, faces, edges, opts.rim_iters, opts.rim_rings, opts.smooth_iters)

    dev = np.zeros(len(co))
    for i in range(len(co)):
        hit = reference.find_nearest(Vector(co[i]))[0]
        if hit is None:
            continue
        offset = co[i] - np.array(hit)
        dev[i] = np.linalg.norm(offset)
        if dev[i] > opts.max_dev:
            co[i] = np.array(hit) + offset * opts.max_dev / dev[i]
            dev[i] = opts.max_dev
    region = 0
    if opts.smooth_points:
        # After the max-dev clamp on purpose: the clamp would pin the toe-break ridge back.
        inv = obj.matrix_world.inverted()
        points = [np.array(inv @ Vector([float(x) for x in p.split(",")])) for p in opts.smooth_points.split(";")]
        co, region = smooth_region(co, edges, points, opts.smooth_radius, opts.smooth_region_iters)
    mesh.vertices.foreach_set("co", co.astype(np.float32).ravel())
    mesh.update()
    bpy.ops.wm.save_as_mainfile(filepath=opts.out, copy=True)
    print("FAIR " + json.dumps({"verts_before": before, "verts_after": len(co), "loops": loops, "dropped_verts": len(dropped), "region_verts": region,
                                "min_part_verts": opts.min_part_verts,
                                "max_dev_mm": round(float(dev.max()) * 1000, 2),
                                "p95_dev_mm": round(float(np.percentile(dev, 95)) * 1000, 2)}), flush=True)


if __name__ == "__main__":
    main()
