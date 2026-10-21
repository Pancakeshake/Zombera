"""Definitive diagnostic for the ARP-bound mesh: what is the stack, and why does posing do nothing?

Three questions, because the earlier probes could not separate them:
  1. What is on the object besides the armature modifier? (disabling the armature modifier did NOT
     remove the 0.1499 rest deviation, so something else is responsible for it)
  2. Does assigning a pose rotation actually change the pose bone - and the evaluated bone?
  3. Do shape keys exist on the data? (a non-zero active shape key displaces `to_mesh()` output while
     leaving `obj.data.vertices` at the basis, which fakes a constant, modifier-independent offset)

Usage: blender --background --factory-startup --python arp-stack-audit.py -- <blend> <mesh> <rig>
"""
import math
import sys

import bpy
from mathutils import Matrix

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
        return [v.co.copy() for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def maxdiff(a, b):
    return max((p - q).length for p, q in zip(a, b))


print("AUD obj type=%s parent=%r" % (obj.type, obj.parent.name if obj.parent else None))
print("AUD modifiers (in order):")
for i, m in enumerate(obj.modifiers):
    extra = ""
    if m.type == "ARMATURE":
        extra = " obj=%s vgroups=%s env=%s" % (getattr(m.object, "name", None),
                                               m.use_vertex_groups, m.use_bone_envelopes)
    elif hasattr(m, "object"):
        extra = " obj=%s" % getattr(getattr(m, "object", None), "name", None)
    print("AUD   [%d] %-16s %-22s show=%s%s" % (i, m.type, m.name, m.show_viewport, extra))

print("AUD shape_keys=%s" % (len(obj.data.shape_keys.key_blocks) if obj.data.shape_keys else 0))
if obj.data.shape_keys:
    for kb in obj.data.shape_keys.key_blocks:
        print("AUD   key %-20s value=%.6f mute=%s" % (kb.name, kb.value, kb.mute))

# ---- rest vs evaluated, then with ONLY the armature modifier toggled
base = [obj.matrix_world @ v.co for v in obj.data.vertices]
mod = next((m for m in obj.modifiers if m.type == "ARMATURE"), None)
stacked = pts()
print("AUD max|evaluated - data.vertices| = %.6f  (full stack)" % maxdiff(base, stacked))
for m in obj.modifiers:
    m.show_viewport = False
print("AUD max|evaluated - data.vertices| = %.6f  (ALL modifiers off)" % maxdiff(base, pts()))
for m in obj.modifiers:
    m.show_viewport = True

# ---- does posing work at all?
pb = rig.pose.bones["spine_02.x"]
before_euler = tuple(round(v, 6) for v in pb.rotation_euler)
print("AUD spine_02.x rotation_mode=%s euler=%s" % (pb.rotation_mode, before_euler))
print("AUD spine_02.x rotation_euler path has driver=%s"
      % (rig.animation_data is not None and rig.animation_data.drivers.find(
          'pose.bones["spine_02.x"].rotation_euler') is not None))
print("AUD spine_02.x constraints=%s" % [(c.type, c.name) for c in pb.constraints])

pb.rotation_mode = "XYZ"
pb.rotation_euler = (0.0, 0.0, math.radians(45.0))
bpy.context.view_layer.update()
print("AUD after assign: euler=%s  matrix_basis rot=%.4f rad"
      % (tuple(round(v, 6) for v in pb.rotation_euler),
         pb.matrix_basis.to_quaternion().angle))
deps = bpy.context.evaluated_depsgraph_get()
evb = rig.evaluated_get(deps).pose.bones["spine_02.x"]
print("AUD evaluated pose bone rot=%.4f rad  loc=%s"
      % (evb.matrix.to_quaternion().angle,
         tuple(round(v, 5) for v in evb.matrix.to_translation())))

p_after = pts()
print("AUD mesh delta after posing spine_02.x 45deg = %.6f" % maxdiff(base, p_after))

# try a bigger, unmistakable pose and a location change as well
pb.location = (0.0, 0.25, 0.0)
bpy.context.view_layer.update()
print("AUD after adding loc 0.25: mesh delta = %.6f" % maxdiff(base, pts()))
pb.rotation_euler = (0.0, 0.0, 0.0)
pb.location = (0.0, 0.0, 0.0)

# ---- are there vertices weighted to spine_02.x at all?
w = [i for i, v in enumerate(obj.data.vertices)
     if any(obj.vertex_groups[g.group].name == "spine_02.x" and g.weight > 1e-6 for g in v.groups)]
print("AUD verts weighted to spine_02.x = %d %s" % (len(w), w[:10]))

# ---- does the ARMATURE modifier alone (nothing else) bind correctly?
for m in obj.modifiers:
    m.show_viewport = (m is mod)
print("AUD max|evaluated - data.vertices| = %.6f  (ONLY armature modifier)" % maxdiff(base, pts()))
for m in obj.modifiers:
    m.show_viewport = True

print("DONE_AUD")
