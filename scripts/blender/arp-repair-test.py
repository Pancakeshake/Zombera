"""Test the targeted repair: fix the two causal constraints, then confirm the rig still animates.

MEASURED CAUSE. Muting every constraint gives rest_dev 0.000000, so the skeleton is sound. Bisecting the
262 constraints one at a time isolated exactly two whose re-enabling reintroduces the offset:

    forearm.l  [STRETCH_TO]     rest_length=0.35481 vs bone length 0.17741   <- 2x too long
    hand.l     [COPY_LOCATION]                                             <- follows forearm.l

`forearm.l` is NOT a deform bone; it is the arm's control bone. Its stretch constraint resolves to ~0.5x
at rest, which moves `hand.l` (which copies its location) and with it the mesh under hand.l's weights.

This script compares three repairs and, critically, re-runs the pose tests afterwards - a repair that
zeroes the rest offset by killing the arm's deformation would be worthless, and the earlier probes show
how easily a "fixed" number hides a broken rig.

  R1  mute the causal constraints                (kills the offset; may also kill arm motion)
  R2  STRETCH_TO rest_length -> actual length    (keeps stretch working)
  R3  reset rest_length AND re-evaluate hand.l   (R2 plus a depsgraph settle)

Usage: blender --background --factory-startup --python arp-repair-test.py -- <blend> <mesh> <rig>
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
rest = [obj.matrix_world @ v.co for v in obj.data.vertices]


def points():
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(deps)
    me = ev.to_mesh()
    try:
        return [ev.matrix_world @ v.co for v in me.vertices]
    finally:
        ev.to_mesh_clear()


def dev(label):
    pts = points()
    devs = [((a - b).length) for a, b in zip(rest, pts)]
    worst = max(devs)
    n = sum(1 for d in devs if d > 0.005)
    print("RP %-42s rest_dev=%.6f  moved=%d" % (label, worst, n))
    return worst, n


def reset(rest_lengths=None):
    """Restore every constraint to its saved state, optionally re-applying fixed rest_lengths."""
    for pb in rig.pose.bones:
        for c in pb.constraints:
            c.mute = False
    if rest_lengths:
        for (bone, ci), val in rest_lengths.items():
            rig.pose.bones[bone].constraints[ci].rest_length = val
    bpy.context.view_layer.update()


def pose_probe(bone, deg):
    """Rotate one unconstrained control and report how much mesh it drives."""
    pb = rig.pose.bones.get(bone)
    if pb is None or pb.constraints:
        return None
    before = points()
    pb.rotation_mode = "XYZ"
    old = tuple(pb.rotation_euler)
    pb.rotation_euler = (0.0, 0.0, math.radians(deg))
    after = points()
    pb.rotation_euler = old
    bpy.context.view_layer.update()
    moved = sum(1 for p, q in zip(before, after) if (p - q).length > 0.005)
    return moved, max((p - q).length for p, q in zip(before, after))


# Capture the ORIGINAL rest_lengths so the file is never silently left different.
original = {}
for pb in rig.pose.bones:
    for ci, c in enumerate(pb.constraints):
        if c.type == "STRETCH_TO":
            original[(pb.name, ci)] = c.rest_length

# --- capture the original arm-motion numbers, to compare against after each repair
fpb = rig.pose.bones.get("forearm.l")
hand_before = (fpb.matrix.to_translation() - fpb.tail).length if fpb else None

print("RP original forearm.l length=%.5f  STRETCH_TO rest_length=%.5f"
      % (hand_before, original.get(("forearm.l", 2), float("nan"))))

reset()
dev("R0 baseline (untouched)")

# --- R1: mute the two causal constraints
reset()
for bone, ci in (("forearm.l", 2), ("hand.l", 2)):
    pb = rig.pose.bones.get(bone)
    if pb and ci < len(pb.constraints):
        pb.constraints[ci].mute = True
        print("RP muted %s[%d] %s" % (bone, ci, pb.constraints[ci].type))
bpy.context.view_layer.update()
dev("R1 causal constraints muted")
for bone, ci in (("forearm.l", 2), ("hand.l", 2)):
    pb = rig.pose.bones.get(bone)
    if pb and ci < len(pb.constraints):
        pb.constraints[ci].mute = False
bpy.context.view_layer.update()

# --- R2: set STRETCH_TO rest_length to the bone's actual length
reset()
STRETCH_FIX = {}
for (bone, ci), val in original.items():
    pb = rig.pose.bones[bone]
    c = pb.constraints[ci]
    actual = (pb.matrix.to_translation() - pb.tail).length
    if abs(val - actual) > 1e-6:
        print("RP fixing %s[%d] rest_length %.5f -> %.5f" % (bone, ci, val, actual))
        STRETCH_FIX[(bone, ci)] = actual
reset(STRETCH_FIX)
dev("R2 STRETCH_TO rest_length corrected")

# --- R3: same, plus force every stretch bone to unity scale before evaluating
reset(STRETCH_FIX)
for pb in rig.pose.bones:
    for c in pb.constraints:
        if c.type == "STRETCH_TO":
            pb.scale = (1.0, 1.0, 1.0)
bpy.context.view_layer.update()
dev("R3 corrected + stretch bones unscaled")

# --- does the arm still animate after each variant?
print("RP --- arm motion after each variant (verts driven by c_arm_fk.l / c_forearm_fk.l) ---")
for label, fix in (("R0", None), ("R2", STRETCH_FIX)):
    reset(fix)
    for ctrl in ("c_arm_fk.l", "c_forearm_fk.l", "c_spine_02.x", "c_root.x"):
        r = pose_probe(ctrl, 45.0)
        print("RP %-4s %-16s -> %s" % (label, ctrl, "n/a (constrained)" if r is None
                                       else "moved=%4d worst=%.4f" % r))
        reset(fix)

# --- and with the causal constraints muted, for comparison
reset()
for bone, ci in (("forearm.l", 2), ("hand.l", 2)):
    pb = rig.pose.bones.get(bone)
    if pb and ci < len(pb.constraints):
        pb.constraints[ci].mute = True
print("RP --- with causal constraints muted ---")
for ctrl in ("c_arm_fk.l", "c_forearm_fk.l"):
    r = pose_probe(ctrl, 45.0)
    print("RP R1   %-16s -> %s" % (ctrl, "n/a" if r is None else "moved=%4d worst=%.4f" % r))

reset()
print("DONE_RP")
