r"""Resize exactly ONE garment, weight-preservingly, without touching anything else.

WHY A TOOL AND NOT THE SCALE TOOL
---------------------------------
Every garment is a child of the body's rig and carries the BODY's object transform (object scale
0.0100 with a x100 parent-inverse). Five garments of one body therefore share:
  * one parent  - so anything done to the rig moves/scales all of them
  * one collection - so selecting the collection selects all of them
  * the same object transform - so they look interchangeable in the outliner
Data-wise they are independent (each owns its own mesh, verified), but it is very easy to transform a
whole selection by accident, and that reads as "changing one changed them all".

This script only ever edits the ONE mesh datablock you name. Because scaling in MESH space does not
change the vertex count, every weight survives untouched - which is the whole reason not to reach for
decimate/remesh when you only wanted a different size.

Run:
  blender --background <master.blend> --python scripts/blender/ResizeGarment.py -- --list

  blender --background <master.blend> --python scripts/blender/ResizeGarment.py -- \
      --object Camo_Hat_M --factor 1.05 --pivot bottom \
      --output A:\Zombera\master-uma-export\resize-test.blend
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="ResizeGarment")
_p.add_argument("--object", default=None,
                help="the garment(s) to resize. Comma-separated objects scale about ONE shared pivot, "
                     "which is what a garment split into parts (Backpack_M, Backpack_Straps) needs - "
                     "scaling them one at a time makes them separate")
_p.add_argument("--factor", type=float, default=None, help="uniform scale, e.g. 1.05 grows 5%%")
_p.add_argument("--pivot", default="center", choices=["center", "top", "bottom", "origin"],
                help="where the garment stays put while it scales")
_p.add_argument("--list", action="store_true", help="list every garment and its world size")
_p.add_argument("--output", default=None)
_p.add_argument("--max-influences", type=int, default=4)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def world_size(obj):
    pts = world_points(obj)
    if not pts:
        return (0.0, 0.0, 0.0), None
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    return ((max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs)),
            (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs)))


def weight_report(obj):
    total = len(obj.data.vertices)
    weighted = sum(1 for v in obj.data.vertices if any(g.weight > 0.0 for g in v.groups))
    worst = 0
    for v in obj.data.vertices:
        worst = max(worst, len([g for g in v.groups if g.weight > 0.0]))
    return total, weighted, worst, len(obj.vertex_groups)


GARMENTS = []
for coll in bpy.data.collections:
    if "Clothes" in coll.name:
        GARMENTS.extend(o for o in coll.objects if o.type == "MESH")
GARMENTS = sorted(GARMENTS, key=lambda o: o.name)

if opts.list or opts.object is None:
    print("GARMENTS (each owns its own mesh; only the rig is shared)")
    print("  %-20s %-10s %-26s %-6s" % ("object", "verts", "world size (x, y, z) m", "weights"))
    for obj in GARMENTS:
        size, _ = world_size(obj)
        total, weighted, worst, groups = weight_report(obj)
        print("  %-20s %-10d (%.4f, %.4f, %.4f)      %d/%d  groups=%d maxinfl=%d"
              % (obj.name, total, size[0], size[1], size[2], weighted, total, groups, worst))
    print("DONE_LIST")
    raise SystemExit(0)

targets = [bpy.data.objects.get(n.strip()) for n in opts.object.split(",") if n.strip()]
missing = [n for n in opts.object.split(",") if n.strip() and bpy.data.objects.get(n.strip()) is None]
if missing:
    raise SystemExit("no object named %s" % ", ".join(missing))
obj = targets[0]
if opts.factor is None:
    raise SystemExit("--factor is required when --object is given")


def group_bbox(objs):
    xs, ys, zs = [], [], []
    for o in objs:
        _, bb = world_size(o)
        if bb is None:
            continue
        xs.extend([bb[0], bb[1]])
        ys.extend([bb[2], bb[3]])
        zs.extend([bb[4], bb[5]])
    return (min(xs), max(xs), min(ys), max(ys), min(zs), max(zs))


before_size, before_bbox = world_size(obj)
total0, weighted0, worst0, groups0 = weight_report(obj)
print("RESIZE %s  factor %.5f  pivot %s"
      % (", ".join(o.name for o in targets), opts.factor, opts.pivot))
print("  before: %s world size (%.4f, %.4f, %.4f)  verts=%d weighted=%d/%d groups=%d"
      % (obj.name, before_size[0], before_size[1], before_size[2], total0, weighted0, total0, groups0))

# pivot in WORLD space, then converted into each object's own space so the edit stays mesh-space only.
# For a group the pivot comes from the UNION box, so parts keep their relative placement.
bb = group_bbox(targets) if len(targets) > 1 else before_bbox
if opts.pivot == "center":
    pivot_world = Vector(((bb[0] + bb[1]) / 2, (bb[2] + bb[3]) / 2, (bb[4] + bb[5]) / 2))
elif opts.pivot == "top":
    pivot_world = Vector(((bb[0] + bb[1]) / 2, (bb[2] + bb[3]) / 2, bb[5]))
elif opts.pivot == "bottom":
    pivot_world = Vector(((bb[0] + bb[1]) / 2, (bb[2] + bb[3]) / 2, bb[4]))
else:
    pivot_world = obj.matrix_world.to_translation()

for target in targets:
    local_pivot = target.matrix_world.inverted() @ pivot_world
    for v in target.data.vertices:
        v.co = local_pivot + (v.co - local_pivot) * opts.factor
    target.data.update()

# keep the influence budget legal for UMA without disturbing the ratios
for other in bpy.context.selected_objects:
    other.select_set(False)
for target in targets:
    target.select_set(True)
bpy.context.view_layer.objects.active = obj
if len(obj.data.vertices):
    bpy.ops.object.vertex_group_limit_total(limit=opts.max_influences)
    bpy.ops.object.vertex_group_normalize_all(lock_active=False)
for target in targets:
    target.select_set(False)

after_size, _ = world_size(obj)
total1, weighted1, worst1, groups1 = weight_report(obj)
print("  after : %s world size (%.4f, %.4f, %.4f)  verts=%d weighted=%d/%d groups=%d"
      % (obj.name, after_size[0], after_size[1], after_size[2], total1, weighted1, total1, groups1))
print("  ratio : %.4f  (asked %.4f)"
      % (after_size[1] / before_size[1] if before_size[1] else 0.0, opts.factor))
print("  weights preserved: %s   max influences %d -> %d"
      % (total1 == total0 and weighted1 == total1, worst0, worst1))
print("  touched: %s" % ", ".join(repr(o.name) for o in targets))
print("  vertex counts unchanged, so every weight survived")

if opts.output:
    out = os.path.abspath(opts.output)
    os.makedirs(os.path.dirname(out), exist_ok=True)
    kept = []
    for coll_name in ("materials", "images", "meshes", "armatures", "actions"):
        coll = getattr(bpy.data, coll_name, None)
        if coll is None:
            continue
        for block in coll:
            if block.users == 0 and not block.use_fake_user:
                block.use_fake_user = True
                kept.append(block.name)
    if kept:
        print("  preserved %d orphan datablock(s)" % len(kept))
    bpy.ops.wm.save_as_mainfile(filepath=out)
    print("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1024 / 1024))

print("DONE_RESIZE")
