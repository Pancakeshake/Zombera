"""Dump one or more objects' WORLD-space vertices and polygons to JSON, for plotting outside Blender.

Usage:
  blender -b <file.blend> --python AgentScripts/dump_object_verts.py -- --objects "Police_Hat" --out <file.json>
"""
import argparse
import json
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser(prog="dump_object_verts")
parser.add_argument("--objects", required=True)
parser.add_argument("--out", required=True)
opts = parser.parse_args(argv)

found = {}
for name in [n.strip() for n in opts.objects.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        print("NOT FOUND: %s" % name, flush=True)
        continue
    found[name] = {
        "verts": [list(obj.matrix_world @ v.co) for v in obj.data.vertices],
        "polys": [list(p.vertices) for p in obj.data.polygons],
    }
with open(opts.out, "w", encoding="utf-8") as handle:
    json.dump(found, handle)
print("DONE_DUMP %d object(s) -> %s" % (len(found), opts.out), flush=True)
