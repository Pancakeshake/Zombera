"""Inspect the unexpected Retopo_Nurse object and report every mesh with an unnamed-origin flag.

Usage: blender -b --factory-startup --python qr_inspect_extra.py -- <file.blend>
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
bpy.ops.wm.open_mainfile(filepath=args[0])

o = bpy.data.objects.get("Retopo_Nurse")
if o is None:
    print("RETOPO_NURSE absent")
else:
    pts = [o.matrix_world @ v.co for v in o.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    print("RETOPO_NURSE verts=%d polys=%d" % (len(o.data.vertices), len(o.data.polygons)))
    print("  uv=%s mats=%s" % ([uv.name for uv in o.data.uv_layers],
                               [m.name if m else None for m in o.data.materials]))
    print("  collections=%s parent=%s" % ([c.name for c in o.users_collection],
                                          o.parent.name if o.parent else None))
    print("  bounds lo=%s hi=%s" % (tuple(round(v, 3) for v in lo), tuple(round(v, 3) for v in hi)))
    print("  users_scene=%d  mesh_data=%r users=%d"
          % (o.users_scene.__len__(), o.data.name, o.data.users))

print("DONE_INSPECT")
