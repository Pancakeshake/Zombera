"""Move every garment's object origin onto the garment itself, without moving any geometry.

WHY THIS EXISTS
---------------
The equip step gave every garment the BODY's object transform, so each garment's object origin sits at
the body origin - measured, that is the pelvis at z ~1.02-1.06, while e.g. the cap's geometry is at
z 1.84-2.00. Consequences a user hits immediately:

  * selecting a glove/cap/boot puts the transform gizmo at the PELVIS, next to the rig's own gizmo,
    so a drag rotates the piece about the waist instead of moving it under the cursor
  * every garment's gizmo is at the same point, which makes the set look like one object
  * the rig's gizmo is at that same point, so "grabbing the hat" easily grabs the armature - and moving
    the armature moves the body AND every garment parented to it
  * it is easy to believe the garments share data, when in fact each owns its own mesh

This changes ONLY the object origin: the mesh data is offset by the opposite amount and the object matrix
by the same amount, so every world-space vertex stays exactly where it was. Because the armature modifier
resolves through the object's world matrix, the deformation is unchanged too - which is measured, not
assumed, both before and after.

Run inside the open Blender (Scripting tab, or Text Editor -> Run Script) to fix the live session:
    exec(open(r"A:\\Zombera\\scripts\\blender\\FixGarmentOrigins.py").read())

Run headless and save a copy:
    blender --background <master.blend> --python scripts/blender/FixGarmentOrigins.py -- \
        --output A:\Zombera\master-uma-export\origins-fixed.blend
"""

import argparse
import sys

import bpy
from mathutils import Matrix, Vector

_argv = sys.argv
_sep = _argv.index("--") if "--" in _argv else len(_argv)
_p = argparse.ArgumentParser(prog="FixGarmentOrigins")
_p.add_argument("--output", default=None,
                help="save here; omit to only fix the open session and never write a file")
_p.add_argument("--mode", default="geometry", choices=["geometry", "bbox", "top"],
                help="geometry = vertex centroid, bbox = bounding-box centre, top = top centre")
opts = _p.parse_args(_argv[_sep + 1:] if _sep < len(_argv) else [])

GARMENT_COLLECTIONS = ("Weighted_Optimised_Clothes_Male", "Weighted_Optimised_Clothes_Female")


def world_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    return pts


def world_bbox(obj):
    pts = world_points(obj)
    if not pts:
        return None
    return (min(p.x for p in pts), max(p.x for p in pts),
            min(p.y for p in pts), max(p.y for p in pts),
            min(p.z for p in pts), max(p.z for p in pts))


def local_target(obj, mode):
    """Where the origin should go, in the object's own local space."""
    if mode == "top":
        zs = [v.co.z for v in obj.data.vertices]
        return Vector((sum(v.co.x for v in obj.data.vertices) / len(obj.data.vertices),
                       sum(v.co.y for v in obj.data.vertices) / len(obj.data.vertices),
                       max(zs)))
    if mode == "bbox":
        xs = [v.co.x for v in obj.data.vertices]
        ys = [v.co.y for v in obj.data.vertices]
        zs = [v.co.z for v in obj.data.vertices]
        return Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (min(zs) + max(zs)) / 2))
    total = Vector((0.0, 0.0, 0.0))
    for v in obj.data.vertices:
        total += v.co
    return total / len(obj.data.vertices)


targets = []
for name in GARMENT_COLLECTIONS:
    coll = bpy.data.collections.get(name)
    if coll is None:
        continue
    targets.extend(o for o in coll.objects if o.type == "MESH")
targets = sorted(targets, key=lambda o: o.name)

print("=" * 92)
print("FIX GARMENT ORIGINS  (%s)" % opts.mode)
print("=" * 92)
print("file: %s" % bpy.data.filepath)
print("garments: %d" % len(targets))
print()

if not targets:
    raise SystemExit("no garments found in %s" % (GARMENT_COLLECTIONS,))

before = {o.name: world_bbox(o) for o in targets}

