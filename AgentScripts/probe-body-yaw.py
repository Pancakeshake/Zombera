"""Report the YAW of the pelvis, the shoulders and the feet, so "it looks rotated" becomes an angle.

A character's facing is not one direction. The pelvis and the chest can disagree - a scanned or DNA-posed
body often carries a twist between them - and the feet can be splayed on top of that. Aligning a rig by the
FEET therefore aligns the feet, not the character, and leaves the chest pointing somewhere else.

Every angle here is the yaw of a body axis in the XY plane, in degrees, measured from world +X:
    pelvis    LeftUpLeg -> RightUpLeg            (the axis the pelvis squares to)
    shoulders Left/RightArmAdjust                (the axis the chest squares to)
    feet      ankle -> toe, per side             (where the feet point)
A correctly squared character has pelvis and shoulders agreeing, both 90 degrees from its facing.

Usage:
    blender --background --factory-startup --python probe_body_yaw.py -- <file.blend> Rig1[,Rig2...]
"""
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <file.blend> Rig1[,Rig2...]")

bpy.ops.wm.open_mainfile(filepath=args[0])
print("YAW file=%s" % args[0])


def yaw(v):
    """Angle of a horizontal vector from +X, in degrees."""
    return math.degrees(math.atan2(v.y, v.x))


def report(rig_name):
    rig = bpy.data.objects.get(rig_name)
    print("YAW --- %r ---" % rig_name)
    if rig is None or rig.type != "ARMATURE":
        print("YAW   MISSING or not an armature")
        return
    M = rig.matrix_world

    def b(name):
        bone = rig.data.bones.get(name)
        return None if bone is None else M @ bone.head_local

    pel = None
    for l, r in (("LeftUpLeg", "RightUpLeg"), ("LeftUpLegAdjust", "RightUpLegAdjust")):
        a, c = b(l), b(r)
        if a is not None and c is not None:
            pel = a - c
            break

    sho = None
    for l, r in (("LeftArmAdjust", "RightArmAdjust"), ("LeftArm", "RightArm"),
                 ("LeftShoulder", "RightShoulder")):
        a, c = b(l), b(r)
        if a is not None and c is not None:
            sho = a - c
            break

    if pel is not None:
        print("YAW   pelvis    axis=(%+.3f, %+.3f, %+.3f)  yaw %+7.2f deg" % (*pel, yaw(pel)))
    if sho is not None:
        print("YAW   shoulders axis=(%+.3f, %+.3f, %+.3f)  yaw %+7.2f deg" % (*sho, yaw(sho)))
    if pel is not None and sho is not None:
        twist = yaw(sho) - yaw(pel)
        while twist > 90:
            twist -= 180
        while twist < -90:
            twist += 180
        print("YAW   TWIST pelvis-vs-shoulders = %+.2f deg" % twist)

    for side in ("Left", "Right"):
        ankle, toe = b("%sFoot" % side), b("%sToeBase" % side)
        if ankle is not None and toe is not None:
            d = toe - ankle
            print("YAW   %-5s foot  dir=(%+.3f, %+.3f, %+.3f)  yaw %+7.2f deg"
                  % (side, d.x, d.y, d.z, yaw(d)))


for name in [n.strip() for n in args[1].split(",") if n.strip()]:
    report(name)
print("DONE_YAW")
