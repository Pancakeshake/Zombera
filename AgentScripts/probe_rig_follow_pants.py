"""Does the fitted trouser object actually deform with the rig in the SAVED blend?

The fit's own pose test reported `moves 0.0000 m when - turns 30 deg` for both bodies. This repeats that
test outside the fit, on the file it saved: same armature, same bone, same evaluated-points method. If it
moves here, the failure was a depsgraph/evaluation artefact inside the run; if it does not, the weights or
the modifier really are wrong and the garment would not animate.

    blender --background <fitted.blend> --python AgentScripts/probe_rig_follow_pants.py
"""
import math
import sys

import bpy

OBJECT = "Swat Pants_M"
RIG = "Hips"
BONES = ("LeftUpLeg", "LeftArm", "LowerBack", "Head")


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    data = ev.to_mesh()
    mw = obj.matrix_world
    points = [mw @ v.co for v in data.vertices]
    ev.to_mesh_clear()
    return points


def main():
    obj = bpy.data.objects[OBJECT]
    rig = bpy.data.objects[RIG]
    print("modifiers=%s parent=%s" % ([m.type for m in obj.modifiers],
                                      obj.parent.name if obj.parent else None))
    for modifier in obj.modifiers:
        if modifier.type == "ARMATURE":
            print("armature modifier object = %s" % getattr(modifier.object, "name", None))
    groups = [g.name for g in obj.vertex_groups]
    print("vertex groups = %d %s" % (len(groups), groups))
    # How much weight does a mid-thigh vertex carry, and to which bone?
    sample = min(len(obj.data.vertices) // 3, len(obj.data.vertices) - 1)
    vertex = obj.data.vertices[sample]
    print("sample vertex %d weights = %s" % (sample, [(obj.vertex_groups[g.group].name, round(g.weight, 3))
                                                      for g in vertex.groups]))

    rest = evaluated(obj)
    body = bpy.data.objects["UMA_Human_Male"]
    body_rest = evaluated(body)
    for name in BONES:
        bone = rig.pose.bones.get(name)
        if bone is None:
            print("%-12s NOT IN RIG" % name)
            continue
        snap = [(pb, pb.rotation_mode, pb.rotation_euler.copy()) for pb in rig.pose.bones]
        for pb in rig.pose.bones:
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (0.0, 0.0, 0.0)
        bone.rotation_mode = "XYZ"
        bone.rotation_euler = (math.radians(30.0), 0.0, 0.0)
        bpy.context.view_layer.update()
        moved = max((a - b).length for a, b in zip(evaluated(obj), rest))
        body_moved = max((a - b).length for a, b in zip(evaluated(body), body_rest))
        for pb, mode, euler in snap:
            pb.rotation_mode = mode
            pb.rotation_euler = euler
        bpy.context.view_layer.update()
        print("%-12s garment moves %.4f m   body moves %.4f m" % (name, moved, body_moved))


main()
