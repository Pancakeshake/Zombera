"""Measure the POKE-THROUGH a placed garment: body skin that is OUTSIDE the glove.

The pipeline's fit checks ask the garment-side question ("is any garment vertex inside the body"), which a glove
sized inside the hand passes perfectly - every glove vertex is out, because the clearance pass pushed them out.
The question a glove has to answer is the reverse one, exactly like the shirt's bust: how much of the HAND is
outside the glove.

  blender -b <placed.blend> --python AgentScripts\probe_glove_poke.py -- --glove "Swat Gloves_M" --body UMA_Human_Male
"""
import sys

import bpy
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


glove_name = opt("--glove", "")
body_name = opt("--body", "")
reach = float(opt("--reach", "0.05"))
if not glove_name or not body_name:
    raise SystemExit("--glove and --body are required")

dg = bpy.context.evaluated_depsgraph_get()


def world_mesh(obj):
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


gpts, gpolys = world_mesh(bpy.data.objects[glove_name])
bvh = BVHTree.FromPolygons(gpts, gpolys)
bpts, _bp = world_mesh(bpy.data.objects[body_name])

near = outside = 0
worst = 0.0
for p in bpts:
    loc, nor, _idx, dist = bvh.find_nearest(p, reach)
    if loc is None:
        continue
    near += 1
    signed = (p - loc).dot(nor)
    if signed > 0.002:
        outside += 1
        worst = max(worst, signed)
print("GLOVE %-16s body %-18s skin within %.0f mm of glove %d | OUTSIDE the glove %d (%.0f%%) worst %.1f mm"
      % (glove_name, body_name, reach * 1000.0, near, outside,
         100.0 * outside / near if near else 0.0, worst * 1000.0))
print("GLOVE_END")
