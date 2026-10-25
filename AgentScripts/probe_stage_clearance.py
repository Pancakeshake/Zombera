"""Clearance at every stage the fit dumped, so a pass can be judged instead of guessed at.

    blender --background <blend with the body> --python AgentScripts/probe_stage_clearance.py -- <dump dir>
"""
import glob
import json
import os
import sys

import bpy
import numpy as np
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:]
DUMP = argv[0]
BODY = "UMA_Human_Male"


def body_tree(name):
    body = bpy.data.objects[name]
    matrix = body.matrix_world
    points = [tuple(matrix @ v.co) for v in body.data.vertices]
    polys = [tuple(p.vertices) for p in body.data.polygons]
    return BVHTree.FromPolygons(points, polys, all_triangles=False)


def clearance(points, tree):
    out = []
    for p in points:
        loc, normal, _i, _d = tree.find_nearest(tuple(float(c) for c in p), 2.0)
        if loc is None:
            out.append(0.0)
            continue
        off = np.asarray(p, dtype=np.float64) - np.array(loc, dtype=np.float64)
        out.append(float(np.linalg.norm(off)) * (1.0 if np.dot(np.array(normal), off) >= 0 else -1.0))
    return np.array(out)


tree = body_tree(BODY)
print("stage clearance against %s" % BODY)
print("%-34s %6s %7s %7s %7s %5s" % ("stage", "n", "median", "p95", "worst", "in"))
for path in sorted(glob.glob(os.path.join(DUMP, "*.json"))):
    with open(path, "r", encoding="utf-8") as handle:
        payload = json.load(handle)
    dist = clearance(payload["points"], tree)
    print("%-34s %6d %7.2f %7.2f %7.2f %5d"
          % (os.path.basename(path)[:-5], len(dist),
             np.median(dist) * 1e3, np.percentile(dist, 95) * 1e3, dist.min() * 1e3, int((dist < 0).sum())))
