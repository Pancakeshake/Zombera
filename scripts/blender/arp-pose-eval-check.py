"""Control experiment: does a pose set here actually reach the evaluated depsgraph?

WHY. The ARP probe measured all five single-bone tests at byte-identical results (62 verts, worst
0.1499). Either the rig truly ignores those bones, or the pose is not reaching the depsgraph at all -
and those need opposite fixes. This settles it without touching the rig:

  1. pose a bone and read its EVALUATED pose matrix back out of the depsgraph (if this does not change,
     posing does not evaluate here and every deformation measurement in this mode is meaningless);
  2. same, for a bone with use_deform=True;
  3. evaluate the mesh with the armature modifier DISABLED, and compare against rest - this is the
     control for "is the 0.1499 rest deviation even coming from the armature modifier".

Usage: blender --background --factory-startup --python arp-pose-eval-check.py -- <blend> <mesh> <rig>
"""
import math
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]


def pts():
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def clear():
    for pb in rig.pose.bones:
        pb.matrix_basis.identity()
    bpy.context.view_layer.update()


def maxdiff(a, b):
    return max((p - q).length for p, q in zip(a, b))


def evaluated_bone_matrix(name):
    """The bone's matrix as the DEPSGRAPH sees it - not as the pose bone reports it."""
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = rig.evaluated_get(deps)
    pb = ev.pose.bones.get(name)
    return pb.matrix.copy() if pb else None


# Which bones are deform bones at all? The arm probe used `arm.l`, which is NOT one - ARP puts the
# deformation on arm_stretch/arm_twist instead, so that test could never have moved anything.
deform = [b.name for b in rig.data.bones if b.use_deform]
print("CTL deform_bones=%d" % len(deform))
print("CTL arm.l deform=%s" % rig.data.bones["arm.l"].use_deform)
for probe in ("spine_02.x", "thigh.l", "thigh_stretch.l", "arm_stretch.l", "root.x"):
    b = rig.data.bones.get(probe)
    print("CTL %-16s exists=%-5s deform=%s" % (probe, b is not None,
                                               b.use_deform if b else "-"))

# ---- 1. does posing reach the depsgraph?
clear()
rest = pts()
print("CTL rest_captured")

for name, deg in (("spine_02.x", 45.0), ("thigh_stretch.l", 45.0)):
    clear()
    before_m = evaluated_bone_matrix(name)
    pb = rig.pose.bones[name]
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (0.0, 0.0, math.radians(deg))
    after_m = evaluated_bone_matrix(name)
    moved_bone = maxdiff([before_m.to_translation()], [after_m.to_translation()])
    after = pts()
    print("CTL %-16s rot=%.0fdeg  bone_translation_delta=%.6f  mesh_max_delta=%.6f  verts_moved=%d"
          % (name, deg, moved_bone, maxdiff(rest, after),
             sum(1 for p, q in zip(rest, after) if (p - q).length > 0.005)))

# ---- 3. is the rest deviation even coming from the armature modifier?
clear()
mod = next(m for m in obj.modifiers if m.type == "ARMATURE")
mod.show_viewport = False
nomod = pts()
mod.show_viewport = True
print("CTL armature_modifier_off: max_delta_vs_rest=%.6f" % maxdiff(rest, nomod))

# Which vertices does the armature modifier displace at rest, and what are they weighted to?
clear()
d = pts()
worst = sorted(range(len(d)), key=lambda i: (d[i] - rest[i]).length, reverse=True)[:5]
for i in worst:
    v = obj.data.vertices[i]
    gs = [(obj.vertex_groups[g.group].name, round(g.weight, 3)) for g in v.groups if g.weight > 1e-6]
    print("CTL vert %4d dev=%.5f rest=%s groups=%s"
          % (i, (d[i] - rest[i]).length, tuple(round(c, 3) for c in rest[i]), gs))

print("DONE_CTL")
