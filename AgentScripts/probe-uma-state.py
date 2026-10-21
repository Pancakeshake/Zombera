"""Measure the state of the UMA character in the master: orientation, pose, and the weight situation.

WHY A DEDICATED PROBE. "Make the rig upright" and "optimise the weights" are both claims that need a
number before and after, and the master's UMA set has already been reported as correct once (the merge
verified 1.993 m, z_min 0.014, mesh and rig both at scale 0.0100) - so the orientation complaint must be
something the merge never tested. What the merge did NOT check:

  * WHICH WAY THE CHARACTER FACES. Height and floor contact say nothing about yaw, and a body rotated 180
    degrees about Z is exactly as tall and exactly as grounded.
  * WHETHER THE RIG IS POSED. UMA applies DNA by rotating bones, and a posed skeleton carrying T-pose
    bindposes is self-inconsistent (docs/uma-clothing-pipeline.md, trap 6).
  * HOW MANY BONES EACH VERTEX ACTUALLY USES. UMA bodies carry 100+ vertex groups; a game engine skins a
    handful. "Optimised" only means something against the current distribution.
  * WHETHER A GARMENT'S WEIGHTS AGREE WITH THE BODY'S. A garment whose groups name bones the body does not
    use binds to the wrong places while still reporting "fully weighted".

Orientation is reported from the SKELETON, not the object's rotation, because the object transform and the
bone data can disagree - and it is the bone data that skins the mesh.

Usage:
    blender --background --factory-startup --python probe-uma-state.py -- <file.blend> [--rig NAME]
        [--meshes A,B,C]
"""
import argparse
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="probe-uma-state")
p.add_argument("file")
p.add_argument("--rig", default="Hips")
p.add_argument("--meshes", default="UMA_Human_Male,Shirt_Fix")
opts = p.parse_args(args)

bpy.ops.wm.open_mainfile(filepath=opts.file)
print("UMA file=%s" % opts.file)

rig = bpy.data.objects.get(opts.rig)
if rig is None or rig.type != "ARMATURE":
    raise SystemExit("no armature named %r" % opts.rig)

loc, rot, scale = rig.matrix_world.decompose()
print("UMA --- rig object %r ---" % rig.name)
print("UMA   world loc=(%.4f, %.4f, %.4f)  scale=(%.4f, %.4f, %.4f)"
      % (loc.x, loc.y, loc.z, scale.x, scale.y, scale.z))
print("UMA   world euler (deg) = (%.3f, %.3f, %.3f)"
      % tuple(round(v * 57.2957795, 3) for v in rot.to_euler()))
print("UMA   bones=%d  data.bones=%d" % (len(rig.pose.bones), len(rig.data.bones)))

roots = [b.name for b in rig.data.bones if b.parent is None]
print("UMA   root bones (%d): %s" % (len(roots), roots))
print("UMA   has a bone named 'Hips': %s" % ("Hips" in rig.data.bones))

# --- pose vs rest. UMA rotates bones to apply DNA, so a posed skeleton carrying T-pose bindposes is the
# self-inconsistent state that imports distorted.
worst = 0.0
worst_name = ""
moved = 0
for bone in rig.data.bones:
    pb = rig.pose.bones.get(bone.name)
    if pb is None:
        continue
    d = (pb.head - bone.head_local).length
    if d > 1e-4:
        moved += 1
    if d > worst:
        worst, worst_name = d, bone.name
print("UMA   POSED bones (head differs from rest by >0.0001): %d / %d   worst=%.6f on %r"
      % (moved, len(rig.data.bones), worst, worst_name))

# --- orientation from the SKELETON, in WORLD space. Bones, not the object transform, are what skin.
def bone_world(name):
    b = rig.data.bones.get(name)
    if b is None:
        return None
    return rig.matrix_world @ b.head_local


head = bone_world("Head")
for candidate in ("Head", "Neck", "Spine1", "Spine", "LowerBack"):
    if head is None:
        head = bone_world(candidate)
feet = [bone_world(n) for n in ("LeftFoot", "RightFoot", "LeftToeBase", "RightToeBase")]
feet = [f for f in feet if f is not None]

print("UMA --- skeleton orientation (world space) ---")
if head is not None and feet:
    lo = min(f.z for f in feet)
    print("UMA   head (world) = (%.4f, %.4f, %.4f)" % (head.x, head.y, head.z))
    print("UMA   foot z (world) = %.4f   ->  head is %s the feet"
          % (lo, "ABOVE" if head.z > lo else "BELOW"))
    print("UMA   stature = %.4f" % (head.z - lo))
