"""Dump the island structure of a source garment object: count, verts, bounds per island.

  blender --background <master.blend> --python AgentScripts/probe_islands.py -- --object Camo_boots
"""

import argparse
import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", default="Camo_boots")
p.add_argument("--objects", default="")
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
    return comps


names = [n for n in ([opts.object] + opts.objects.split(",")) if n.strip()]
report = {}
for name in names:
    name = name.strip()
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        report[name] = "MISSING"
        continue
    me = obj.data
    mw = obj.matrix_world
    comps = sorted(islands(me), key=len, reverse=True)
    rows = []
    for comp in comps:
        pts = [mw @ me.vertices[i].co for i in comp]
        lo = [min(q[i] for q in pts) for i in range(3)]
        hi = [max(q[i] for q in pts) for i in range(3)]
        rows.append({"verts": len(comp),
                     "lo": [round(c, 5) for c in lo],
                     "hi": [round(c, 5) for c in hi],
                     "size": [round(hi[i] - lo[i], 5) for i in range(3)]})
    nfaces = len(me.polygons)
    report[name] = {"verts": len(me.vertices), "faces": nfaces,
                    "scale": [round(c, 5) for c in obj.scale],
                    "matrix_translation": [round(c, 5) for c in mw.translation],
                    "islands": len(comps), "rows": rows,
                    "vertex_groups": [g.name for g in obj.vertex_groups]}

print("ISLANDS_JSON_BEGIN")
print(json.dumps(report, indent=1))
print("ISLANDS_JSON_END")
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=1)