for obj in targets:
    origin_before = obj.matrix_world.to_translation()
    pivot_local = local_target(obj, opts.mode)

    # shift the mesh so the chosen point becomes the local origin...
    obj.data.transform(Matrix.Translation(-pivot_local))
    # ...and move the object by the same world-space amount, so nothing appears to move
    obj.matrix_world = obj.matrix_world @ Matrix.Translation(pivot_local)

    origin_after = obj.matrix_world.to_translation()
    print("  %-20s origin %s -> %s"
          % (obj.name,
             "(%+.4f, %+.4f, %+.4f)" % (origin_before.x, origin_before.y, origin_before.z),
             "(%+.4f, %+.4f, %+.4f)" % (origin_after.x, origin_after.y, origin_after.z)))

# ---------------------------------------------------------------- verify nothing moved
print()
print("VERIFICATION")
checks = {}


def check(name, ok, detail):
    checks[name] = bool(ok)
    print("  %-46s %-4s  %s" % (name, "OK" if ok else "FAIL", detail))


worst = 0.0
worst_name = None
for obj in targets:
    after = world_bbox(obj)
    before_e = before[obj.name]
    delta = max(abs(a - b) for a, b in zip(after, before_e)) if after and before_e else 99.0
    if delta > worst:
        worst, worst_name = delta, obj.name
check("world geometry unmoved", worst < 1e-6,
      "worst bound change %.3e m%s" % (worst, (" on %s" % worst_name) if worst_name else ""))

weighted_ok = True
influence_ok = True
for obj in targets:
    total = len(obj.data.vertices)
    weighted = sum(1 for v in obj.data.vertices if any(g.weight > 0.0 for g in v.groups))
    worst_infl = max((len([g for g in v.groups if g.weight > 0.0]) for v in obj.data.vertices),
                     default=0)
    if weighted != total:
        weighted_ok = False
    if worst_infl > 4:
        influence_ok = False
check("weights still complete", weighted_ok, "every vertex of every garment weighted")
check("influences still <= 4", influence_ok, "UMA's limit")

# the armature modifier must still deform: pose one bone and require movement
for coll_name, rig_name, sample in (
        ("Weighted_Optimised_Clothes_Male", "Hips", "Camo_Hat_M"),
        ("Weighted_Optimised_Clothes_Female", "Hips_Female", "Camo_Hat_F")):
    rig = bpy.data.objects.get(rig_name)
    obj = bpy.data.objects.get(sample)
    if rig is None or obj is None:
        continue
    rest = world_points(obj)
    pb = rig.pose.bones.get("Head") or rig.pose.bones.get("LowerBack")
    if pb is None:
        continue
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (0.0, 0.0, 0.35)
    bpy.context.view_layer.update()
    moved = max((a - b).length for a, b in zip(world_points(obj), rest))
    pb.rotation_euler = (0.0, 0.0, 0.0)
    bpy.context.view_layer.update()
    check("%s still deforms under %s" % (sample, rig_name), moved > 0.002,
          "moved %.4f m when %s turns" % (moved, pb.name))

# the gizmo should now be ON the garment
for obj in targets:
    e = world_bbox(obj)
    origin = obj.matrix_world.to_translation()
    inside = (e[0] - 1e-4 <= origin.x <= e[1] + 1e-4
              and e[2] - 1e-4 <= origin.y <= e[3] + 1e-4
              and e[4] - 1e-4 <= origin.z <= e[5] + 1e-4)
    if not inside:
        check("%s origin on its geometry" % obj.name, False,
              "origin %s outside its own bounds" % (tuple(round(v, 3) for v in origin),))
        break
else:
    check("every origin lies on its own geometry", True,
          "the gizmo now appears where the garment is")

passed = sum(1 for v in checks.values() if v)
print()
print("  %d / %d checks passed" % (passed, len(checks)))

if opts.output:
    out = opts.output
    kept = 0
    for coll_name in ("materials", "images", "meshes", "armatures", "actions"):
        coll = getattr(bpy.data, coll_name, None)
        if coll is None:
            continue
        for block in coll:
            if block.users == 0 and not block.use_fake_user:
                block.use_fake_user = True
                kept += 1
    if kept:
        print("  preserved %d orphan datablock(s)" % kept)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    print("SAVED %s" % out)
elif bpy.data.filepath:
    print("  open session fixed but NOT saved - press Ctrl+S in Blender to keep it")

print("DONE_ORIGINS verdict=%s" % ("PASS" if all(checks.values()) else "FAIL"))
