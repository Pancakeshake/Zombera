"""A10 wave 7: cut an edge loop around each shirt armhole into the retopo source, and count poles at the armpit.

The cuffs are the two boundary loops with the largest |x|. The armpit is the lowest sleeve vertex beside the torso,
where the lower silhouette jumps from the hem up to the sleeve. The loop is the plane through the armpit whose normal
runs along the sleeve axis, cutting only the sleeve-root faces. "ring" cuts that one loop. "ridge" cuts 3 loops 10 mm
apart and lifts the middle one 10 mm, so QuadriFlow's sharp-edge detection aligns its cross field to the armhole; the
remesh is then snapped back onto the unridged source.

Metric run:  blender --background --python armhole_loop.py -- --mesh LABEL=FILE.blend@OBJECT ... --out poles.json
"""
import json
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from source_fair import boundary_loops  # noqa: E402

BIN = 0.01          # silhouette bin width, metres
JUMP = 0.15         # the sleeve underside sits this far above the hem
POLE_RADIUS = 0.03  # Cody's "no pole within 3 cm of the armpit"
RIDGE_GAP, RIDGE_LIFT = 0.01, 0.01


def surface_points(co, faces, steps=4):
    """Barycentric grid samples on every fan triangle, so a coarse mesh still fills each 1 cm silhouette bin."""
    tris = np.array([(f[0], f[i], f[i + 1]) for f in faces for i in range(1, len(f) - 1)])
    grid = np.array([(a, b, steps - a - b) for a in range(steps + 1) for b in range(steps + 1 - a)], float) / steps
    return np.einsum("gk,tkd->tgd", grid, co[tris]).reshape(-1, 3)


