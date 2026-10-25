"""How many smoothing passes does the glove conform actually need?

The conform keeps each needing vertex's full correction and averages the field across the mesh, so the
pass count does not change *what gets fixed* - it changes how far the correction bleeds onto neighbours
that needed nothing. That bleed is what lifts the median (6.45 seat -> 8.32 after conform). This runs the
real `glove_conform.conform_glove` on the fit's own register-stage dump at several pass counts, so the
choice is measured against the master (6.12 mm median / 1 inside / worst -2.52) instead of assumed.

    blender --background <blend with the body> --python AgentScripts/sweep_glove_conform.py -- <register.json>
"""
import json
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import glove_conform

argv = sys.argv[sys.argv.index("--") + 1:]
DUMP = argv[0]
BODY = "UMA_Human_Male"
MASTER = {"median": 6.12, "p95": 14.75, "worst": -2.52, "inside": 1}


def body_tree(name):
    body = bpy.data.objects[name]
    depsgraph = bpy.context.evaluated_depsgraph_get()
    ev = body.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    matrix = body.matrix_world
    points = [matrix @ v.co for v in mesh.vertices]
    polys = [tuple(p.vertices) for p in mesh.polygons]
    ev.to_mesh_clear()
    return BVHTree.FromPolygons(points, polys, all_triangles=False)


def clearance(points, tree):
    out = []
    for p in points:
        loc, normal, _i, _d = tree.find_nearest(p, 2.0)
        if loc is None:
            out.append(0.0)
            continue
        off = np.array([p[0], p[1], p[2]]) - np.array([loc[0], loc[1], loc[2]])
        out.append(float(np.linalg.norm(off)) * (1.0 if np.dot(np.array(normal), off) >= 0 else -1.0))
    return np.array(out)


def row(label, dist):
    print("  %-34s median %6.2f  p95 %6.2f  worst %7.2f  inside %3d"
          % (label, np.median(dist) * 1e3, np.percentile(dist, 95) * 1e3, dist.min() * 1e3, int((dist < 0).sum())))


with open(DUMP, "r", encoding="utf-8") as handle:
    payload = json.load(handle)
points = [Vector(tuple(p)) for p in payload["points"]]
tris = [tuple(t) for t in payload["tris"]]
tree = body_tree(BODY)
bvh_data = {"bvh": tree}

print("input : %s (%d verts)" % (DUMP.rsplit("\\", 1)[-1], len(points)))
row("before conform (register)", clearance(points, tree))
print("  %-34s median %6.2f  p95 %6.2f  worst %7.2f  inside %3d"
      % ("MASTER, for reference", MASTER["median"], MASTER["p95"], MASTER["worst"], MASTER["inside"]))
print("\nsmoothing pass count:")
for iterations in (24, 16, 12, 8, 6, 4, 2, 0):
    out, _t, _u, stats = glove_conform.conform_glove(
        list(points), tris, bpy.data.objects[BODY], bvh_data, None,
        standoff=glove_conform.STANDOFF, max_move=glove_conform.MAX_MOVE, iterations=iterations)
    dist = clearance(out, tree)
    row("iterations=%d" % iterations, dist)
    print("        moved %3d, needed %3d, face rounds fixed %3d, faces still inside %d (worst %.2f mm)"
          % (stats["moved"], stats["needed"], stats.get("face_fixed", 0), stats.get("faces_inside", 0),
             stats.get("worst_face", 0.0) * 1e3))

# The face-centre rounds move every corner of every offending face, and on this pair they fire ~2,000 times.
# They exist for the GATE, which samples face centres - so the question is what they cost against what they buy.
print("\nface-centre rounds (the gate samples face centres, the clearance table samples vertices):")
for iterations in (24, 8):
    for face_rounds in (3, 2, 1, 0):
        out, _t, _u, stats = glove_conform.conform_glove(
            list(points), tris, bpy.data.objects[BODY], bvh_data, None,
            standoff=glove_conform.STANDOFF, max_move=glove_conform.MAX_MOVE,
            iterations=iterations, face_rounds=face_rounds)
        dist = clearance(out, tree)
        row("iterations=%d face_rounds=%d" % (iterations, face_rounds), dist)
        print("        moved %3d, corner corrections %4d, faces inside %d (worst %.2f mm)"
              % (stats["moved"], stats.get("face_fixed", 0), stats.get("faces_inside", 0),
                 stats.get("worst_face", 0.0) * 1e3))

# THE MINIMUM MOVE. No smoothing and no face rounds is "push exactly the vertices that need it, to exactly the
# standoff and no further" - which is what the master's profile looks like (seat median unchanged, inside
# cleared). The price of no smoothing is a discontinuity where a pushed vertex meets its stationary neighbour,
# so the last row pair measures how much smoothing is needed to hide that.
print("\nminimum move, no face rounds:")
for iterations in (0, 1, 2, 4):
    out, _t, _u, stats = glove_conform.conform_glove(
        list(points), tris, bpy.data.objects[BODY], bvh_data, None,
        standoff=glove_conform.STANDOFF, max_move=glove_conform.MAX_MOVE,
        iterations=iterations, face_rounds=0)
    dist = clearance(out, tree)
    row("iterations=%d face_rounds=0" % iterations, dist)
    moved = [i for i in range(len(points)) if (out[i] - points[i]).length > 1e-5]
    # a pushed vertex next to a stationary one is a step: measure it as the worst displacement JUMP across an edge
    jump = 0.0
    if moved:
        neighbours = glove_conform._adjacency(tris, len(points))
        marked = set(moved)
        for i in moved:
            for j in neighbours[i]:
                if j not in marked:
                    jump = max(jump, (out[i] - points[i]).length)
    print("        moved %3d, worst move %.2f mm, step onto an unmoved neighbour %.2f mm"
          % (len(moved), stats["worst"] * 1e3, jump * 1e3))
