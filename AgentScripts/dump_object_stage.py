"""Dump one object's world-space mesh into a `render_stage_dump.py` stage file.

The stage strip normally gets its geometry from `EquipClothesOnUmaBody.py --stage-dir`, which only exists while a
fit is running. When the question is about a FITTED file - "which of these four rolls is right" - the geometry
is already in the blend and no fit is needed; this writes it in the same format so the same renderer can frame
it, at whatever centre and size the question needs.

    blender --background <fitted.blend> --python AgentScripts\\dump_object_stage.py -- \
        --object Swat_Gloves_M --out clothes-fit\\glove-crops\\10-roll270.json
"""
import json
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
obj_name, out = "", ""
i = 0
while i < len(argv):
    if argv[i] == "--object" and i + 1 < len(argv):
        obj_name = argv[i + 1]
        i += 2
    elif argv[i] == "--out" and i + 1 < len(argv):
        out = argv[i + 1]
        i += 2
    else:
        i += 1

if not obj_name or not out:
    raise SystemExit("--object and --out are required")
obj = bpy.data.objects.get(obj_name)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r in this file" % obj_name)

matrix = obj.matrix_world
points = [list(matrix @ v.co) for v in obj.data.vertices]
tris = [list(p.vertices) for p in obj.data.polygons]
payload = {"name": obj_name, "points": [[round(c, 6) for c in p] for p in points], "tris": tris, "uvs": None}
with open(out, "w", encoding="utf-8") as handle:
    json.dump(payload, handle)
print("DUMPED %s  %d verts %d faces -> %s" % (obj_name, len(points), len(tris), out))
