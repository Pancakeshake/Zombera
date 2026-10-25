"""Evaluated world bounds of the fitted garments, so a render can be checked against numbers.

Run:  blender -b <blend> --python AgentScripts\probe_build69_bounds.py -- Male
"""
import sys

import bpy

argv = sys.argv
tag = (argv[argv.index("--") + 1] if "--" in argv else "Male")

body = {"Male": "UMA_Human_Male", "Female": "UMA_Human_Female"}[tag]
suffix = "_M" if tag == "Male" else "_F"
dg = bpy.context.evaluated_depsgraph_get()


def bounds(obj):
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    ev.to_mesh_clear()
    if not pts:
        return None
    xs = [p.x for p in pts]
    ys = [p.y for p in pts]
    zs = [p.z for p in pts]
    return (min(xs), max(xs)), (min(ys), max(ys)), (min(zs), max(zs)), len(pts)


for ob in sorted(bpy.data.objects, key=lambda o: o.name):
    name = ob.name
    if not (name == body or (name.startswith("Swat") and name.endswith(suffix))):
        continue
    if ob.type != "MESH":
        continue
    b = bounds(ob)
    if b is None:
        print("BOUNDS %-20s EMPTY" % name)
        continue
    (x0, x1), (y0, y1), (z0, z1), n = b
    print("BOUNDS %-20s verts=%-5d x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f   (z span %.3f)"
          % (name, n, x0, x1, y0, y1, z0, z1, z1 - z0))

rig = bpy.data.objects.get("Hips" if tag == "Male" else "Hips_Female")
if rig:
    for bname in ("Hips", "LeftFoot", "RightFoot", "Head", "Spine"):
        b = rig.data.bones.get(bname)
        if b:
            print("BONE   %-10s head %s  tail %s" % (bname, tuple(round(v, 3) for v in b.head_local),
                                                     tuple(round(v, 3) for v in b.tail_local)))
    for pb in rig.pose.bones:
        if pb.name in ("Hips", "LeftFoot", "RightFoot", "LeftLeg", "RightLeg"):
            print("POSE   %-10s matrix_basis_loc %s" % (pb.name,
                                                        tuple(round(v, 3) for v in pb.matrix_basis.translation)))
print("BOUNDS_END")
