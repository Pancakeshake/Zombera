"""Dump a garment's WORLD-space vertex positions to JSON, so another file can be compared against it.

Comparing two .blend files directly is fragile: an object appended from another file arrives without the
parent chain that gave it its matrix_world (measured: a median "distance" of 52 m, then 6.6 m when comparing
raw local coordinates instead, because the master's garments are authored in centimetres under a 0.01 object
scale while the pipeline bakes that into the mesh).

Dumping world positions from each file in its own context avoids the whole problem: each file reports where
its geometry actually is in the world, and the comparison is then plain arithmetic.

Run:
  blender --background <blend> --python AgentScripts/DumpGarmentPoints.py -- `
      "A:/tmp/ref.json" White_Shirt_M White_Shirt_F
"""

import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: -- <out.json> <object> [<object> ...]")
out_path = args[0]
wanted = args[1:]

data = {}
for name in wanted:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("  %-18s MISSING" % name)
        continue
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = []
    for v in me.vertices:
        w = mw @ v.co
        pts.append([w.x, w.y, w.z])
    ev.to_mesh_clear()
    data[name] = pts
    print("  %-18s %4d verts  first (%+.4f, %+.4f, %+.4f)"
          % (name, len(pts), pts[0][0], pts[0][1], pts[0][2]) if pts else "  %s EMPTY" % name)

with open(out_path, "w", encoding="utf-8") as fh:
    json.dump(data, fh)
print("WROTE %s (%d objects)" % (out_path, len(data)))
print("PROBE_DONE")
