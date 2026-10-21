"""Census of a multi-island garment: what the pieces are, before cutting or rebuilding any of them.

For each connected component: vertex count, bounds, centroid, aspect, and how much of it lies in front of
the body's back plane (i.e. wraps around the torso) versus behind it. That is what separates a rucksack's
BAG from its SHOULDER STRAPS without guessing from vertex order.

Also prints the rig landmarks a strap has to be routed over, so the numbers in the log can be used directly.

Read-only.

  blender --background <file.blend> --python AgentScripts/ProbePackIslands.py -- \
      --object Backpack_M --body UMA_Human_Male
"""

import argparse
import json
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", default="Backpack_M")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--json", default=None)
opts = p.parse_args(args)


def islands(me):
    adj = [[] for _ in me.vertices]
    for e in me.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)
    seen = [False] * len(me.vertices)
    comps = []
    for s in range(len(me.vertices)):
        if seen[s]:
            continue
        stack = [s]
        seen[s] = True
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in adj[v]:
                if not seen[n]:
                    seen[n] = True
                    stack.append(n)
        comps.append(comp)
    return sorted(comps, key=len, reverse=True)


obj = bpy.data.objects[opts.object]
body = bpy.data.objects[opts.body]
mw = obj.matrix_world
me = obj.data
pts = [mw @ v.co for v in me.vertices]

bw = body.matrix_world
body_pts = [bw @ v.co for v in body.data.vertices]
back_y = max(q.y for q in body_pts)
print("BODY back_y = %.4f, body y %.4f .. %.4f, z %.4f .. %.4f"
      % (back_y, min(q.y for q in body_pts), back_y,
         min(q.z for q in body_pts), max(q.z for q in body_pts)))

rig = body.parent if (body.parent and body.parent.type == "ARMATURE") else None
if rig is not None:
    for name in ("Spine", "Spine1", "UpperBack", "LowerBack", "LeftArm", "RightArm",
                 "LeftShoulder", "RightShoulder", "Neck"):
        b = rig.data.bones.get(name)
        if b is None:
            continue
        head = rig.matrix_world @ b.head_local
        tail = rig.matrix_world @ b.tail_local
        print("BONE %-14s head (%+.4f, %+.4f, %+.4f)  tail (%+.4f, %+.4f, %+.4f)"
              % (name, head.x, head.y, head.z, tail.x, tail.y, tail.z))

comps = islands(me)
report = []
print("ISLANDS %d in %s (%d verts, %d polys)" % (len(comps), obj.name, len(me.vertices), len(me.polygons)))
for gi, comp in enumerate(comps):
    cp = [pts[i] for i in comp]
    lo = Vector((min(q.x for q in cp), min(q.y for q in cp), min(q.z for q in cp)))
    hi = Vector((max(q.x for q in cp), max(q.y for q in cp), max(q.z for q in cp)))
    c = sum(cp, Vector()) / len(cp)
    size = hi - lo
    front = sum(1 for q in cp if q.y < back_y - 0.02)
    print("ISL %2d  %5d verts  centre (%+.4f, %+.4f, %+.4f)  size (%.4f, %.4f, %.4f)  "
          "y %.3f..%.3f  in front of the back: %d"
          % (gi, len(comp), c.x, c.y, c.z, size.x, size.y, size.z, lo.y, hi.y, front))
    report.append({"index": gi, "verts": len(comp), "centre": [round(v, 4) for v in c],
                   "size": [round(v, 4) for v in size], "y": [round(lo.y, 4), round(hi.y, 4)],
                   "front_verts": front})

if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
    print("WROTE", opts.json)
