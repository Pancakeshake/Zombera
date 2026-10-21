"""Extract a minimal scene (a few objects) from a large .blend, preserving world transforms.

The master blends here are ~256 MB because they carry the whole world. Copying one to
iterate on a single character wastes minutes per save and risks QR/bake picking up the
wrong object. This pulls only the named objects into an empty file.

Paranoia that is load-bearing: `bpy.data.libraries.load` brings object datablocks WITHOUT
their parents, so every object's `matrix_world` would be silently recomputed against a
missing parent chain -- on this rig that is a 0.01 scale and a 1 m offset, i.e. the body
would land somewhere else entirely. So the source world matrices are recorded first and
re-applied afterwards, then the world bounding box is compared and the run FAILS if they
disagree.

Usage:
  blender --background --factory-startup --python AgentScripts\extract_body_scene.py \
      -- --src <big.blend> --dst <small.blend> --keep Hips,UMA_Human_Male,Shirt_Fix
"""

import argparse
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="extract_body_scene")
p.add_argument("--src", required=True)
p.add_argument("--dst", required=True)
p.add_argument("--keep", required=True, help="comma-separated object names")
p.add_argument("--tol", type=float, default=1e-4, help="world bbox tolerance, metres")
opts = p.parse_args(raw)

KEEP = [n.strip() for n in opts.keep.split(",") if n.strip()]

bpy.ops.wm.open_mainfile(filepath=opts.src)

missing = [n for n in KEEP if n not in bpy.data.objects]
if missing:
    raise SystemExit("source has no object(s): %s" % missing)

def world_points(obj):
    """World-space points that actually define where the object is.

    Not `obj.bound_box`: that is a cached/local value that disagreed with the real
    geometry by ~1 m here, which is large enough to hide a genuine transform bug.
    """
    mw = obj.matrix_world
    if obj.type == "MESH":
        return [mw @ v.co for v in obj.data.vertices]
    if obj.type == "ARMATURE":
        pts = []
        for b in obj.data.bones:
            pts.append(mw @ b.head_local)
            pts.append(mw @ b.tail_local)
        return pts
    return [mw @ Vector(c) for c in obj.bound_box]


def world_bbox(obj):
    pts = world_points(obj)
    if not pts:
        return [0.0, 0.0, 0.0], [0.0, 0.0, 0.0]
    return ([min(p[i] for p in pts) for i in range(3)],
            [max(p[i] for p in pts) for i in range(3)])


before = {}
for n in KEEP:
    o = bpy.data.objects[n]
    lo, hi = world_bbox(o)
    before[n] = {
        "matrix_world": [list(r) for r in o.matrix_world],
        "bbox_min": lo,
        "bbox_max": hi,
        "type": o.type,
        "verts": len(o.data.vertices) if o.type == "MESH" else None,
        "vgroups": len(o.vertex_groups) if o.type == "MESH" else None,
        "materials": [s.material.name for s in o.material_slots
                      if s.material] if o.type == "MESH" else [],
    }
print("EXTRACT source objects: %d" % len(bpy.data.objects))

# Fresh empty file, then pull the wanted datablocks in by name.
bpy.ops.wm.read_homefile(use_empty=True)
with bpy.data.libraries.load(opts.src, link=False) as (src_data, dst_data):
    dst_data.objects = [n for n in src_data.objects if n in KEEP]

scene = bpy.context.scene
for obj in dst_data.objects:
    if obj is None:
        continue
    scene.collection.objects.link(obj)

# Restore the world transform the object had in the source, now that parents are gone.
for n in KEEP:
    o = bpy.data.objects.get(n)
    if o is None:
        continue
    o.parent = None
    o.matrix_world = Matrix([list(r) for r in before[n]["matrix_world"]])
bpy.context.view_layer.update()

# Verify: world bbox must land where it was.
failures = []
after = {}
for n in KEEP:
    o = bpy.data.objects.get(n)
    if o is None:
        failures.append("%s did not arrive" % n)
        continue
    lo, hi = world_bbox(o)
    a = {"bbox_min": lo, "bbox_max": hi}
    after[n] = a
    for k in ("bbox_min", "bbox_max"):
        delta = max(abs(a[k][i] - before[n][k][i]) for i in range(3))
        if delta > opts.tol:
            failures.append("%s %s off by %.6f (limit %.6f)" % (n, k, delta, opts.tol))

report = {
    "src": opts.src,
    "dst": opts.dst,
    "kept": KEEP,
    "before": {k: {"bbox_min": [round(x, 6) for x in v["bbox_min"]],
                   "bbox_max": [round(x, 6) for x in v["bbox_max"]],
                   "type": v["type"], "verts": v["verts"], "vgroups": v["vgroups"],
                   "materials": v["materials"]} for k, v in before.items()},
    "after": {k: {"bbox_min": [round(x, 6) for x in v["bbox_min"]],
                  "bbox_max": [round(x, 6) for x in v["bbox_max"]]}
              for k, v in after.items()},
    "failures": failures,
}
print("EXTRACT_JSON_BEGIN")
print(json.dumps(report, indent=2))
print("EXTRACT_JSON_END")

if failures:
    raise SystemExit("EXTRACT FAILED: %s" % "; ".join(failures))

os.makedirs(os.path.dirname(os.path.abspath(opts.dst)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=opts.dst, compress=True)
print("EXTRACT saved %s (%.2f MB)" % (opts.dst, os.path.getsize(opts.dst) / 1024 / 1024))
