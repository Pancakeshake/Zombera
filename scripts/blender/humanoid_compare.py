"""Compare an ARP-generated skeleton against the model's existing Humanoid skeleton.

WHY. Unity's Humanoid system retargets animations through an Avatar, so a character does NOT need its own
copy of every clip - which raises the question of whether re-rigging is needed at all. But Humanoid
retargeting still requires a VALID skeleton: the Avatar is built from bone positions, and an armature
whose limbs are geometrically wrong cannot produce a usable one.

This prints both skeletons' limb positions in the same world space so they can be compared bone for bone.
The reference is the original FBX import, which Unity already accepts as Humanoid.

Usage: blender -b --factory-startup --python humanoid_compare.py -- <arp_rigged.blend> <reference.fbx>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <arp_rigged.blend> <reference.fbx>")
ARP_BLEND, REF_FBX = args[0], args[1]

# Bones that decide whether a Humanoid Avatar is valid: the limb chains must sit on the limbs.
CORE = {
    "Hips": "root.x", "Spine": "spine_01.x", "Head": "head.x",
    "LeftShoulder": "shoulder.l", "LeftArm": "arm.l", "LeftForeArm": "forearm.l", "LeftHand": "hand.l",
    "RightShoulder": "shoulder.r", "RightArm": "arm.r", "RightForeArm": "forearm.r", "RightHand": "hand.r",
    "LeftUpLeg": "thigh.l", "LeftLeg": "leg.l", "LeftFoot": "foot.l", "LeftToeBase": "toes_01.l",
    "RightUpLeg": "thigh.r", "RightLeg": "leg.r", "RightFoot": "foot.r", "RightToeBase": "toes_01.r",
}


def report(arm, label, pairs):
    mw = arm.matrix_world
    print("=" * 78)
    print("%s  %r  bones=%d" % (label, arm.name, len(arm.data.bones)))
    print("%-16s %-30s %s" % ("unity-bone", "world head", "arp bone"))
    for unity_name, arp_name in pairs.items():
        ub = arm.data.bones.get(unity_name)
        if ub is None:
            continue
        h = mw @ ub.head_local
        t = mw @ ub.tail_local
        print("   %-16s (%7.3f,%7.3f,%7.3f) len=%.3f   -> %s"
              % (unity_name, h.x, h.y, h.z, (t - h).length, arp_name))


# ---- reference: the original import Unity accepts
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=REF_FBX)
ref = next(o for o in bpy.data.objects if o.type == "ARMATURE")
REF = {
    "Hips": "Hips", "Spine": "Spine", "Head": "Head",
    "LeftShoulder": "LeftShoulder", "LeftArm": "LeftArm", "LeftForeArm": "LeftForeArm",
    "LeftHand": "LeftHand",
    "LeftUpLeg": "LeftUpLeg", "LeftLeg": "LeftLeg", "LeftFoot": "LeftFoot",
    "LeftToeBase": "LeftToeBase",
}
report(ref, "REFERENCE (already Humanoid in Unity)", REF)

# ---- the ARP rig
bpy.ops.wm.open_mainfile(filepath=ARP_BLEND)
arp = next(o for o in bpy.data.objects if o.type == "ARMATURE")
report(arp, "ARP RIG", CORE)

print("DONE_HUMANOID_COMPARE")
