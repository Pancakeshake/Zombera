"""Measure the boundary loops of a garment mesh: radius and best-fit plane normal.

A sleeve cuff is a closed loop AROUND the arm, so the normal of its best-fit plane IS
the arm axis the sleeve was authored around. That makes this the honest way to ask
"what arm angle was this shirt built for?" instead of guessing.

The normal is the eigenvector of the loop's covariance with the smallest eigenvalue,
taken with numpy -- a least-squares plane fit, not a triangle-normal average, which is
skewed by how the loop happens to be tessellated.

Usage:
  blender --background <file.blend> --python AgentScripts\measure_garment_cuffs.py \
      -- --mesh Shirt_Fix [--min-verts 8] [--json out.json]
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

p = argparse.ArgumentParser(prog="measure_garment_cuffs")
p.add_argument("--mesh", required=True)
p.add_argument("--min-verts", type=int, default=8)
p.add_argument("--json", default=None)
opts = p.parse_args(raw)

obj = bpy.data.objects[opts.mesh]
mw = obj.matrix_world

# Measure the EVALUATED mesh, not obj.data. obj.data holds REST geometry, so a garment posed
# by its armature reads back at its unposed angle -- measured: Shirt_Real reported 63.23 deg
# both before and after a 43.5 deg pose that had demonstrably moved 1200 of its vertices.
# When nothing poses the mesh the two are identical, so this is strictly more informative.
dg = bpy.context.evaluated_depsgraph_get()
dg.update()
baked = bpy.data.meshes.new_from_object(obj.evaluated_get(dg))
posed = len(baked.vertices) == len(obj.data.vertices)
mesh = baked if posed else obj.data
if not posed:
    print("CUFFS note: evaluated mesh changed vertex count; measuring rest geometry")

# Boundary edges: used by exactly one polygon.
edge_use = {}
for poly in mesh.polygons:
    for key in poly.edge_keys:
        edge_use[key] = edge_use.get(key, 0) + 1
boundary = [k for k, v in edge_use.items() if v == 1]

# Chain the boundary edges into loops.
adjacency = {}
for a, b in boundary:
    adjacency.setdefault(a, []).append(b)
    adjacency.setdefault(b, []).append(a)

seen = set()
loops = []
for start in adjacency:
    if start in seen:
        continue
    stack = [start]
    comp = []
    while stack:
        v = stack.pop()
        if v in seen:
            continue
        seen.add(v)
        comp.append(v)
        for n in adjacency.get(v, ()):
            if n not in seen:
                stack.append(n)
    if len(comp) >= opts.min_verts:
        loops.append(comp)

report = {"mesh": opts.mesh, "vertices": len(mesh.vertices),
          "measured": "evaluated" if posed else "rest",
          "boundary_vertices": len(adjacency), "loops": []}

for comp in loops:
    pts = np.array([list(mw @ mesh.vertices[i].co) for i in comp])
    centroid = pts.mean(axis=0)
    centred = pts - centroid
    cov = np.cov(centred.T)
    evals, evecs = np.linalg.eigh(cov)
    normal = evecs[:, 0]
    normal = normal / np.linalg.norm(normal)
    # A plane normal is sign-ambiguous; orient it downward for a readable angle.
    if normal[2] > 0:
        normal = -normal
    radius = float(np.linalg.norm(centred, axis=1).mean())
    report["loops"].append({
        "verts": len(comp),
        "centroid": [round(float(c), 5) for c in centroid],
        "radius_m": round(radius, 5),
        "normal": [round(float(c), 4) for c in normal],
        "angle_below_horizontal_deg": round(
            math.degrees(math.asin(max(-1.0, min(1.0, -float(normal[2]))))), 2),
        # How planar the loop actually is; a collapsed/crumpled loop is not planar.
        "planarity_residual": round(float(math.sqrt(max(0.0, evals[0]))), 5),
        "thickness_m": round(float(math.sqrt(max(0.0, evals[1]))), 5),
    })

report["loops"].sort(key=lambda r: -r["verts"])

text = json.dumps(report, indent=2)
print("CUFFS_JSON_BEGIN")
print(json.dumps([{k: v for k, v in r.items() if k != "centroid"}
                  for r in report["loops"][:12]], indent=1))
print("CUFFS_JSON_END")

if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        fh.write(text)
