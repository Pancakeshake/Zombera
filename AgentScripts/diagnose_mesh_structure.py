"""Describe what a mesh actually IS: islands, and per-height cross sections.

Written because two renders of the same QR result were not enough to say what shape it
was. Islands separate a whole body from a stray limb, and per-Z cross sections show where
mass sits -- a standing figure with arms down has a narrow X extent high up, while a
T-pose is widest at shoulder height.

Usage:
  blender --background <file.blend> --python AgentScripts\diagnose_mesh_structure.py \
      -- --mesh UMA_Human_Male [--bands 12] [--json out.json]
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="diagnose_mesh_structure")
p.add_argument("--mesh", required=True)
p.add_argument("--bands", type=int, default=12)
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

obj = bpy.data.objects[opts.mesh]
mesh = obj.data
mw = obj.matrix_world
pts = [mw @ v.co for v in mesh.vertices]

report = {"mesh": opts.mesh, "verts": len(mesh.vertices), "polys": len(mesh.polygons)}

# ---------------------------------------------------------- connected islands
adjacency = [[] for _ in mesh.vertices]
for edge in mesh.edges:
    a, b = edge.vertices
    adjacency[a].append(b)
    adjacency[b].append(a)

seen = [False] * len(mesh.vertices)
islands = []
for start in range(len(mesh.vertices)):
    if seen[start]:
        continue
    stack = [start]
    seen[start] = True
    comp = []
    while stack:
        v = stack.pop()
        comp.append(v)
        for n in adjacency[v]:
            if not seen[n]:
                seen[n] = True
                stack.append(n)
    islands.append(comp)

islands.sort(key=len, reverse=True)
report["island_count"] = len(islands)
report["islands"] = []
for comp in islands[:12]:
    ps = [pts[i] for i in comp]
    lo = [min(q[i] for q in ps) for i in range(3)]
    hi = [max(q[i] for q in ps) for i in range(3)]
    report["islands"].append({
        "verts": len(comp),
        "bbox_min": [round(c, 4) for c in lo],
        "bbox_max": [round(c, 4) for c in hi],
        "size": [round(hi[i] - lo[i], 4) for i in range(3)],
    })

# ------------------------------------------------------- per-height sections
zlo = min(q.z for q in pts)
zhi = max(q.z for q in pts)
step = (zhi - zlo) / opts.bands
report["z_range"] = [round(zlo, 4), round(zhi, 4)]
report["bands"] = []
for i in range(opts.bands):
    a = zlo + i * step
    b = a + step
    sel = [q for q in pts if (a <= q.z < b) or (i == opts.bands - 1 and q.z >= a)]
    if not sel:
        report["bands"].append({"z": [round(a, 3), round(b, 3)], "verts": 0})
        continue
    report["bands"].append({
        "z": [round(a, 3), round(b, 3)],
        "verts": len(sel),
        "x": [round(min(q.x for q in sel), 3), round(max(q.x for q in sel), 3)],
        "y": [round(min(q.y for q in sel), 3), round(max(q.y for q in sel), 3)],
    })

print("STRUCT_JSON_BEGIN")
print(json.dumps({k: v for k, v in report.items() if k != "bands"}, indent=2))
print("BANDS")
for band in report["bands"]:
    if band["verts"]:
        print("  z %s  verts=%-5d x=%s y=%s"
              % (band["z"], band["verts"], band["x"], band["y"]))
    else:
        print("  z %s  verts=0" % (band["z"],))
print("STRUCT_JSON_END")

if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)
