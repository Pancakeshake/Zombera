"""Compare the SOURCE bone rest orientations with the master's, after the frame rotation.

Decides whether "set each bone's world rotation" is a legal retarget here. It is only legal if the two
rigs' bone local axes agree - a 90-degree convention difference (Y-along-bone vs Z-along-bone) makes an
absolute-rotation transfer fold the skeleton, while a delta transfer survives it but carries the rest
posture. Prints the angle between the two rest orientations per bone.

Usage:
    blender -b <master.blend> --python probe_rest_axes.py -- <data-dir> [bone,bone]
"""
import json
import os
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector


def args():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


PROBE = ["Hips", "LowerBack", "Spine", "Spine1", "Neck", "Head", "LeftArm", "LeftForeArm",
         "LeftHand", "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase", "RightArm", "RightLeg"]


def main():
    argv = args()
    data = argv[0] if argv else r"A:\Zombera\artifacts\anim\uma-loop"
    avatar = json.load(open(os.path.join(data, "avatar.json"), encoding="utf-8"))

    rig = bpy.data.objects["Hips"]
    if rig.animation_data:
        rig.animation_data.action = None
    bpy.context.view_layer.update()

    # Frame rotation: measured by the builder as (-x, z, y). Recompute it here so the probe is honest.
    frame = Matrix(((-1.0, 0.0, 0.0), (0.0, 0.0, 1.0), (0.0, 1.0, 0.0)))

    print("[axes] bone              srcRestAngleVsMaster   srcBoneAxis(world)      masterBoneAxis(world)")
    for name in PROBE:
        pb = rig.pose.bones.get(name)
        if pb is None or name not in avatar["rest"]:
            continue
        uq = avatar["rest"][name]["q"]
        src_rot = frame @ Quaternion((uq[3], uq[0], uq[1], uq[2])).to_matrix() @ frame.transposed()
        mst = (rig.matrix_world @ pb.bone.matrix_local).to_quaternion().to_matrix()
        angle = src_rot.to_quaternion().rotation_difference(mst.to_quaternion()).angle
        # The bone's own +Y axis is the direction it points; compare those too.
        print("[axes] %-14s %8.1f deg          (%.2f,%.2f,%.2f)      (%.2f,%.2f,%.2f)"
              % (name, angle * 57.2958,
                 *(src_rot @ Vector((0, 1, 0))),
                 *(mst @ Vector((0, 1, 0)))))

    lh, rh = rig.pose.bones.get("LeftHand"), rig.pose.bones.get("RightHand")
    if lh and rh:
        a = (rig.matrix_world @ lh.bone.matrix_local).translation
        b = (rig.matrix_world @ rh.bone.matrix_local).translation
        print("[axes] master rest arm span = %.3f m" % (a - b).length)
    print("[axes] source rest arm span = %.3f m"
          % (Vector(avatar["rest"]["LeftHand"]["p"]) - Vector(avatar["rest"]["RightHand"]["p"])).length)
    print("[axes] DONE")


main()
