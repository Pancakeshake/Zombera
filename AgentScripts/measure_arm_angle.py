"""Measure the arm angle in the REST mesh vs the EVALUATED (posed) mesh.

No modifier toggling, no min/max spans -- both of those produced wrong answers
earlier in this investigation. Instead this reads the vertex-group centroids of
the arm bones and reports the angle of the shoulder->hand vector below
horizontal, which is the quantity we actually care about, on three things:

  * the bones themselves (armature-space truth)
  * the mesh's own rest vertices
  * the evaluated mesh, with the armature modifier exactly as the file has it

Usage:
  blender --background <file.blend> --python AgentScripts/measure_arm_angle.py \
      -- --mesh UMA_Human_Male --arm Hips [--json out.json]
"""

import json
import math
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
ARM_NAME = arg("--arm", "Hips")
JSON_OUT = arg("--json")

mesh_obj = bpy.data.objects[MESH_NAME]
arm_obj = bpy.data.objects[ARM_NAME]
report = {"mesh": MESH_NAME, "armature": ARM_NAME}

# ------------------------------------------------------------- bone names
names = [b.name for b in arm_obj.data.bones]
report["bones_matching_arm"] = sorted(
    n for n in names if any(k in n for k in ("Arm", "Hand", "Shoulder", "Clavicle")))
report["bone_count"] = len(names)


def limb_chain(side):
    """Pick the deform bones of one arm, preferring UMA's canonical names."""
    wanted = ["%sShoulder" % side, "%sArm" % side,
              "%sForeArm" % side, "%sHand" % side]
    have = [w for w in wanted if w in names]
    if len(have) >= 3:
        return have
    # Fall back to anything that looks like the limb and excludes helpers.
    out = []
    for n in names:
        if not n.startswith(side):
            continue
        if any(h in n for h in ("Adjust", "Twist", "Finger", "Thumb",
                                "Index", "Middle", "Ring", "Pinky")):
            continue
        if any(k in n for k in ("Arm", "Hand", "Shoulder")):
            out.append(n)
    return out


report["chains"] = {s: limb_chain(s) for s in ("Left", "Right")}


def angle_below_horizontal(a, b):
    """Angle of (b - a) below the world X axis, in degrees."""
    d = b - a
    horiz = math.hypot(d.x, d.y)
    return math.degrees(math.atan2(-d.z, abs(d.x))) if horiz + abs(d.x) else 0.0


def centroid(coords, idx):
    if not idx:
        return None
    acc = Vector((0.0, 0.0, 0.0))
    for i in idx:
        acc += coords[i]
    return acc / len(idx)


# Vertex-group index map.
gidx = {g.name: g.index for g in mesh_obj.vertex_groups}
members = {}
for v in mesh_obj.data.vertices:
    for g in v.groups:
        if g.weight <= 0.0:
            continue
        for gname, gi in gidx.items():
            if gi == g.group:
                members.setdefault(gname, []).append(v.index)

# --------------------------------------------------- measure one coordinate set
def measure(coords, tag):
    out = {}
    for side in ("Left", "Right"):
        chain = report["chains"][side]
        pts = {}
        for bone in chain:
            idx = members.get(bone, [])
            pts[bone] = {"verts": len(idx),
                         "centroid": [round(c, 6) for c in centroid(coords, idx)]
                         if idx else None}
        out[side] = pts

        # shoulder -> hand direction, using whichever chain links exist
        low = next((b for b in ("%sShoulder" % side, "%sArm" % side) if pts.get(b, {}).get("centroid")), None)
        high = next((b for b in ("%sHand" % side, "%sForeArm" % side) if pts.get(b, {}).get("centroid")), None)
        if low and high:
            a = Vector(pts[low]["centroid"])
            b = Vector(pts[high]["centroid"])
            out["%s_%s_to_%s" % (side, low, high)] = {
                "vec": [round(c, 6) for c in (b - a)],
                "length_m": round((b - a).length, 6),
                "angle_below_horizontal_deg": round(angle_below_horizontal(a, b), 3),
            }
    report[tag] = out
    return out


# Bones first -- armature-space truth (world space, so scale is applied).
bone_truth = {}
for side in ("Left", "Right"):
    chain = report["chains"][side]
    pts = {b: (arm_obj.matrix_world @ arm_obj.data.bones[b].head_local)
           for b in chain if b in arm_obj.data.bones}
    for i in range(len(chain) - 1):
        a_name, b_name = chain[i], chain[i + 1]
        if a_name in pts and b_name in pts:
            a, b = pts[a_name], pts[b_name]
            bone_truth["%s->%s" % (a_name, b_name)] = {
                "length_m": round((b - a).length, 6),
                "angle_below_horizontal_deg": round(angle_below_horizontal(a, b), 3),
            }
report["bone_truth"] = bone_truth

# Rest mesh (mesh-local coords; convert to world with the object matrix).
rest_coords = [mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices]
measure(rest_coords, "rest_mesh")

# Evaluated mesh, modifier exactly as configured in the file.
dg = bpy.context.evaluated_depsgraph_get()
dg.update()
baked = bpy.data.meshes.new_from_object(mesh_obj.evaluated_get(dg))
eval_coords = [mesh_obj.matrix_world @ v.co for v in baked.vertices]
report["evaluated_vertex_count"] = len(baked.vertices)
report["rest_vertex_count"] = len(mesh_obj.data.vertices)
measure(eval_coords, "evaluated_mesh")

# Per-vertex movement, reported as a distribution rather than a single max.
deltas = sorted(((eval_coords[i] - rest_coords[i]).length
                 for i in range(min(len(rest_coords), len(eval_coords)))))
n = len(deltas)
report["movement"] = {
    "n": n,
    "max_m": round(deltas[-1], 6) if n else None,
    "p99_m": round(deltas[int(n * 0.99)], 6) if n else None,
    "median_m": round(deltas[n // 2], 6) if n else None,
    "over_1cm": sum(1 for d in deltas if d > 0.01),
    "over_5cm": sum(1 for d in deltas if d > 0.05),
}

# Which groups own the vertices that actually moved.
moved_groups = {}
for i in range(min(len(rest_coords), len(eval_coords))):
    d = (eval_coords[i] - rest_coords[i]).length
    if d <= 1e-6:
        continue
    v = mesh_obj.data.vertices[i]
    if not v.groups:
        continue
    best = max(v.groups, key=lambda g: g.weight)
    for gname, gi in gidx.items():
        if gi == best.group:
            rec = moved_groups.setdefault(gname, {"moved": 0, "max_m": 0.0})
            rec["moved"] += 1
            rec["max_m"] = max(rec["max_m"], d)
            break
report["moved_by_group"] = {
    k: {"moved": v["moved"], "max_m": round(v["max_m"], 6)}
    for k, v in sorted(moved_groups.items(), key=lambda kv: -kv[1]["max_m"])[:30]
}

bpy.data.meshes.remove(baked)

text = json.dumps(report, indent=2)
print("ARM_ANGLE_JSON_BEGIN")
print(text)
print("ARM_ANGLE_JSON_END")
if JSON_OUT:
    os.makedirs(os.path.dirname(os.path.abspath(JSON_OUT)), exist_ok=True)
    with open(JSON_OUT, "w", encoding="utf-8") as fh:
        fh.write(text)
