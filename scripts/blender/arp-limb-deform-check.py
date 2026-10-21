"""Validate that each limb chain actually deforms the mesh, by driving the deform bones directly.

WHY THIS IS NEEDED. `rest_deviation` and side balance both pass on a rig whose arms do nothing at all, so
neither proves the limbs work. The control-based pose tests cannot answer it either: ARP wires its deform
bones to `c_*` controls with COPY_TRANSFORMS and runs the limbs in IK, so `c_thigh_fk.l`, `c_leg_fk.l`,
`c_arm_fk.l` and `c_forearm_fk.l` all measured `moved=0` - correctly, because those controls are inactive,
not because the arms are broken.

So this MUTES the constraints on the deform bone itself, rotates `matrix_basis` directly, and measures.
That is a pure skinning test: it asks "do the vertices weighted to this bone follow it?", which is exactly
what a Unity Humanoid Avatar needs, since Unity discards ARP's controllers and keeps only the deform
result.

The strong check is PER SIDE, restricted to the vertices that bone actually drives. A chain bound to the
wrong side, or collapsed onto another limb, shows up as one side driving vertices on the other - the
failure mode that measured 122x vertex stretch on the original attempt.

Every mutation is restored before the script ends, so this is safe to run against a saved rig.

Usage: blender --background --factory-startup --python arp-limb-deform-check.py -- <blend> <mesh> <rig>
"""
import json
import math
import os
import sys

import bpy
from mathutils import Matrix

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
SRC, MESH_NAME, RIG_NAME = args[0], args[1], args[2]
OUT = args[3] if len(args) > 3 else None

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects[MESH_NAME]
rig = bpy.data.objects[RIG_NAME]

# (label, deform bone). These are ARP's actual deform bones - verified from `use_deform`, and chosen
# because ARP has NO arm.l/forearm.l/thigh.l/leg.l deform bones: the arm chain deforms through
# arm_stretch/forearm_stretch and the leg through thigh_stretch/leg_stretch/leg_twist.
TESTS = [
    ("arm_upper_l", "arm_stretch.l"),
    ("arm_upper_r", "arm_stretch.r"),
    ("arm_lower_l", "forearm_stretch.l"),
    ("arm_lower_r", "forearm_stretch.r"),
    ("leg_upper_l", "thigh_stretch.l"),
    ("leg_upper_r", "thigh_stretch.r"),
    ("leg_lower_l", "leg_stretch.l"),
    ("leg_lower_r", "leg_stretch.r"),
    ("foot_l", "foot.l"),
    ("foot_r", "foot.r"),
    ("head", "head.x"),
    ("spine", "spine_02.x"),
]


def points():
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def clear_pose():
    for pb in rig.pose.bones:
        pb.matrix_basis = Matrix.Identity(4)
    bpy.context.view_layer.update()


def group_members(name):
    gi = obj.vertex_groups[name].index if obj.vertex_groups.get(name) else None
    if gi is None:
        return []
    return [i for i, v in enumerate(obj.data.vertices)
            if any(g.group == gi and g.weight > 1e-6 for g in v.groups)]


rest = [obj.matrix_world @ v.co for v in obj.data.vertices]
print("LD mesh %r verts=%d   rig %r bones=%d" % (obj.name, len(rest), rig.name, len(rig.data.bones)))

