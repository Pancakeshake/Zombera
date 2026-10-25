"""List every boundary loop of a mesh: size, span, centre and pitch, to see which one is a helmet's head opening.

blender -b fitted.blend --python probe_boundary_loops.py -- --object Police_Helmet_M
Reads only; never saves.
"""
import sys
import math
import argparse
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True)
opts = p.parse_args(argv)

obj = bpy.data.objects[opts.object]
dg = bpy.context.evaluated_depsgraph_get()
ev = obj.evaluated_get(dg)
me = ev.to_mesh()
pts = [obj.matrix_world @ v.co for v in me.vertices]
uses = {}
for poly in me.polygons:
    for key in poly.edge_keys:
        uses[key] = uses.get(key, 0) + 1
adjacent = {}
for (a, b), count in uses.items():
    if count == 1:
        adjacent.setdefault(a, []).append(b)
        adjacent.setdefault(b, []).append(a)
seen = set()
loops = []
for start in adjacent:
    if start in seen:
        continue
    loop, current = [start], start
    seen.add(start)
    while True:
        nxt = [n for n in adjacent[current] if n not in seen]
        if not nxt:
            break
        current = nxt[0]
        seen.add(current)
        loop.append(current)
    loops.append(loop)
ev.to_mesh_clear()

lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
print("mesh %d verts, bounds x %.3f..%.3f y %.3f..%.3f z %.3f..%.3f, %d boundary loops"
      % (len(pts), lo.x, hi.x, lo.y, hi.y, lo.z, hi.z, len(loops)))
for loop in sorted(loops, key=len, reverse=True)[:15]:
    rim = [pts[i] for i in loop]
    c = sum(rim, Vector()) / len(rim)
    span = max((a - b).length for a in rim for b in rim)
    dz = max(q.z for q in rim) - min(q.z for q in rim)
    print("loop %3d verts  span %6.1f mm  height range %6.1f mm  centre (%+.3f, %+.3f, %+.3f)  tilt %5.1f deg"
          % (len(loop), span * 1000, dz * 1000, c.x, c.y, c.z, math.degrees(math.atan2(dz, span))))
print("DONE_PROBE")
