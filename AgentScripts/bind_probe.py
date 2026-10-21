import bpy
from mathutils import Vector
bpy.ops.wm.open_mainfile(filepath=r"A:\Zombera\artifacts\pipeline\Zombie_rigged.blend")
t = bpy.data.objects["Nurse"]; a = bpy.data.objects["Armature"]
print("MESH  matrix_world identity? %s" % (t.matrix_world == t.matrix_world.Identity(4)))
print("  loc=%s scale=%s parent=%r parent_inverse=%s" % (tuple(round(v,4) for v in t.location),
      tuple(round(v,4) for v in t.scale), t.parent.name if t.parent else None,
      tuple(round(v,4) for v in t.matrix_parent_inverse.to_translation())))
m = next(x for x in t.modifiers if x.type=="ARMATURE")
print("MODIFIER object=%r use_vertex_groups=%s use_bone_envelopes=%s" % (m.object.name, m.use_vertex_groups, m.use_bone_envelopes))
print("ARMATURE matrix_world identity? %s loc=%s scale=%s" % (a.matrix_world == a.matrix_world.Identity(4),
      tuple(round(v,4) for v in a.location), tuple(round(v,4) for v in a.scale)))
print("  display_type=%s  pose_position=%s" % (a.data.display_type, a.data.pose_position))
# A bone's rest vs pose matrix: at rest they must be identical.
b = a.pose.bones["Hips"]
print("BONE Hips head_local=%s" % (tuple(round(v,4) for v in a.data.bones["Hips"].head_local),))
print("  pose matrix_basis translation=%s" % (tuple(round(v,4) for v in b.matrix_basis.to_translation()),))
print("  pose matrix translation=%s  rest matrix translation=%s" % (
    tuple(round(v,4) for v in b.matrix.to_translation()),
    tuple(round(v,4) for v in a.data.bones["Hips"].matrix_local.to_translation())))
print("DONE")
