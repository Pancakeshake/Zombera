"""Compare where the helmet and rig actually are in several case blends.

    blender -b --factory-startup --python AgentScripts/helmet/compare_case_frames.py -- <blend> [<blend> ...]

Written because the "shipped vs re-bake" comparison figure came out with the shipped column visibly
larger than the other two. Two renders that are not the same camera cannot be compared by subtraction, so
this prints the rig origin, the helmet's world matrix and its evaluated bounding box, and the body's, for
each file - a number says whether the framing moved and which object moved it.
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
paths = argv[argv.index("--") + 1:] if "--" in argv else []

for path in paths:
    bpy.ops.wm.open_mainfile(filepath=path)
    print("==== %s" % path)
    for name in ("Hips", "Swat Helmet_M", "UMA_Human_Male"):
        obj = bpy.data.objects.get(name)
        if obj is None:
            print("  %-16s MISSING" % name)
            continue
        deps = bpy.context.evaluated_depsgraph_get()
        ev = obj.evaluated_get(deps)
        corners = [obj.matrix_world @ Vector(c) for c in ev.bound_box]
        lo = Vector((min(c.x for c in corners), min(c.y for c in corners), min(c.z for c in corners)))
        hi = Vector((max(c.x for c in corners), max(c.y for c in corners), max(c.z for c in corners)))
        t = obj.matrix_world.to_translation()
        s = obj.matrix_world.to_scale()
        print("  %-16s parent=%-12s loc=(%.4f, %.4f, %.4f) scale=(%.4f, %.4f, %.4f)"
              % (name, obj.parent.name if obj.parent else "-", t.x, t.y, t.z, s.x, s.y, s.z))
        print("  %-16s world bbox lo=(%.4f, %.4f, %.4f) hi=(%.4f, %.4f, %.4f) size=(%.4f, %.4f, %.4f)"
              % ("", lo.x, lo.y, lo.z, hi.x, hi.y, hi.z, hi.x - lo.x, hi.y - lo.y, hi.z - lo.z))
    pose = bpy.data.objects["Hips"].pose.bones["Head"] if "Hips" in bpy.data.objects else None
    if pose is not None:
        print("  Head pose matrix_basis translation=(%.5f, %.5f, %.5f) rot=(%.5f, %.5f, %.5f)"
              % (pose.matrix_basis.to_translation().x, pose.matrix_basis.to_translation().y,
                 pose.matrix_basis.to_translation().z, pose.matrix_basis.to_euler().x,
                 pose.matrix_basis.to_euler().y, pose.matrix_basis.to_euler().z))
print("DONE_FRAMES")
