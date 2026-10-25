"""Raw mesh vs evaluated world bounds, and the rig's rest/pose matrices for the leg bones.

A garment whose RAW vertices sit on the feet but whose EVALUATED bounds sit at the hip is being moved by
the armature modifier, which means the mesh data and the rig's rest pose disagree - the finding recorded in
docs/zombie-retopo-pipeline.md #3.

Run:  blender -b <blend> --python AgentScripts\probe_build69_raw_vs_eval.py -- Male
"""
import sys

import bpy

argv = sys.argv
tag = (argv[argv.index("--") + 1] if "--" in argv else "Male")
body = {"Male": "UMA_Human_Male", "Female": "UMA_Human_Female"}[tag]
suffix = "_M" if tag == "Male" else "_F"
rig_name = "Hips" if tag == "Male" else "Hips_Female"
dg = bpy.context.evaluated_depsgraph_get()


def raw_bounds(obj):
    mw = obj.matrix_world
    pts = [mw @ v.co for v in obj.data.vertices]
    xs = [p.x for p in pts]
    zs = [p.z for p in pts]
    return (min(xs), max(xs)), (min(zs), max(zs))


def eval_bounds(obj):
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    xs = [p.x for p in pts]
    zs = [p.z for p in pts]
    return (min(xs), max(xs)), (min(zs), max(zs))


for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    if not (ob.type == "MESH" and (ob.name == body or (ob.name.startswith("Swat") and ob.name.endswith(suffix)))):
        continue
    (rx0, rx1), (rz0, rz1) = raw_bounds(ob)
    (ex0, ex1), (ez0, ez1) = eval_bounds(ob)
    print("CMP %-20s raw x %.3f..%.3f z %.3f..%.3f | eval x %.3f..%.3f z %.3f..%.3f | mods=%s"
          % (ob.name, rx0, rx1, rz0, rz1, ex0, ex1, ez0, ez1,
             ",".join(m.type for m in ob.modifiers) or "-"))

rig = bpy.data.objects[rig_name]
print("RIG %s matrix_world loc %s scale %s" % (rig.name, tuple(round(v, 4) for v in rig.matrix_world.translation),
                                                tuple(round(v, 4) for v in rig.matrix_world.to_scale())))
for bname in ("Hips", "LeftLeg", "LeftFoot", "Spine", "Head"):
    b = rig.data.bones.get(bname)
    pb = rig.pose.bones.get(bname)
    if not b:
        continue
    pose_delta = (pb.matrix @ b.matrix_local.inverted()).translation if pb else None
    print("BONE %-9s rest head %s | pose-bone head %s | pose*rest^-1 loc %s"
          % (bname, tuple(round(v, 3) for v in b.head_local),
             tuple(round(v, 3) for v in pb.matrix.translation) if pb else None,
             tuple(round(v, 3) for v in pose_delta) if pose_delta else None))
print("CMP_END")
