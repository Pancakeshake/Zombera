"""Pick the glove conform setting against BOTH metrics the fit is judged on.

The clearance table samples vertices; the gate samples face centres ("no body through the cloth: 0 of 937
face centres inside the body, limit 1.0 %"). Those two pull in opposite directions here: the face-centre
rounds are what hold the gate at 0.00 %, and they are also what drives a vertex 10.8 mm into the hand.
A setting can only be chosen with both numbers on the table, plus the step in the displacement field that
no smoothing leaves behind.

    blender --background <blend with the body> --python AgentScripts/glove_conform_choose.py -- <register.json>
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
CONFIGS = [(24, 3), (24, 0), (8, 0), (4, 0), (2, 0), (0, 0)]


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


def signed(point, tree):
    loc, normal, _i, _d = tree.find_nearest(point, 2.0)
    if loc is None:
        return 0.0
    off = np.array(point) - np.array(loc)
    return float(np.linalg.norm(off)) * (1.0 if np.dot(np.array(normal), off) >= 0 else -1.0)


def report(label, points, tris, tree):
    vertex = np.array([signed(p, tree) for p in points])
    centres = np.array([signed(sum((points[i] for i in face), Vector()) / len(face), tree) for face in tris])
    step = 0.0
    moves = [(points[i] - ORIGINAL[i]).length for i in range(len(points))]
    moved = {i for i, m in enumerate(moves) if m > 1e-5}
    if moved:
        for i in moved:
            if any(j not in moved for j in NEIGHBOURS[i]):
                step = max(step, moves[i])
    print("  %-16s median %6.2f p95 %6.2f worst %7.2f in %2d | face centres in %3d of %d (%5.2f%%) deepest %6.2f | step %5.2f"
          % (label, np.median(vertex) * 1e3, np.percentile(vertex, 95) * 1e3, vertex.min() * 1e3,
             int((vertex < 0).sum()), int((centres < 0).sum()), len(centres),
             100.0 * (centres < 0).sum() / len(centres), centres.min() * 1e3, step * 1e3))


with open(DUMP, "r", encoding="utf-8") as handle:
    payload = json.load(handle)
ORIGINAL = [Vector(tuple(p)) for p in payload["points"]]
TRIS = [tuple(t) for t in payload["tris"]]
NEIGHBOURS = glove_conform._adjacency(TRIS, len(ORIGINAL))
tree = body_tree(BODY)
bvh_data = {"bvh": tree}

print("metric 1 = vertex clearance (the clearance table). metric 2 = face centres (the gate, limit 1.0 %)")
report("before conform", ORIGINAL, TRIS, tree)
print("  %-16s median  6.12 p95 14.75 worst   -2.52 in  1 | MASTER's stored pair is 6.12 mm / 1 inside"
      % "MASTER")
for iterations, face_rounds in CONFIGS:
    out, _t, _u, stats = glove_conform.conform_glove(
        list(ORIGINAL), TRIS, bpy.data.objects[BODY], bvh_data, None,
        standoff=glove_conform.STANDOFF, max_move=glove_conform.MAX_MOVE,
        iterations=iterations, face_rounds=face_rounds)
    report("it=%d faces=%d" % (iterations, face_rounds), out, TRIS, tree)
