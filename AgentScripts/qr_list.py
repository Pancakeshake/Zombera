"""List nurse-related objects in a .blend, to confirm what a CLI run produced.

Usage: blender -b --factory-startup --python qr_list.py -- <file.blend>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend>")

bpy.ops.wm.open_mainfile(filepath=args[0])
print("FILE %s" % bpy.data.filepath)
print("TOTAL_OBJECTS %d" % len(bpy.data.objects))

for o in sorted(bpy.data.objects, key=lambda x: x.name):
    if o.type != "MESH" or not o.name.lower().startswith("nurse"):
        continue
    print("OBJ %-18s verts=%-6d polys=%-6d uv=%-12s mats=%-32s hide_render=%s hide_viewport=%s"
          % (o.name, len(o.data.vertices), len(o.data.polygons),
             str([uv.name for uv in o.data.uv_layers]),
             str([m.name if m else None for m in o.data.materials]),
             o.hide_render, o.hide_viewport))

print("ALL_MESHES %s" % sorted(o.name for o in bpy.data.objects if o.type == "MESH"))
print("DONE_LIST")
