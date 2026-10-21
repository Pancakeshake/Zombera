"""Compare two meshes by surface distance, in world space and in local space.

Renders were not enough to tell "the shape is wrong" from "the shape is right and the
transform is wrong", and those need opposite fixes. A nearest-neighbour distance field
separates them cleanly:

  * distances small in BOTH spaces  -> the meshes agree
  * small in LOCAL, large in WORLD  -> the geometry is fine and the object transform is wrong
  * large in both                   -> the geometry itself does not match

Usage:
  blender --background <file.blend> --python AgentScripts\compare_meshes.py \
      -- --a UMA_Human_Male --b UMA_Human_Male_source [--json out.json]
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="compare_meshes")
p.add_argument("--a", required=True, help="mesh to measure")
p.add_argument("--b", required=True, help="mesh to measure against")
p.add_argument("--json", default=None)
opts = p.parse_args(raw)


def stats(values):
    if not values:
        return None
    values = sorted(values)
    n = len(values)
    return {
        "n": n,
        "min": round(values[0], 6),
        "median": round(values[n // 2], 6),
        "p90": round(values[int(n * 0.90)], 6),
        "p99": round(values[int(n * 0.99)], 6),
        "max": round(values[-1], 6),
        "over_1cm": sum(1 for v in values if v > 0.01),
        "over_5cm": sum(1 for v in values if v > 0.05),
    }


def measure(a, b, space):
    """Distance from each vertex of `a` to the surface of `b`."""
    if space == "world":
        b_pts = [b.matrix_world @ v.co for v in b.data.vertices]
        b_polys = b.data.polygons
        a_pts = [a.matrix_world @ v.co for v in a.data.vertices]
    else:
        b_pts = [v.co.copy() for v in b.data.vertices]
        b_polys = b.data.polygons
        a_pts = [v.co.copy() for v in a.data.vertices]

    tris = [tuple(poly.vertices) for poly in b_polys]
    tree = BVHTree.FromPolygons(b_pts, tris, all_triangles=False)
    out = []
    for pt in a_pts:
        hit = tree.find_nearest(pt)
        out.append(hit[3] if hit and hit[3] is not None else float("inf"))
    return stats(out)


obj_a = bpy.data.objects.get(opts.a)
obj_b = bpy.data.objects.get(opts.b)
for o in (obj_a, obj_b):
    if o is None or o.type != "MESH":
        raise SystemExit("missing mesh %r" % (o,))

report = {
    "a": {"name": obj_a.name, "verts": len(obj_a.data.vertices),
          "matrix_world_scale": [round(c, 6) for c in obj_a.matrix_world.to_scale()]},
    "b": {"name": obj_b.name, "verts": len(obj_b.data.vertices),
          "matrix_world_scale": [round(c, 6) for c in obj_b.matrix_world.to_scale()]},
}
report["a_to_b_world"] = measure(obj_a, obj_b, "world")
report["a_to_b_local"] = measure(obj_a, obj_b, "local")

print("COMPARE_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("COMPARE_JSON_END")

if opts.json:
    os.makedirs(os.path.dirname(os.path.abspath(opts.json)), exist_ok=True)
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)