results = {}
for label, bone in TESTS:
    pb = rig.pose.bones.get(bone)
    if pb is None:
        print("LD %-12s %-20s MISSING" % (label, bone))
        results[label] = {"skipped": "missing"}
        continue

    members = group_members(bone)
    # side of each driven vertex, from its rest X sign
    left_members = [i for i in members if rest[i].x > 0.02]
    right_members = [i for i in members if rest[i].x < -0.02]
    mid_members = [i for i in members if -0.02 <= rest[i].x <= 0.02]

    clear_pose()
    before = points()

    # Mute this bone's own constraints so matrix_basis is respected, then rotate it directly.
    saved = [(c, c.mute) for c in pb.constraints]
    for c, _ in saved:
        c.mute = True
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = (0.0, 0.0, math.radians(45.0))
    after = points()

    moved = [i for i, (a, b) in enumerate(zip(before, after)) if (a - b).length > 0.005]
    moved_set = set(moved)
    worst = max(((a - b).length for a, b in zip(before, after)), default=0.0)

    # Of the vertices this bone is weighted to, how many moved? Of those, how many are on the expected
    # side? A cross-side bind shows up as left-side vertices moving a right-side bone.
    expect_left = bone.endswith(".l")
    driven = [i for i in members if i in moved_set]
    wrong_side = [i for i in driven
                  if (rest[i].x > 0.02 and not expect_left) or (rest[i].x < -0.02 and expect_left)]
    # And how much of the total movement is on vertices this bone is NOT weighted to? That should be ~0
    # for a clean chain, and it is what a collapsed/spilled bind looks like.
    outside = [i for i in moved if i not in set(members)]

    coverage = (100.0 * len(driven) / len(members)) if members else 0.0
    results[label] = {
        "bone": bone, "group_verts": len(members),
        "group_left": len(left_members), "group_right": len(right_members),
        "group_mid": len(mid_members),
        "moved": len(moved), "moved_of_group": len(driven),
        "coverage_pct": round(coverage, 1), "worst": round(worst, 4),
        "wrong_side": len(wrong_side), "moved_outside_group": len(outside),
    }
    print("LD %-12s %-20s group=%4d (L%4d/R%4d)  moved=%4d  of-group=%4d (%.0f%%)  worst=%.4f  "
          "wrongSide=%d  outside=%d"
          % (label, bone, len(members), len(left_members), len(right_members), len(moved),
             len(driven), coverage, worst, len(wrong_side), len(outside)))

    for c, m in saved:
        c.mute = m
    pb.rotation_mode = "QUATERNION"
    pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
    bpy.context.view_layer.update()

clear_pose()

# --- verdict
#
# Two corrections to the naive check, both learned from the first run's output:
#   * MIDLINE bones are exempt from the side check. `head.x` and `spine_02.x` legitimately carry weight on
#     both sides of the body, so counting their cross-side vertices as errors reported 41 and 32 false
#     positives on a rig whose real limb chains were correct.
#   * A tiny group cannot support a symmetry comparison. `arm_stretch.l/r` hold 14 and 7 vertices and the
#     bend moved 5 and 2 of them; that "2.50x asymmetry" is 3 vertices of difference, not a defect. The
#     comparison is only applied where there is enough mass to mean something.
MIDLINE = ("head", "spine", "neck", "root", "hips")
MIN_GROUP_FOR_SYMMETRY = 25
live = {k: v for k, v in results.items() if "skipped" not in v}
problems = []
for label, r in live.items():
    if r["moved_of_group"] == 0:
        problems.append("%s drives none of its %d weighted verts" % (label, r["group_verts"]))
    if label not in MIDLINE and r["wrong_side"] > 0:
        problems.append("%s moves %d verts on the WRONG side" % (label, r["wrong_side"]))
    if r["coverage_pct"] < 5.0 and r["group_verts"] > 0:
        problems.append("%s covers only %.1f%% of its group" % (label, r["coverage_pct"]))

# left/right symmetry of the arm and leg chains
for stem in ("arm_upper", "arm_lower", "leg_upper", "leg_lower", "foot"):
    l, r = live.get(stem + "_l"), live.get(stem + "_r")
    if not (l and r):
        continue
    if min(l["group_verts"], r["group_verts"]) < MIN_GROUP_FOR_SYMMETRY:
        print("LD symmetry %-10s L=%4d R=%4d  SKIPPED (group below %d verts)"
              % (stem, l["moved_of_group"], r["moved_of_group"], MIN_GROUP_FOR_SYMMETRY))
        continue
    big, small = max(l["moved_of_group"], r["moved_of_group"]), min(l["moved_of_group"],
                                                                  r["moved_of_group"])
    ratio = (big / small) if small else float("inf")
    flag = "OK" if ratio <= 2.0 else "**ASYMMETRIC**"
    print("LD symmetry %-10s L=%4d R=%4d ratio=%.2f  %s"
          % (stem, l["moved_of_group"], r["moved_of_group"], ratio, flag))
    if ratio > 2.0:
        problems.append("%s is asymmetric L=%d R=%d" % (stem, l["moved_of_group"],
                                                        r["moved_of_group"]))

print("LD problems = %d" % len(problems))
for p in problems:
    print("LD   ** %s" % p)
ok = not problems and all(r["moved_of_group"] > 0 for r in live.values())
print("LD LIMB_DEFORM_OK=%s" % ok)

if OUT:
    with open(OUT, "w", encoding="utf-8") as fh:
        json.dump({"tests": results, "problems": problems, "ok": ok}, fh, indent=2)
    print("LD report: %s" % OUT)
print("DONE_LD")
