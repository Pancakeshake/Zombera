"""Verify a quad-remesh CLI output.

Read-only: opens the .blend and reports topology, quad ratio, UV layers and material wiring, so the
result can be judged rather than trusted.

Usage: blender -b --factory-startup --python qr_verify_output.py -- <file.blend> [object]
"""
import json
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [object]")
path = args[0]
want = args[1] if len(args) > 1 else None

bpy.ops.wm.open_mainfile(filepath=path)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
obj = bpy.data.objects.get(want) if want else (meshes[0] if meshes else None)
if obj is None:
    raise SystemExit("no mesh found")

polys = obj.data.polygons
quads = sum(1 for p in polys if len(p.vertices) == 4)
tris = sum(1 for p in polys if len(p.vertices) == 3)
ngons = len(polys) - quads - tris

print("FILE          %s" % path)
print("OBJECT        %r" % obj.name)
print("VERTS         %d" % len(obj.data.vertices))
print("POLYS         %d" % len(polys))
print("QUADS         %d  (%.1f%%)" % (quads, 100.0 * quads / max(1, len(polys))))
print("TRIS          %d" % tris)
print("NGONS         %d" % ngons)
print("UV_LAYERS     %s" % [uv.name for uv in obj.data.uv_layers])
print("MATERIALS     %s" % [m.name if m else None for m in obj.data.materials])
print("VERTEX_COLORS %s" % [c.name for c in obj.data.color_attributes])
print("SCENE_OBJECTS %d" % len(bpy.data.objects))

# Materials -> textures, so it is clear what a later UV re-projection would have to serve.
for mat in obj.data.materials:
    if not mat or not mat.use_nodes:
        continue
    tex = [n.image.name for n in mat.node_tree.nodes
           if n.type == "TEX_IMAGE" and n.image]
    print("TEXTURES      %r -> %s" % (mat.name, tex))

# A UV layer that exists but is all zeros is worse than none: it looks present and maps to a corner.
if obj.data.uv_layers:
    uv = obj.data.uv_layers[0]
    us = [d.uv[0] for d in uv.data]
    vs = [d.uv[1] for d in uv.data]
    print("UV_RANGE      u=[%.3f..%.3f] v=[%.3f..%.3f]"
          % (min(us), max(us), min(vs), max(vs)))
    span = (max(us) - min(us)) + (max(vs) - min(vs))
    print("UV_VERDICT    %s" % ("MEANINGFUL" if span > 0.01 else "DEGENERATE (collapsed to a point)"))

print("DONE_VERIFY")
