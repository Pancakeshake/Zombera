"""Compare a rig's REST arm direction against its POSED one, to see if clearing the pose gives a T-pose.

WHY THIS IS THE QUESTION THAT MATTERS. UMA applies DNA by ROTATING BONES, so a generated avatar arrives
posed away from its bind while the mesh keeps its bindposes - and the documented authoring reference is the
canonical T-pose body. If the REST pose is a T-pose, then clearing the pose bones puts the body into that
reference and a T-posed garment needs no deformation at all. If the REST pose is already an A-pose, clearing
the pose changes nothing and the garment has to be posed instead.

Measuring only the POSED state cannot tell those apart, which is why both are reported here. The angle is
taken from the shoulder to the elbow, below horizontal.

Usage:
    blender --background --factory-startup --python probe_rest_arm_pose.py -- <file.blend> [--rig Hips]
"""
import argparse
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="probe_rest_arm_pose")
p.add_argument("file")
p.add_argument("--rig", default="Hips")
p.add_argument("--shoulder", default="ArmAdjust")
p.add_argument("--elbow", default="ForeArmAdjust")
opts = p.parse_args(args)

bpy.ops.wm.open_mainfile(filepath=opts.file)
rig = bpy.data.objects.get(opts.rig)
if rig is None or rig.type != "ARMATURE":
    raise SystemExit("no armature %r" % opts.rig)

M = rig.matrix_world
print("RESTPOSE file=%s rig=%r bones=%d" % (opts.file, rig.name, len(rig.data.bones)))

for side in ("Left", "Right"):
    sname = "%s%s" % (side, opts.shoulder)
    ename = "%s%s" % (side, opts.elbow)
    sb, eb = rig.data.bones.get(sname), rig.data.bones.get(ename)
    if sb is None or eb is None:
        print("RESTPOSE %s: missing %r / %r" % (side, sname, ename))
        continue

    # REST: bone_local is armature space, unaffected by any pose.
    rest_dir = (M.to_3x3() @ (eb.head_local - sb.head_local)).normalized()
    rest_deg = math.degrees(math.asin(max(-1.0, min(1.0, -rest_dir.z))))

    # POSED: where the pose bones actually put them.
    psb, peb = rig.pose.bones.get(sname), rig.pose.bones.get(ename)
    posed_deg = None
    if psb is not None and peb is not None:
        posed_dir = (M.to_3x3() @ (peb.head - psb.head)).normalized()
        posed_deg = math.degrees(math.asin(max(-1.0, min(1.0, -posed_dir.z))))

    print("RESTPOSE %-5s REST  shoulder->elbow=(%+.3f, %+.3f, %+.3f)  %+6.2f deg below horizontal"
          % (side, rest_dir.x, rest_dir.y, rest_dir.z, rest_deg))
    if posed_deg is not None:
        print("RESTPOSE %-5s POSED shoulder->elbow=(%+.3f, %+.3f, %+.3f)  %+6.2f deg below horizontal"
              % (side, posed_dir.x, posed_dir.y, posed_dir.z, posed_deg))

moved = 0
for b in rig.data.bones:
    pb = rig.pose.bones.get(b.name)
    if pb is not None and (pb.head - b.head_local).length > 1e-4:
        moved += 1
print("RESTPOSE bones posed away from rest: %d / %d" % (moved, len(rig.data.bones)))

# Does any object carry an action that would re-pose it on frame change?
for o in bpy.data.objects:
    if o.animation_data and o.animation_data.action:
        print("RESTPOSE %r carries action %r" % (o.name, o.animation_data.action.name))
print("DONE_RESTPOSE")
