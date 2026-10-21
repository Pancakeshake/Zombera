"""Dump one mesh object's vertices as WORLD positions, indexed, for an absolute bake.

  blender --background <file.blend> --python AgentScripts/DumpObjectWorld.py -- \
      --object Camo_boots_M --out <file.json>
"""

import argparse
import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True)
p.add_argument("--out", required=True)
opts = p.parse_args(args)

obj = bpy.data.objects[opts.object]
mw = obj.matrix_world
pts = [mw @ v.co for v in obj.data.vertices]
payload = {str(i): [round(q.x, 6), round(q.y, 6), round(q.z, 6)] for i, q in enumerate(pts)}
with open(opts.out, "w", encoding="utf-8") as fh:
    json.dump(payload, fh)
print("DUMP %s: %d vertices -> %s" % (opts.object, len(payload), opts.out))