else:
    print("UMA   could not resolve head/feet bones")

# Yaw: the lateral axis of the hips tells us which way the body is turned. If the skeleton is properly
# Z-up and facing -Y (Unity/Blender convention), LeftUpLeg - RightUpLeg lies along X.
lu, ru = bone_world("LeftUpLeg"), bone_world("RightUpLeg")
if lu is not None and ru is not None:
    lateral = lu - ru
    print("UMA   LeftUpLeg - RightUpLeg = (%.4f, %.4f, %.4f)  |lateral|=%.4f" % (*lateral, lateral.length))
    print("UMA   -> the skeleton's left-right axis is dominantly %s"
          % max("XYZ", key=lambda a: abs(getattr(lateral, a.lower()))))
    print("UMA   -> torso is upright (%s) / turned about Z" % ("yes" if abs(lateral.z) < 0.1 * max(lateral.length, 1e-9) else "NO"))

# Nose direction: the toe sits forward of the ankle, so that offset is a yaw indicator that does not
# depend on the arms.
for side in ("Left", "Right"):
    ankle = bone_world("%sFoot" % side)
    toe = bone_world("%sToeBase" % side)
    if ankle is not None and toe is not None:
        d = toe - ankle
        print("UMA   %sToeBase - %sFoot = (%.4f, %.4f, %.4f)  -> facing %s"
              % (side, side, d.x, d.y, d.z,
                 "forward" if abs(d.z) < 0.5 * max(d.length, 1e-9) else "unexpectedly vertical"))

# --- per-mesh weights
for name in [n for n in opts.meshes.split(",") if n]:
    obj = bpy.data.objects.get(name)
    print("UMA --- mesh %r ---" % name)
    if obj is None or obj.type != "MESH":
        print("UMA   MISSING")
        continue

    me = obj.data
    print("UMA   verts=%d polys=%d uv=%s parent=%s"
          % (len(me.vertices), len(me.polygons), [u.name for u in me.uv_layers],
             obj.parent.name if obj.parent else None))
    for m in obj.modifiers:
        if m.type == "ARMATURE":
            print("UMA   armature modifier -> %r" % (m.object.name if m.object else None))
    oloc, orot, oscale = obj.matrix_world.decompose()
    print("UMA   world loc=(%.4f, %.4f, %.4f) scale=(%.4f, %.4f, %.4f)"
          % (oloc.x, oloc.y, oloc.z, oscale.x, oscale.y, oscale.z))

    ws = [obj.matrix_world @ v.co for v in me.vertices]
    lo = Vector((min(c.x for c in ws), min(c.y for c in ws), min(c.z for c in ws)))
    hi = Vector((max(c.x for c in ws), max(c.y for c in ws), max(c.z for c in ws)))
    print("UMA   world bounds size=(%.4f, %.4f, %.4f)  z %.4f..%.4f" % (hi.x - lo.x, hi.y - lo.y, hi.z - lo.z, lo.z, hi.z))

    bone_names = {b.name for b in rig.data.bones}
    groups = {g.index: g.name for g in obj.vertex_groups}
    dangling = sorted({n for n in groups.values() if n not in bone_names})
    print("UMA   vertex groups=%d   naming a bone that does NOT exist: %d %s"
          % (len(groups), len(dangling), dangling[:8]))

    unweighted = 0
    hist = {}
    tiny = 0
    for v in me.vertices:
        live = [g for g in v.groups if g.weight > 1e-6]
        if not live:
            unweighted += 1
            continue
        hist[len(live)] = hist.get(len(live), 0) + 1
        if len(live) > 4:
            tiny += 1
    total = len(me.vertices)
    print("UMA   unweighted verts: %d / %d" % (unweighted, total))
    print("UMA   influences per vertex (all groups with weight>0): %s"
          % ", ".join("%d->%d" % (k, hist[k]) for k in sorted(hist)))
    over4 = sum(n for k, n in hist.items() if k > 4)
    print("UMA   verts using MORE THAN 4 influences: %d (%.1f%%)   max=%d"
          % (over4, 100.0 * over4 / max(1, total - unweighted), max(hist) if hist else 0))

    # Weight below this is numerically irrelevant but still costs a skinning slot in an engine that
    # normalises to a fixed budget.
    below = 0
    for v in me.vertices:
        below += sum(1 for g in v.groups if 1e-6 < g.weight < 0.01)
    print("UMA   group entries with weight in (0, 0.01): %d" % below)

print("DONE_UMA")
