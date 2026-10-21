"""Dump the rig's root structure, because whether a bone named 'Hips' exists decides the wrapper synthesis.

The garment exporter inherited from earlier work assumes the armature's root bones are LowerBack /
LeftUpLeg / RightUpLeg and that 'Hips' is NOT yet a bone - it synthesises Hips, then Root, Global,
Position and a race root above it, and reparents those three under the new Hips. If this rig already HAS a
Hips bone, running that synthesis would create a second one and quietly reparent the real skeleton to a
placeholder sitting at the pelvis. So read the truth rather than inheriting the assumption.
"""

import bpy

LIGHT = r"A:\Zombera\artifacts\uma-export\garment_light.blend"

bpy.ops.wm.open_mainfile(filepath=LIGHT)
armature = bpy.data.objects["Hips"]
bones = armature.data.bones

print("armature object: %s   bones=%d" % (armature.name, len(bones)))
print("armature parent: %s" % (armature.parent.name if armature.parent else "(none)"))
print("armature matrix_world scale: %s" % (tuple(round(v, 6) for v in armature.matrix_world.to_scale()),))
print("location: %s" % (tuple(round(v, 6) for v in armature.matrix_world.translation),))
print("")

roots = [b for b in bones if b.parent is None]
print("ROOT BONES (%d):" % len(roots))
for bone in roots:
    print("  %-24s children=%d  head=%s"
          % (bone.name, len(bone.children), tuple(round(v, 4) for v in bone.head_local)))

print("")
print("LOOKUP:")
for name in ["Hips", "Root", "Global", "Position", "Uma_HumanMale", "UMA_Male_Rig",
             "LowerBack", "Spine", "Spine1", "Neck", "Head",
             "LeftShoulder", "LeftArm", "LeftUpLeg", "RightUpLeg",
             "LowerBackAdjust", "HeadAdjust"]:
    bone = bones.get(name)
    if bone is None:
        print("  %-20s ABSENT" % name)
    else:
        parent = bone.parent.name if bone.parent else "(root)"
        print("  %-20s present  parent=%-20s children=%-3d deform=%s"
              % (name, parent, len(bone.children), bone.use_deform))

print("")
print("first 25 bone names in hierarchy order:")
for i, bone in enumerate(bones):
    if i >= 25:
        break
    parent = bone.parent.name if bone.parent else "(root)"
    print("  %-24s <- %s" % (bone.name, parent))
print("PROBE_DONE")
