"""Diagnose why a posed armature is not deforming its mesh.

WHY. pose_arms_to_tpose.py reports the arm BONES at +19.70 deg below horizontal after posing, and re-reading
the saved file still reports 19.70 - so the pose IS stored. But baking the modifier stack changes nothing:
the isolated mesh's X span is 1.560 both before and after, where rotating the arms from 44.47 to 19.70 deg
should move the hands outward by roughly 13 cm. Bones moving without the mesh following means the BIND is
broken, not the pose.

This reports every link in that chain so the broken one is identifiable rather than guessed at.
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--obj NAME] [--rig NAME]")

path = args[0]
obj_name = args[args.index("--obj") + 1] if "--obj" in args else "UMA_Human_Male"
rig_name = args[args.index("--rig") + 1] if "--rig" in args else "Hips"

bpy.ops.wm.open_mainfile(filepath=path)
obj = bpy.data.objects.get(obj_name)
rig = bpy.data.objects.get(rig_name)

print("DIAG mesh=%s found=%s" % (obj_name, obj is not None))
print("DIAG armature=%s found=%s type=%s" % (rig_name, rig is not None, rig.type if rig else "-"))
if obj is None:
    raise SystemExit(1)

print("DIAG modifiers on mesh: %d" % len(obj.modifiers))
for m in obj.modifiers:
    print("DIAG   modifier %-18s type=%-14s object=%s show_viewport=%s show_render=%s"
          % (m.name, m.type,
             getattr(m, "object", None).name if getattr(m, "object", None) else "NONE",
             getattr(m, "show_viewport", "-"), getattr(m, "show_render", "-")))

print("DIAG vertex_groups=%d" % len(obj.vertex_groups))
if rig is not None:
    bone_names = {b.name for b in rig.pose.bones}
    groups = [g.name for g in obj.vertex_groups]
    matched = [g for g in groups if g in bone_names]
    print("DIAG bones=%d  groups_matching_a_bone=%d/%d" % (len(bone_names), len(matched), len(groups)))
    for b in ("LeftArmAdjust", "RightArmAdjust", "Spine1Adjust"):
        if b in bone_names:
            pb = rig.pose.bones[b]
            print("DIAG   bone %-18s matrix_basis identity=%s"
                  % (b, all(abs(pb.matrix_basis[i][j] - (1.0 if i == j else 0.0)) < 1e-6
                            for i in range(4) for j in range(4))))
    # Does ANY vertex actually carry an arm weight?
    for b in ("LeftArmAdjust", "RightArmAdjust"):
        gi = obj.vertex_groups[b].index if b in obj.vertex_groups else -1
        if gi < 0:
            continue
        n = sum(1 for v in obj.data.vertices
                for g in v.groups if g.group == gi and g.weight > 0.01)
        print("DIAG   verts weighted to %-18s %d" % (b, n))

print("DONE_DIAG")
