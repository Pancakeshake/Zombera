"""Diagnose the Unity-rest -> master-rest frame: print the joints the solve is fitting, not a summary.

Read-only. Prints, for the male rig: the object matrix before/after clearing its action, the master's
rest joint positions next to the Unity T-pose, the best proper rotation, and the ten worst joints so a
single bad correspondence cannot hide behind an RMS.

Usage:
    blender -b <master.blend> --python probe_uma_frame.py -- <data-dir>
"""
import itertools
import json
import os
import sys

import bpy
from mathutils import Matrix, Vector


def args():
    argv = sys.argv
    return argv[argv.index("--") + 1:] if "--" in argv else []


def proper_rotations():
    for perm in itertools.permutations(range(3)):
        for signs in itertools.product((1.0, -1.0), repeat=3):
            m = [[0.0, 0.0, 0.0] for _ in range(3)]
            for j in range(3):
                m[perm[j]][j] = signs[j]
            yield Matrix(m)


def main():
    data = args()[0] if args() else r"A:\Zombera\artifacts\anim\uma-loop"
    avatar = json.load(open(os.path.join(data, "avatar.json"), encoding="utf-8"))

    rig = bpy.data.objects.get("Hips")
    print("[probe] scene frame =", bpy.context.scene.frame_current)
    print("[probe] action      =", rig.animation_data.action.name if rig.animation_data
          and rig.animation_data.action else None)
    print("[probe] mw before   =", [round(v, 4) for v in rig.matrix_world.translation])
    if rig.animation_data:
        rig.animation_data.action = None
    bpy.context.view_layer.update()
    print("[probe] mw after    =", [round(v, 4) for v in rig.matrix_world.translation])

    keys = ["Hips", "LowerBack", "Spine", "Neck", "Head", "LeftArm", "LeftForeArm", "LeftHand",
            "RightHand", "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase"]

    pairs = []
    for name in keys:
        if name == "Hips":
            b = rig.matrix_world.translation.copy()
        else:
            pb = rig.pose.bones.get(name)
            if pb is None:
                print("[probe] MISSING bone", name)
                continue
            b = (rig.matrix_world @ pb.bone.matrix_local).translation.copy()
        u = Vector(avatar["rest"][name]["p"])
        pairs.append((name, u, b))
        print("[probe] %-12s unity=(%7.3f,%7.3f,%7.3f)  blender=(%7.3f,%7.3f,%7.3f)"
              % (name, u.x, u.y, u.z, b.x, b.y, b.z))

    us = [p[1] for p in pairs]
    bs = [p[2] for p in pairs]
    cu = sum(us, Vector()) / len(us)
    cb = sum(bs, Vector()) / len(bs)

    best = None
    for rot in proper_rotations():
        err = sum(((rot @ (u - cu) + cb) - b).length_squared for u, b in zip(us, bs)) / len(us)
        if best is None or err < best[0]:
            best = (err, rot)
    err, rot = best
    print("[probe] best rot    =", [[round(rot[i][j], 1) for j in range(3)] for i in range(3)])
    print("[probe] rms         = %.4f m" % (err ** 0.5))
    t = cb - rot @ cu
    print("[probe] translation = (%.4f, %.4f, %.4f)" % (t.x, t.y, t.z))

    worst = []
    for name, u, b in pairs:
        d = ((rot @ u + t) - b).length
        worst.append((d, name))
    worst.sort(reverse=True)
    for d, name in worst[:6]:
        print("[probe]   joint %-12s residual=%.4f m" % (name, d))

    # Arm span tells us whether the master's rest is really a T-pose.
    lh = rig.pose.bones.get("LeftHand")
    rh = rig.pose.bones.get("RightHand")
    if lh and rh:
        a = (rig.matrix_world @ lh.bone.matrix_local).translation
        c = (rig.matrix_world @ rh.bone.matrix_local).translation
        print("[probe] master arm span = %.3f m" % (a - c).length)
    print("[probe] unity  arm span = %.3f m"
          % (Vector(avatar["rest"]["LeftHand"]["p"]) - Vector(avatar["rest"]["RightHand"]["p"])).length)
    print("[probe] DONE_PROBE")


main()
