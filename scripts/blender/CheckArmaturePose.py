"""Is the armature POSED in uma_work.blend?

If the rig carries a pose (pose mode transforms) at export time, the FBX writes the bones where the POSE puts
them while the mesh stays in its REST shape. Unity then computes bindposes from posed bones against a rest
mesh, which collapses the mesh -- exactly what the pipeline produced when AlignBindPoses was skipped.

Compares every bone's REST head (bone.head_local) with its POSED head (pose bone matrix), in armature space.
"""

import bpy
from mathutils import Vector

WORK = r"A:\Zombera\artifacts\uma-export\uma_work.blend"
ARMATURE_NAME = "Hips"

bpy.ops.wm.open_mainfile(filepath=WORK)
armature = bpy.data.objects[ARMATURE_NAME]

print("armature='%s' bones=%d" % (armature.name, len(armature.data.bones)))
print("object loc=%s scale=%s" % (tuple(round(v, 4) for v in armature.matrix_world.translation),
                                  tuple(round(v, 4) for v in armature.matrix_world.to_scale())))

worst = 0.0
worst_name = ""
moved = 0

for bone in armature.data.bones:
    pose_bone = armature.pose.bones.get(bone.name)
    if pose_bone is None:
        continue
    # bone.head_local is the REST head in armature space; pose_bone.head is where the pose puts it.
    delta = (pose_bone.head - bone.head_local).length
    if delta > 1e-4:
        moved += 1
    if delta > worst:
        worst = delta
        worst_name = bone.name

print("bones whose POSED head differs from their REST head by > 0.0001: %d / %d" % (moved, len(armature.data.bones)))
print("worst pose offset: %.6f on '%s'" % (worst, worst_name))

# Also report the arm bones specifically, since the sleeves are what deform wrongly.
for name in ["LeftArm", "LeftArmAdjust", "RightArm", "RightArmAdjust", "LeftShoulder", "Spine1", "Hips"]:
    bone = armature.data.bones.get(name)
    pose_bone = armature.pose.bones.get(name)
    if bone is None or pose_bone is None:
        print("  %-18s MISSING" % name)
        continue
    print("  %-18s rest=%s  posed=%s  delta=%.6f"
          % (name,
             tuple(round(v, 4) for v in bone.head_local),
             tuple(round(v, 4) for v in pose_bone.head),
             (pose_bone.head - bone.head_local).length))

print("DONE")
