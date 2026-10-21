"""Boundary census of a mesh: how many open edges, and where they are.

A garment shell that is OPEN at the bottom explains a lot: an open rim ABOVE the body's sole plane lets
the body be seen underneath it from a horizontal view, and no amount of pushing the sole down can close
that, because there is no sole.

  blender --background <file.blend> --python AgentScripts/probe_boundary.py -- --object Camo_boots_M
"""

import argparse
import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", default="Camo_boots_M")
p.add_argument("--json", default=None)
opts = p.parse_args(args)

obj = bpy.data.objects[opts.object]
me = obj.data
mw = obj.matrix_world

count = {}
for ply in me.polygons:
    vs = list(ply.vertices)
    for i in range(len(vs)):
        a, b = vs[i], vs[(i + 1) % len(vs)]
        key = (a, b) if a < b else (b, a)
        count[key] = count.get(key, 0) + 1
boundary = [k for k, n in count.items() if n == 1]
verts = sorted({v for e in boundary for v in e})
pts = [mw @ me.vertices[i].co for i in verts]

print("BOUNDARY %s: %d edges of %d, %d vertices" % (opts.object, len(boundary), len(count), len(verts)))
if pts:
    print("BOUNDARY z range %.4f .. %.4f" % (min(q.z for q in pts), max(q.z for q in pts)))
    lo = [q for q in pts if q.z <= min(q.z for q in pts) + 0.03]
    print("BOUNDARY vertices in the bottom 30 mm: %d, highest %.4f"
          % (len(lo), max((q.z for q in lo), default=0.0)))
    # cluster the boundary vertices by z band, so a bottom rim and a top rim are told apart
    bands = {}
    for q in pts:
        bands.setdefault(round(q.z, 2), 0)
        bands[round(q.z, 2)] += 1
    print("BOUNDARY by z: %s" % ", ".join("%.2f:%d" % (k, bands[k]) for k in sorted(bands)))

# how much of the mesh faces DOWN near the ground, i.e. is there a sole at all
down = [ply for ply in me.polygons
        if (mw.to_3x3() @ ply.normal).z < -0.6
        and (mw @ ply.center).z < 0.03]
print("BOUNDARY downward faces below z 0.03: %d" % len(down))
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump({"boundary_edges": len(boundary), "down_faces": len(down),
                   "z": [min(q.z for q in pts), max(q.z for q in pts)] if pts else None}, fh)
