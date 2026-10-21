"""Why does posing the UMA armature barely move the mesh?

Measures, in one pass and without saving anything:

  * object transform + parenting for the armature and the mesh
  * EVERY Armature modifier's settings, including ``vertex_group`` -- a non-empty
    value silently restricts the whole modifier to that one vertex group, which is
    the classic reason a rig "is bound correctly" yet only twitches the mesh
  * the left-arm bone chain in armature-local and world space, so a short
    ``*Adjust`` helper bone is never mistaken for the upper arm
  * per-bone weighted vertex counts and the world-space radius of each group
  * the displacement the stored pose actually produces, attributed per bone

Usage:
  blender --background <file.blend> --python AgentScripts/diag_arm_deform.py \
      -- --mesh UMA_Human_Male --arm UMA_Human_Male [--json out.json]
"""

import json
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []


def arg(name, default=None):
    if name in argv:
        i = argv.index(name)
        if i + 1 < len(argv):
            return argv[i + 1]
    return default


MESH_NAME = arg("--mesh", "UMA_Human_Male")
ARM_NAME = arg("--arm", MESH_NAME)
JSON_OUT = arg("--json")

report = {}


def v3(v):
    return [round(float(c), 6) for c in v]


def find(name, kind):
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != kind:
        cands = [o.name for o in bpy.data.objects if o.type == kind]
        raise SystemExit("%s %r not found; %s objects: %s" % (kind, name, kind, cands))
    return obj


mesh_obj = find(MESH_NAME, "MESH")
arm_obj = find(ARM_NAME, "ARMATURE")

# ---------------------------------------------------------------- transforms
def xform(obj):
    loc, rot, scale = obj.matrix_world.decompose()
    return {
        "name": obj.name,
        "loc": v3(loc),
        "rot_quat": [round(float(c), 6) for c in rot],
        "scale": v3(scale),
        "parent": obj.parent.name if obj.parent else None,
        "parent_type": obj.parent_type,
        "parent_bone": obj.parent_bone,
        "matrix_parent_inverse": [round(float(c), 6)
                                  for row in obj.matrix_parent_inverse for c in row],
    }


report["transforms"] = {"mesh": xform(mesh_obj), "armature": xform(arm_obj)}

# ----------------------------------------------------------------- modifiers
mods = []
for m in mesh_obj.modifiers:
    entry = {"name": m.name, "type": m.type, "show_viewport": m.show_viewport}
    if m.type == "ARMATURE":
        entry.update({
            "object": m.object.name if m.object else None,
            # The prime suspect: non-empty = the modifier only affects this group.
            "vertex_group": m.vertex_group,
            "use_vertex_groups": m.use_vertex_groups,
            "use_bone_envelopes": m.use_bone_envelopes,
            "use_deform_preserve_volume": m.use_deform_preserve_volume,
        })
    mods.append(entry)
report["modifiers"] = mods

# --------------------------------------------------------------- arm bones
# Fingers and twist helpers are deliberately excluded from the "limb" chain so a
# short helper bone cannot be read as the upper arm.
LIMB = ["LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand"]
TWIST_HINTS = ("Adjust", "Twist", "Finger", "Thumb", "Index", "Middle", "Ring", "Pinky")


def bone_chain(arm, names):
    out = []
    for n in names:
        b = arm.data.bones.get(n)
        if b is None:
            out.append({"name": n, "missing": True})
            continue
        wh = arm.matrix_world @ b.head_local
        wt = arm.matrix_world @ b.tail_local
        out.append({
            "name": n,
            "head_world": v3(wh),
            "tail_world": v3(wt),
            "length_world": round((wt - wh).length, 6),
            "length_local": round(b.length, 6),
        })
    return out


report["left_arm_chain"] = bone_chain(arm_obj, LIMB)

all_bones = list(arm_obj.data.bones)
report["bone_names_sample"] = sorted(b.name for b in all_bones)[:120]
report["bone_count"] = len(all_bones)
report["helper_bones"] = sorted(
    b.name for b in all_bones if any(h in b.name for h in TWIST_HINTS))[:60]

# ------------------------------------------------- rest vs posed deformation
mesh = mesh_obj.data
raw = [v.co.copy() for v in mesh.vertices]

# Attribute displacement to each vertex's dominant group.
group_names = [g.name for g in mesh_obj.vertex_groups]
dominant = []
for v in mesh.vertices:
    best, best_w = -1, -1.0
    for g in v.groups:
        if g.weight > best_w:
            best, best_w = g.group, g.weight
    dominant.append(group_names[best] if best >= 0 else None)


