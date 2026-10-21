"""Measure the principal axis of a vertex group, as an angle below horizontal.

Needed because a SOLIDIFIED garment is a closed mesh with no boundary loops, so the
cuff-plane method in measure_garment_cuffs.py has nothing to find. The weighted vertices of
a sleeve form a tube around the arm, so the dominant direction of that cluster IS the arm
axis -- a least-squares fit rather than a guessed pair of endpoints.

Usage:
  blender --background <file.blend> --python AgentScripts\measure_group_axis.py \
      -- --mesh Shirt_Shell --groups LeftArmAdjust,RightArmAdjust [--evaluated] [--json out]
"""

import argparse
import json
import math
import os
import sys

import bpy
import numpy as np

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="measure_group_axis")
p.add_argument("--mesh", required=True)
p.add_argument("--groups", required=True)
p.add_argument("--evaluated", action="store_true", default=True)
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

obj = bpy.data.objects[opts.mesh]
mw = obj.matrix_world

dg = bpy.context.evaluated_depsgraph_get()
dg.update()
baked = bpy.data.meshes.new_from_object(obj.evaluated_get(dg))
if len(baked.vertices) == len(obj.data.vertices):
    coords = [mw @ v.co for v in baked.vertices]
else:
    coords = [mw @ v.co for v in obj.data.vertices]
bpy.data.meshes.remove(baked)

by_index = {g.index: g.name for g in obj.vertex_groups}
members = {}
for v in obj.data.vertices:
    for g in v.groups:
        if g.weight > 0.0:
            name = by_index.get(g.group)
            if name:
                members.setdefault(name, []).append(v.index)

report = {"mesh": opts.mesh, "groups": {}}
for name in [n.strip() for n in opts.groups.split(",") if n.strip()]:
    idx = members.get(name, [])
    if len(idx) < 8:
        report["groups"][name] = {"verts": len(idx), "error": "too few weighted vertices"}
        continue
    pts = np.array([list(coords[i]) for i in idx])
    centroid = pts.mean(axis=0)
    centred = pts - centroid
    # Principal axis = eigenvector with the largest eigenvalue.
    evals, evecs = np.linalg.eigh(np.cov(centred.T))
    axis = evecs[:, 2]
    axis = axis / np.linalg.norm(axis)
    if axis[2] > 0:
        axis = -axis
    report["groups"][name] = {
        "verts": len(idx),
        "centroid": [round(float(c), 5) for c in centroid],
        "axis": [round(float(c), 4) for c in axis],
        "angle_below_horizontal_deg": round(
            math.degrees(math.asin(max(-1.0, min(1.0, -float(axis[2]))))), 2),
        "spread_along_axis_m": round(float(math.sqrt(max(0.0, evals[2]))), 5),
    }

print("AXIS_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("AXIS_JSON_END")
if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)
