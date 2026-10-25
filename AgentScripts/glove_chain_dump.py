"""Dump the finished chain gloves (Glove_L + Glove_R) as world-space points for the fit.

    blender -b <gloves-registered.blend> --python AgentScripts/glove_chain_dump.py -- --out gloves.json

The two objects are separate in the chain; the fit holds the pair as one mesh, so the two sets are concatenated
and the fit maps them by nearest point. Handedness is recorded so the fit can check it did not mirror anything.
"""
import json
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
out = ""
i = 0
while i < len(argv):
    if argv[i] == "--out" and i + 1 < len(argv):
        out = argv[i + 1]
        i += 2
    else:
        i += 1
if not out:
    raise SystemExit("--out <json> is required")

points, tris, uvs, per_object = [], [], [], {}
offset = 0
for name in ("Glove_L", "Glove_R"):
    ob = bpy.data.objects.get(name)
    if ob is None:
        continue
    mw = ob.matrix_basis.copy()
    world = [mw @ v.co for v in ob.data.vertices]
    per_object[name] = {"verts": len(world),
                        "centre": [round(x, 4) for x in (sum(world, Vector()) / len(world))]}
    points.extend([round(x, 6) for x in p] for p in world)
    tris.extend([idx + offset for idx in poly.vertices] for poly in ob.data.polygons)
    layer = ob.data.uv_layers.active
    if layer is not None:
        uvs.extend([round(d.uv[0], 6), round(d.uv[1], 6)] for d in layer.data)
    offset += len(world)

with open(out, "w", encoding="utf-8") as fh:
    json.dump({"blend": bpy.data.filepath, "source": bpy.data.filepath, "objects": per_object, "points": points,
               "tris": tris, "uvs": uvs}, fh, indent=1)
print("CHAIN_DUMP %d points, %d tris, %d uvs %s -> %s" % (len(points), len(tris), len(uvs), per_object, out))
