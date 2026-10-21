"""Drop a T-posed garment's sleeves onto the arms, so they hang like the body's A-pose.

THE PROBLEM THIS SOLVES, MEASURED. `Shirt_Retopo` comes from a Meshy scan modelled in a T-POSE: its
sleeves point straight out sideways. The UMA body stands in an A-POSE with its arms hanging ~48 degrees
below horizontal. Scale and translate cannot reconcile those - the sleeves end up projecting into empty
air beside the arms looking like epaulettes, which is exactly why the garment "does not look right" no
matter where the box is put.

The reference garment `Shirt_Fix` never has this problem because it is a SLEEVELESS torso shell cut from
the body itself. Its sleeve-span-to-hem ratio is 1.42 against `Shirt_Retopo`'s 2.27, so matching their
bounding boxes can only ever pinch the retopo shirt: the proportions differ, not the size.

WHAT THIS DOES INSTEAD. It finds the sleeve on each side, measures its actual axis from the shoulder to
the sleeve tip, measures the arm's axis from the rig's own shoulder and elbow bones, and rotates the
sleeve about the shoulder joint by the difference - with a smooth falloff so the shoulder seam blends
rather than creasing. The garment keeps its shape and its UVs; only the sleeve angle changes.

Usage:
    blender --background --factory-startup --python drop_sleeves_to_arms.py -- <file.blend>
        --rig Hips --garment Shirt_Retopo [--extra 0] [--report <txt>] [--dry-run]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="drop_sleeves_to_arms")
p.add_argument("file")
p.add_argument("--rig", default="Hips")
p.add_argument("--garment", required=True)
p.add_argument("--shoulder-bone", default="ArmAdjust")
p.add_argument("--elbow-bone", default="ForeArmAdjust")
p.add_argument("--extra", type=float, default=0.0,
               help="degrees past the arm axis, so the sleeve drapes rather than hugging")
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


bpy.ops.wm.open_mainfile(filepath=opts.file)
rig = bpy.data.objects.get(opts.rig)
obj = bpy.data.objects.get(opts.garment)
if rig is None or obj is None:
    raise SystemExit("need rig %r and garment %r" % (opts.rig, opts.garment))

Mw = obj.matrix_world.copy()
Minv = Mw.inverted()
world = [Mw @ v.co for v in obj.data.vertices]

xs = [w.x for w in world]
zs = [w.z for w in world]
x_lo, x_hi = min(xs), max(xs)
z_lo, z_hi = min(zs), max(zs)
log("SLEEVE garment=%r verts=%d  world x %.4f..%.4f  z %.4f..%.4f"
    % (obj.name, len(world), x_lo, x_hi, z_lo, z_hi))

for side, bone_side in ((1, "Left"), (-1, "Right")):
    sb = rig.pose.bones.get("%s%s" % (bone_side, opts.shoulder_bone))
    eb = rig.pose.bones.get("%s%s" % (bone_side, opts.elbow_bone))
    if sb is None or eb is None:
        log("SLEEVE %s: missing %r / %r" % (bone_side, "%s%s" % (bone_side, opts.shoulder_bone),
                                            "%s%s" % (bone_side, opts.elbow_bone)))
        continue

    pivot = rig.matrix_world @ sb.head
    elbow = rig.matrix_world @ eb.head
    arm_dir = (elbow - pivot).normalized()
    log("SLEEVE %s shoulder=(%.4f, %.4f, %.4f) elbow=(%.4f, %.4f, %.4f)"
        % (bone_side, pivot.x, pivot.y, pivot.z, elbow.x, elbow.y, elbow.z))
    log("SLEEVE %s arm direction=(%.4f, %.4f, %.4f)  arm hangs %.1f deg below horizontal"
        % (bone_side, arm_dir.x, arm_dir.y, arm_dir.z,
           math.degrees(math.asin(max(-1.0, min(1.0, -arm_dir.z))))))

    # The sleeve is the part of the garment beyond the shoulder joint along this side's axis.
    x0 = abs(pivot.x)
    sleeve = [w for w in world if (w.x * side) > x0]
    if len(sleeve) < 8:
        log("SLEEVE %s: no sleeve vertices beyond |x|=%.4f - nothing to do" % (bone_side, x0))
        continue

    # Measure the sleeve's OWN axis, from the shoulder out to the mean of its outermost third, so the
    # correction is derived from the mesh rather than assumed to start horizontal.
    tip_cut = max(abs(w.x) for w in sleeve)
    tip_band = [w for w in sleeve if abs(w.x) >= x0 + 0.66 * (tip_cut - x0)]
    tip = sum(tip_band, Vector((0, 0, 0))) / len(tip_band)
    sleeve_dir = (tip - pivot).normalized()
    log("SLEEVE %s sleeve verts=%d  tip=(%.4f, %.4f, %.4f)  sleeve dir=(%.4f, %.4f, %.4f)"
        % (bone_side, len(sleeve), tip.x, tip.y, tip.z, *sleeve_dir))

    # Rotate the sleeve direction onto the arm direction as a FULL 3D rotation, not just about Y.
    # Measured, the arms are not purely in the XZ plane - the left points -0.21 in Y and the right +0.41,
    # because the body's pose is not symmetric - so a Y-only swing leaves the sleeves aimed fore or aft.
    a_sleeve = math.atan2(-sleeve_dir.z, side * sleeve_dir.x)
    a_arm = math.atan2(-arm_dir.z, side * arm_dir.x)
    log("SLEEVE %s sleeve angle=%.1f deg  arm angle=%.1f deg  (XZ-plane swing %.1f deg)"
        % (bone_side, math.degrees(a_sleeve), math.degrees(a_arm),
           math.degrees(a_arm - a_sleeve)))

    q_full = sleeve_dir.rotation_difference(arm_dir)
    if opts.extra:
        q_full = q_full @ Matrix.Rotation(math.radians(opts.extra), 3, "Y").to_quaternion()
    log("SLEEVE %s full rotation = %.1f deg about (%.3f, %.3f, %.3f)"
        % (bone_side, math.degrees(q_full.angle), *q_full.axis))

    if opts.dry_run:
        continue

    # Falloff: no rotation at the shoulder seam, full rotation by the sleeve tip.
    tip_cut = max(abs(w.x) for w in sleeve)
    span = max(tip_cut - x0, 1e-9)
    identity = Quaternion((1.0, 0.0, 0.0, 0.0))
    for i, w in enumerate(world):
        if (w.x * side) <= x0:
            continue
        t = min(1.0, (abs(w.x) - x0) / span)
        t = t * t * (3.0 - 2.0 * t)          # smoothstep, so the shoulder does not crease
        q_t = identity.slerp(q_full, t)
        world[i] = pivot + (q_t @ (w - pivot))

# Write the moved world positions back through the object's transform, so the mesh data and the object
# matrix stay consistent - the bind depends on the data.
if not opts.dry_run:
    for v, w in zip(obj.data.vertices, world):
        v.co = Minv @ w
    obj.data.update()
    log("SLEEVE rewrote %d vertex positions" % len(world))

new_x = [w.x for w in world]
new_z = [w.z for w in world]
log("SLEEVE after: world x %.4f..%.4f  z %.4f..%.4f  (was x %.4f..%.4f  z %.4f..%.4f)"
    % (min(new_x), max(new_x), min(new_z), max(new_z), x_lo, x_hi, z_lo, z_hi))

if opts.dry_run:
    log("SLEEVE dry-run: nothing saved")
else:
    bpy.ops.wm.save_mainfile()
    log("SLEEVE SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
log("DONE_SLEEVE")
