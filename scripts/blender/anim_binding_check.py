"""Report which armature each mesh is actually driven by, and which action each rig carries.

The render came back with the character floating and the dress shredded, which is the signature of the
mesh being driven by the WRONG armature or by a rig playing the source clip's numbers directly. This
prints the modifier -> armature links and every rig's current action so that is decided by measurement.

Usage: blender -b --factory-startup --python anim_binding_check.py -- <blend>
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
bpy.ops.wm.open_mainfile(filepath=args[0])

scn = bpy.context.scene
print("SCENE frame=%d range=%d..%d" % (scn.frame_current, scn.frame_start, scn.frame_end))

print("ARMATURES:")
for o in bpy.data.objects:
    if o.type != "ARMATURE":
        continue
    act = o.animation_data.action if o.animation_data else None
    print("  %-14r bones=%-4d action=%r" % (o.name, len(o.data.bones), act.name if act else None))

print("MESHES:")
for o in bpy.data.objects:
    if o.type != "MESH":
        continue
    arm_mods = [(m.object.name if m.object else None) for m in o.modifiers if m.type == "ARMATURE"]
    parent = o.parent.name if o.parent else None
    print("  %-16r verts=%-6d armature_mod=%s parent=%r groups=%d hide_render=%s"
          % (o.name, len(o.data.vertices), arm_mods, parent, len(o.vertex_groups), o.hide_render))

# For each rig, does its action actually vary, and does the bound mesh move?
for arm in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
    act = arm.animation_data.action if arm.animation_data else None
    if act is None:
        continue
    f0, f1 = int(act.frame_range[0]), int(act.frame_range[1])
    bound = [o for o in bpy.data.objects if o.type == "MESH" and
             any(m.type == "ARMATURE" and m.object == arm for m in o.modifiers)]
    print("RIG %r action=%r frames=%d..%d bound_meshes=%s"
          % (arm.name, act.name, f0, f1, [o.name for o in bound]))

    for mesh in bound:
        scn.frame_set(f0)
        deps = bpy.context.evaluated_depsgraph_get()
        ev = mesh.evaluated_get(deps)
        a = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
        scn.frame_set((f0 + f1) // 2)
        deps = bpy.context.evaluated_depsgraph_get()
        ev = mesh.evaluated_get(deps)
        b = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
        if len(a) == len(b):
            worst = max((y - x).length for x, y in zip(a, b))
            mean = sum((y - x).length for x, y in zip(a, b)) / len(a)
            print("   MESH %r displacement f%d->f%d max=%.4f mean=%.4f %s"
                  % (mesh.name, f0, (f0 + f1) // 2, worst, mean,
                     "DEFORMS" if worst > 0.005 else "STATIC"))

        # Height of the mesh across the clip: a floating character shows as Z never touching ~0.
        zs = []
        for f in range(f0, f1 + 1, 4):
            scn.frame_set(f)
            deps = bpy.context.evaluated_depsgraph_get()
            ev = mesh.evaluated_get(deps)
            pts = [ev.matrix_world @ v.co for v in ev.to_mesh().vertices]
            zs.append(min(p.z for p in pts))
        print("   MESH %r lowest Z across clip: min=%.4f max=%.4f"
              % (mesh.name, min(zs), max(zs)))

print("DONE_BINDING")