def evaluate(show_modifier):
    """Bake the current evaluated mesh with the armature modifier on or off."""
    saved = [(m, m.show_viewport) for m in mesh_obj.modifiers]
    for m, _ in saved:
        if m.type == "ARMATURE":
            m.show_viewport = show_modifier
    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()  # without this the depsgraph hands back rest geometry
    baked = bpy.data.meshes.new_from_object(mesh_obj.evaluated_get(dg))
    coords = [v.co.copy() for v in baked.vertices]
    bpy.data.meshes.remove(baked)
    for m, state in saved:
        m.show_viewport = state
    return coords


# A fresh copy is needed because new_from_object already reflects any earlier bake.
posed = evaluate(True)
rest = evaluate(False)

report["vertex_count"] = len(raw)
report["rest_vs_eval_counts"] = [len(rest), len(posed), len(raw)]

# Does the modifier do anything at all, and where?
per_group = {}
total_max = 0.0
limb_max = 0.0
for i in range(min(len(raw), len(posed))):
    d = (posed[i] - rest[i]).length
    total_max = max(total_max, d)
    g = dominant[i]
    rec = per_group.setdefault(g, {"count": 0, "moved": 0, "max_move": 0.0})
    rec["count"] += 1
    if d > 1e-6:
        rec["moved"] += 1
        rec["max_move"] = max(rec["max_move"], d)
    if g and g.startswith("Left") and any(k in g for k in ("Arm", "Hand", "Shoulder")):
        limb_max = max(limb_max, d)

report["modifier_effect"] = {
    "max_move_any_vertex_m": round(total_max, 6),
    "max_move_left_arm_group_m": round(limb_max, 6),
}
report["per_group_movement"] = {
    k: {"count": v["count"], "moved": v["moved"], "max_move_m": round(v["max_move"], 6)}
    for k, v in sorted(per_group.items(), key=lambda kv: -kv[1]["max_move"])
    if k
}

# ------------------------------------- rest geometry span of the arm groups
def group_span(prefixes):
    idx = [i for i, g in enumerate(dominant)
           if g and any(g.startswith(p) for p in prefixes)]
    if not idx:
        return None
    pts = [mesh_obj.matrix_world @ raw[i] for i in idx]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return {"verts": len(idx), "world_min": v3(lo), "world_max": v3(hi),
            "world_size": v3(hi - lo)}


report["left_arm_rest_span"] = group_span(
    ["LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand"])
report["left_hand_rest_span"] = group_span(["LeftHand"])

# ------------------------------------------------- pose state of the bones
report["pose"] = []
for n in LIMB:
    pb = arm_obj.pose.bones.get(n)
    if pb is None:
        continue
    report["pose"].append({
        "name": n,
        "rotation_mode": pb.rotation_mode,
        "matrix_basis_is_identity": all(
            abs(pb.matrix_basis[r][c] - (1.0 if r == c else 0.0)) < 1e-6
            for r in range(4) for c in range(4)),
        "location": v3(pb.location),
    })

# ------------------------------------- what the pose SHOULD move, per bone
# A vertex rigid-bound to a bone rotates about that bone's head, so the expected
# displacement is 2*r*sin(theta/2) with r its distance from the head.
report["expected_vs_actual"] = []
for n in LIMB:
    pb = arm_obj.pose.bones.get(n)
    if pb is None:
        continue
    head_w = arm_obj.matrix_world @ pb.head
    idx = [i for i, g in enumerate(dominant) if g == n]
    if not idx:
        continue
    r = max((mesh_obj.matrix_world @ raw[i] - head_w).length for i in idx)
    q_delta = pb.matrix_basis.to_quaternion()
    angle = q_delta.angle
    report["expected_vs_actual"].append({
        "bone": n,
        "verts": len(idx),
        "max_radius_m": round(r, 6),
        "pose_angle_deg": round(angle * 57.29577951308232, 4),
        "expected_max_move_m": round(2 * r * abs(__import__("math").sin(angle / 2)), 6),
        "actual_max_move_m": round(max(
            (posed[i] - rest[i]).length for i in idx), 6),
    })

text = json.dumps(report, indent=2)
print("ARM_DIAG_JSON_BEGIN")
print(text)
print("ARM_DIAG_JSON_END")

if JSON_OUT:
    os.makedirs(os.path.dirname(os.path.abspath(JSON_OUT)), exist_ok=True)
    with open(JSON_OUT, "w", encoding="utf-8") as fh:
        fh.write(text)
    print("wrote %s" % JSON_OUT)