def armpit(co, side, cuff_x):
    """Index of the armpit point on one side (+1 left, -1 right) and its |x|."""
    x = side * co[:, 0]
    lowest = {}
    for i in np.flatnonzero((x > 0.03) & (x < cuff_x)):
        b = int(x[i] // BIN)
        if b not in lowest or co[i, 2] < co[lowest[b], 2]:
            lowest[b] = i
    hem = min(co[i, 2] for i in lowest.values())
    for b in sorted(lowest):
        if co[lowest[b], 2] > hem + JUMP:
            return int(lowest[b]), float(x[lowest[b]])
    raise ValueError("no armpit on side %d" % side)


def armhole_planes(co, faces):
    """[(side, armpit point, plane normal)] for both sleeves."""
    loops = boundary_loops(faces)
    centers = [co[np.asarray(l)].mean(0) for l in loops]
    pts = surface_points(co, faces)
    order = sorted(range(len(loops)), key=lambda i: centers[i][0])
    out = []
    for side, cuff in ((1, centers[order[-1]]), (-1, centers[order[0]])):
        pit, pit_x = armpit(pts, side, side * cuff[0])
        column = np.abs(side * pts[:, 0] - pit_x) < BIN
        mid = pts[pit].copy()
        mid[2] = (pts[pit, 2] + pts[column, 2].max()) / 2
        normal = cuff - mid
        out.append((side, pts[pit], normal / np.linalg.norm(normal)))
    return out


def poles_near(co, faces, point, radius=POLE_RADIUS):
    """Interior vertices with valence != 4 within radius of point, and the nearest such distance."""
    valence, edges = np.zeros(len(co), int), set()
    for f in faces:
        for a, b in zip(f, f[1:] + f[:1]):
            edges.add((min(a, b), max(a, b)))
    for a, b in edges:
        valence[a] += 1
        valence[b] += 1
    rim = set(np.concatenate(boundary_loops(faces)).tolist())
    poles = [i for i in range(len(co)) if valence[i] != 4 and i not in rim]
    dist = np.linalg.norm(co[poles] - point, axis=1) if poles else np.array([np.inf])
    return int((dist < radius).sum()), float(dist.min())


def mesh_arrays(obj):
    """World coordinates (garments import Y-up with a 90 deg object rotation) and faces."""
    mesh = obj.data
    co = np.empty(len(mesh.vertices) * 3)
    mesh.vertices.foreach_get("co", co)
    mw = np.array(obj.matrix_world)
    return co.reshape(-1, 3) @ mw[:3, :3].T + mw[:3, 3], [tuple(p.vertices) for p in mesh.polygons]


def pole_report(obj):
    co, faces = mesh_arrays(obj)
    out = {}
    for side, pit, _ in armhole_planes(co, faces):
        count, nearest = poles_near(co, faces, pit)
        out["L" if side > 0 else "R"] = {"armpit": [round(float(c), 3) for c in pit], "poles_3cm": count,
                                         "nearest_pole_mm": round(nearest * 1000, 1)}
    return out


def cut(obj, mode, log=print):
    """Bisect the armhole loop(s) into obj's mesh in place; returns per-side cut edge counts."""
    import bmesh
    from mathutils import Vector
    co, faces = mesh_arrays(obj)
    planes = armhole_planes(co, faces)
    mw, inv = obj.matrix_world, obj.matrix_world.inverted()
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    out = {}
    for side, pit, normal in planes:
        pit_co, pit_x = pit, side * pit[0]
        offsets = (0.0,) if mode == "ring" else (-RIDGE_GAP, 0.0, RIDGE_GAP)
        cut_edges = []
        for off in offsets:
            region = [f for f in bm.faces if all(side * (mw @ v.co).x >= pit_x - 0.04
                                                 and (mw @ v.co).z >= pit_co[2] - 0.02 for v in f.verts)]
            geom = region + list({e for f in region for e in f.edges}) + list({v for f in region for v in f.verts})
            res = bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-5, plane_co=inv @ Vector(pit_co + off * normal),
                                       plane_no=(inv.to_3x3() @ Vector(normal)).normalized())
            edges = [e for e in res["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
            cut_edges.append(edges)
        if mode == "ridge":
            bm.normal_update()
            for v in {v for e in cut_edges[1] for v in e.verts}:
                v.co += v.normal * RIDGE_LIFT
        out["L" if side > 0 else "R"] = [len(e) for e in cut_edges]
    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()
    log("armhole_loop mode=%s cut_edges=%s" % (mode, json.dumps(out)))
    return out


def snap(obj, source_mesh):
    """Put every vertex back on the unridged source surface."""
    from mathutils.bvhtree import BVHTree
    tree = BVHTree.FromPolygons([v.co.copy() for v in source_mesh.vertices], [tuple(p.vertices) for p in source_mesh.polygons])
    moved = 0.0
    for v in obj.data.vertices:
        hit = tree.find_nearest(v.co)[0]
        if hit is not None:
            moved = max(moved, (hit - v.co).length)
            v.co = hit
    obj.data.update()
    return round(moved * 1000, 1)


def self_check():
    # T-shirt silhouette: torso x in [-0.15, 0.15] from hem z=-0.4 to 0.1, sleeves out to |x|=0.45 with underside z=0.
    pts = [(x, 0.0, z) for x in np.arange(-0.15, 0.151, 0.01) for z in (-0.4, 0.1)]
    pts += [(s * x, 0.0, z) for s in (1, -1) for x in np.arange(0.16, 0.451, 0.01) for z in (0.0, 0.1)]
    co = np.array(pts)
    pit, pit_x = armpit(co, 1, 0.45)
    assert 0.155 < pit_x < 0.175 and co[pit, 2] == 0.0, (pit_x, co[pit])
    grid = np.array([(x, y, 0.0) for y in range(3) for x in range(3)], float) * 0.01
    quads = [(0, 1, 4, 3), (1, 2, 5, 4), (3, 4, 7, 6), (4, 5, 8, 7)]
    assert poles_near(grid, quads, grid[4]) == (0, np.inf)
    assert poles_near(grid, [(0, 1, 4), (0, 4, 3), (1, 2, 5, 4), (3, 4, 7, 6), (4, 5, 8, 7)], grid[4])[0] == 1
    tri = np.array([[0, 0, 0], [1, 0, 0], [0, 1, 0]], float)
    assert len(surface_points(tri, [(0, 1, 2)])) == 15
    print("SELF_CHECK ok=True")


def main(argv):
    if argv == ["--self-check"]:
        return self_check()
    import bpy
    out_path, report = argv[argv.index("--out") + 1], {}
    for i, a in enumerate(argv):
        if a != "--mesh":
            continue
        label, rest = argv[i + 1].split("=", 1)
        path, name = rest.rsplit("@", 1)
        with bpy.data.libraries.load(path) as (src, dst):
            dst.objects = [name]
        report[label] = pole_report(dst.objects[0])
        print("MATRIX %s %s" % (label, [list(map(lambda c: round(c, 3), r)) for r in dst.objects[0].matrix_world]))
        print("POLES %s %s" % (label, json.dumps(report[label])))
    with open(out_path, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=1)


if __name__ == "__main__":
    main(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else ["--self-check"])
