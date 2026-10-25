"""Topology/orientation facts about the fitted helmet shell, needed before trusting any inside test.

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/analyze_helmet_mesh.py -- --tag M
"""

import sys

import bpy
import bmesh
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
if "--tag" in args:
    tag = args[args.index("--tag") + 1]

name = "Swat Helmet_%s" % tag
obj = bpy.data.objects[name]
me = obj.data
bm = bmesh.new()
bm.from_mesh(me)
bm.edges.ensure_lookup_table()
bm.faces.ensure_lookup_table()
boundary = [e for e in bm.edges if len(e.link_faces) == 1]
nonmanifold = [e for e in bm.edges if len(e.link_faces) > 2]
wire = [e for e in bm.edges if len(e.link_faces) == 0]
volume = bm.calc_volume(signed=True)
print("MESH %s verts %d faces %d boundary %d nonmanifold %d wire %d signed_volume %.6f"
      % (name, len(bm.verts), len(bm.faces), len(boundary), len(nonmanifold), len(wire), volume))
# Normal orientation: does the face normal at the topmost face point up (outward) or down (inward)?
top = max(bm.faces, key=lambda f: f.calc_center_median().z)
print("TOPFACE centre %s normal %s dot_up %.3f"
      % (tuple(round(v, 4) for v in top.calc_center_median()),
         tuple(round(v, 4) for v in top.normal), top.normal.dot(Vector((0, 0, 1)))))
bm.free()

mw = obj.matrix_world
pts = [mw @ v.co for v in me.vertices]
xs = [p.x for p in pts]
ys = [p.y for p in pts]
zs = [p.z for p in pts]
print("BOUNDS x %.4f..%.4f y %.4f..%.4f z %.4f..%.4f"
      % (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)))
