"""Import an FBX into a scratch .blend so the existing ring census can be run against it.

Deliberately stage-free: probe_ring_census.py already owns the ring walk (and its docstring records why a
naive walk lies). This only gets the FBX into a .blend, with NO conversion applied, so the census reports
the mesh's REAL topology rather than one this script produced.
"""
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <in.fbx> <out.blend>")

src, out = args[0], args[1]

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=src)

for obj in bpy.data.objects:
    if obj.type != "MESH":
        continue
    me = obj.data
    quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
    tris = sum(1 for p in me.polygons if len(p.vertices) == 3)
    print("IMPORTED %-24s verts=%-6d faces=%-6d quads=%-6d tris=%-6d (%.1f%% quad)"
          % (obj.name, len(me.vertices), len(me.polygons), quads, tris,
             100.0 * quads / max(1, len(me.polygons))))

os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=out)
print("SAVED", out)
print("DONE_IMPORT")
