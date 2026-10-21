"""Why do the twist-bone-driven vertices sit 15 cm off rest? Measure the bone-space mismatch.

The ARP bind displaces exactly 62 vertices, symmetric on both arms, all weighted to the twist/hand/
shoulder group. An armature modifier evaluates, per bone, `pose_matrix @ rest_matrix_INVERSE` applied to
the vertex. So a vertex moves at rest if and only if some bone it is weighted to has
    pose_matrix != rest_matrix     (i.e. bone.matrix_local)
while the pose is identity. This script finds WHICH bones those are and reports the exact discrepancy,
because that - not the weights - is what a weight transfer cannot repair.

For every deform bone that carries weight on a displaced vertex it reports:
  * whether matrix_basis is identity (should be, the file is saved at rest)
  * pose-vs-rest translation and rotation delta, in metres and degrees
  * the bone's rest length, so the delta can be judged against the bone's own scale
  * inherit_rotation / inherit_scale flags, which is the usual cause: a twist bone with
    inherit_rotation=False does not evaluate to its rest matrix even under an identity pose
  * the constraints acting on it

Usage: blender --background --factory-startup --python arp-twist-investigate.py -- <blend> <mesh> <rig>
"""
import math
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]


def report_points():
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


rest = [obj.matrix_world @ v.co for v in obj.data.vertices]
ev = report_points()
devs = [((a - b).length, i) for i, (a, b) in enumerate(zip(rest, ev))]
displaced = [i for d, i in devs if d > 0.005]
print("TW displaced vertices = %d, worst = %.6f" % (len(displaced), max(d for d, _ in devs)))

# Weight mass on the displaced set only - which bones are actually responsible.
mass = {}
for i in displaced:
    for g in obj.data.vertices[i].groups:
        if g.weight > 1e-6:
            n = obj.vertex_groups[g.group].name
            mass[n] = mass.get(n, 0.0) + g.weight
culprits = sorted(mass.items(), key=lambda kv: -kv[1])
print("TW weight mass on displaced verts: %s" % [(n, round(w, 2)) for n, w in culprits[:10]])

# The mechanism: pose vs rest per bone, and WHY.
print("TW per-bone pose-vs-rest (identity pose expected):")
print("TW %-22s %9s %9s %9s %8s %8s %s"
      % ("bone", "basisLoc", "dLoc(m)", "dRot(deg)", "len(m)", "wMass", "flags"))

rows = []
for b in rig.data.bones:
    if not b.use_deform:
        continue
    pb = rig.pose.bones[b.name]
    pose_t = pb.matrix.to_translation()
    rest_t = b.matrix_local.to_translation()
    d_loc = (pose_t - rest_t).length
    d_rot = math.degrees(pb.matrix.to_quaternion().rotation_difference(
        b.matrix_local.to_quaternion()).angle)
    basis = pb.matrix_basis
    basis_loc = basis.to_translation().length
    basis_rot = math.degrees(basis.to_quaternion().angle)
    w = mass.get(b.name, 0.0)
    rows.append((d_loc, d_rot, b.name, basis_loc, basis_rot,
                 (b.tail_local - b.head_local).length, w,
                 b.use_inherit_rotation, b.inherit_scale,
                 [c.type for c in pb.constraints]))

# Sort by translation delta: the bones sitting off rest are the ones a bind cannot absorb.
rows.sort(key=lambda r: -r[0])
for d_loc, d_rot, name, basis_loc, basis_rot, blen, w, ir, isc, cons in rows[:18]:
    print("TW %-22s %9.5f %9.5f %9.3f %8.4f %8.2f inhRot=%s inhScale=%s cons=%s"
          % (name, basis_loc, d_loc, d_rot, blen, w, ir, isc, cons))

print("TW --- summary ---")
off_rest = [r for r in rows if r[0] > 1e-4]
print("TW bones off rest (dLoc>0.0001) = %d of %d deform"
      % (len(off_rest), len([b for b in rig.data.bones if b.use_deform])))
print("TW worst 5 off-rest bones: %s" % [(r[2], round(r[0], 5)) for r in off_rest[:5]])
inh_off = [r for r in off_rest if r[7] is False]
print("TW of those, inherit_rotation=False: %d  e.g. %s"
      % (len(inh_off), [r[2] for r in inh_off[:8]]))

# Does muting the constraints on the off-rest bones bring them back to rest? That distinguishes
# "constraint not evaluated under an identity pose" from "bone rest data is simply wrong".
muted = 0
for r in off_rest:
    pb = rig.pose.bones[r[2]]
    for c in pb.constraints:
        c.mute = True
        muted += 1
bpy.context.view_layer.update()
after = report_points()
dev_after = max((a - b).length for a, b in zip(rest, after))
print("TW after muting %d constraints on off-rest bones: rest deviation = %.6f" % (muted, dev_after))
for r in off_rest:
    pb = rig.pose.bones[r[2]]
    for c in pb.constraints:
        c.mute = False
bpy.context.view_layer.update()

print("DONE_TW")
