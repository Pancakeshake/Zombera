"""Signed-ish gap between a garment and the body: per-vertex distance to the nearest body surface.

A shell (rucksack, cap, boots) legitimately intersects the body with its inner wall, so the useful numbers
are: how far the CLOSEST part is (does it touch?), the median, and how deep the deepest vertex sits.
Read-only.

  blender --background <file.blend> --python AgentScripts/probe_object_gap.py -- \
      --object Backpack_M --body UMA_Human_Male
"""

import argparse
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True)
p.add_argument("--body", default="UMA_Human_Male")
opts = p.parse_args(args)

body = bpy.data.objects[opts.body]
obj = bpy.data.objects[opts.object]
mw = body.matrix_world
pts = [mw @ v.co for v in body.data.vertices]
polys = [tuple(ply.vertices) for ply in body.data.polygons]
bvh = BVHTree.FromPolygons(pts, polys, all_triangles=False)

ow = obj.matrix_world
dists = []
nearest = []
for v in obj.data.vertices:
    q = ow @ v.co
    loc, nor, idx, d = bvh.find_nearest(q, 2.0)
    if loc is None:
        continue
    d = (q - loc).length
    dists.append(d)
    nearest.append(q)
dists.sort()
print("GAP %s vs %s: %d of %d vertices measured"
      % (obj.name, body.name, len(dists), len(obj.data.vertices)))
if dists:
    print("GAP min %.4f  p05 %.4f  median %.4f  p95 %.4f  max %.4f m"
          % (dists[0], dists[int(len(dists) * 0.05)], dists[len(dists) // 2],
             dists[int(len(dists) * 0.95)], dists[-1]))
    print("GAP within 1 cm of the body: %d; within 3 cm: %d"
          % (sum(1 for d in dists if d <= 0.01), sum(1 for d in dists if d <= 0.03)))
