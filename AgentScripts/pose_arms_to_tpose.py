"""Rotate the arms to a chosen angle below horizontal, then VERIFY it on the mesh.

WHAT WAS WRONG. This script used to default `--bone-suffix=ArmAdjust`, so it rotated
`LeftArmAdjust` / `RightArmAdjust`. On this UMA rig those are **leaf** bones:

    LeftShoulder -> LeftArm -> { LeftArmAdjust (no children), LeftForeArm -> LeftHand -> fingers }

so rotating them deforms only their own handful of vertices and the forearm, hand and
fingers never move. Measured on `Body_Rigged.blend`, which had exactly that pose applied:

    LeftArmAdjust     74 verts moved, max 0.0808 m
    RightArmAdjust    74 verts moved, max 0.0808 m
    LeftForeArmAdjust  3 verts moved, max 0.0427 m
    LeftHand           0 verts moved           <-- the hand never moved at all
    hand centroid rest = evaluated = (0.634572, 0.032102, 1.196766)

That is why "posing the arms" appeared to do nothing: the arm was never actually posed.
The arms must be driven through `LeftArm` and `LeftForeArm`.

WHY THIS IS NOT "CLEAR THE POSE". Measured on this rig, the A-pose IS the rest pose:

    REST  shoulder->elbow = (+0.713, +0.115, -0.691)   +43.73 deg below horizontal
    bones posed away from rest: 0 / 153

Nothing is posed, so there is nothing to clear. An angle has to be produced by ROTATING
the upper-arm bones -- which the armature modifier then carries into the mesh, because
the bind is evaluated as pose-minus-rest.

A cuff is a closed loop AROUND the arm, so the normal of its best-fit plane IS the arm
axis. Shirt_Fix's two cuffs measure +19.7 and -17.7 deg, so that shirt was authored for
~19.7 deg below horizontal, NOT for a T-pose. Posing the body to the garment's own angle
makes the body's arm rings perpendicular to the SAME axis the sleeve was built around, so
they line up by construction rather than by luck -- which is what the later material bake
needs, since it projects the shirt onto the body surface.

Usage:
    blender --background --factory-startup --python pose_arms_to_tpose.py -- <file.blend>
        --rig Hips --mesh UMA_Human_Male [--bone-suffix Arm] [--also-forearm]
        [--target-angle 19.7] [--out other.blend] [--report <txt>] [--dry-run]
"""
import argparse
import json
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="pose_arms_to_tpose")
p.add_argument("file")
p.add_argument("--rig", default="Hips")
p.add_argument("--mesh", default="UMA_Human_Male",
               help="skinned mesh used to verify that the pose actually reaches the geometry")
p.add_argument("--bone-suffix", default="Arm",
               help="the upper-arm bone on each side. MUST be 'Arm': 'ArmAdjust' is a LEAF "
                    "bone on this rig and rotating it moves only its own ~101 vertices.")
p.add_argument("--also-forearm", action="store_true",
               help="level the forearm too, for arms that are bent as well as lowered")
p.add_argument("--forearm-suffix", default="ForeArm")
p.add_argument("--shoulder-suffix", default="ShoulderAdjust",
               help="deform group used as the mesh-side anchor when verifying")
p.add_argument("--target-angle", type=float, default=0.0,
               help="degrees BELOW horizontal to pose to. 0 is the canonical T-pose.")
p.add_argument("--out", default=None, help="save here instead of overwriting the input")
p.add_argument("--freeze-objects", default="",
               help="comma-separated meshes whose armature modifiers are DISABLED for this run. "
                    "Needed to co-locate a source garment with an already-frozen target: both are "
                    "driven by the same rig, so posing moves both and their relative angle is "
                    "invariant. Freezing the target lets the pose move only the source.")
p.add_argument("--no-clear", action="store_true",
               help="keep any existing pose instead of resetting to rest first")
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
if rig is None or rig.type != "ARMATURE":
    raise SystemExit("no armature %r" % opts.rig)

# AN ATTACHED ACTION OVERRIDES ANY POSE. HipsAction drives all 153 bones across 80 frames,
# so a pose set here is silently replaced the moment the depsgraph evaluates the action.
if rig.animation_data and rig.animation_data.action:
    act = rig.animation_data.action
    act.use_fake_user = True
    rig.animation_data.action = None
    log("TPOSE unlinked action %r (kept in the file with a fake user)" % act.name)

M3 = rig.matrix_world.to_3x3()
M3inv = M3.inverted()
log("TPOSE rig=%r bones=%d" % (rig.name, len(rig.data.bones)))

if not opts.no_clear and not opts.dry_run:
    cleared = 0
    for pb in rig.pose.bones:
        if (pb.location.length > 1e-9
                or abs(pb.rotation_quaternion.w - 1.0) > 1e-9
                or Vector(pb.rotation_quaternion[1:]).length > 1e-9
                or (Vector(pb.scale) - Vector((1.0, 1.0, 1.0))).length > 1e-9):
            cleared += 1
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()
    log("TPOSE cleared pose on %d bone(s) that were away from rest" % cleared)


def level(bone_name):
    """Rotate a pose bone so its direction is `target-angle` below horizontal, in WORLD space."""
    pb = rig.pose.bones.get(bone_name)
    if pb is None:
        log("TPOSE   %-24s MISSING" % bone_name)
        return False

    d_arm = (pb.tail - pb.head)
    if d_arm.length < 1e-9:
        log("TPOSE   %-24s zero length" % bone_name)
        return False
    d_world = (M3 @ d_arm).normalized()
    below = math.degrees(math.asin(max(-1.0, min(1.0, -d_world.z))))

    flat = Vector((d_world.x, d_world.y, 0.0))
    if flat.length < 1e-9:
        log("TPOSE   %-24s points straight down; cannot level" % bone_name)
        return False
    flat = flat.normalized()

    # TARGET-ANGLE: tilt the horizontal direction DOWN by the requested angle, rotating about
    # the horizontal axis perpendicular to it. Z.cross(flat) points the rotation the way that
    # lowers the arm -- the opposite order raises it, which would pose the arms to +19.7 deg
    # instead of -19.7.
    if abs(opts.target_angle) < 1e-6:
        target = flat
    else:
        axis = Vector((0.0, 0.0, 1.0)).cross(flat)
        if axis.length < 1e-9:
            log("TPOSE   %-24s horizontal direction degenerate; using level target" % bone_name)
            target = flat
        else:
            target = (Matrix.Rotation(math.radians(opts.target_angle), 3, axis.normalized()) @ flat)
            target.normalize()

    R_world = d_world.rotation_difference(target).to_matrix().to_4x4()
    # Pose-bone matrices live in ARMATURE space, so the world rotation is conjugated into it.
    R_arm = (M3inv @ R_world.to_3x3() @ M3).to_4x4()

    log("TPOSE   %-24s %+6.2f deg below horizontal -> rotating %.2f deg"
        % (bone_name, below, math.degrees(d_world.angle(target))))

    if opts.dry_run:
        return True
    # SET THE LOCAL BASIS, NOT pb.matrix. Assigning `pose_bone.matrix` read back correctly
    # in-session but left rotation_quaternion at identity through the save. The basis is
    # expressed relative to the bone's REST orientation, so the armature-space rotation is
    # conjugated by it:  basis = B^-1 . R_armature . B   where B = bone.matrix_local.
    B = pb.bone.matrix_local.to_3x3()
    R_local = B.inverted() @ R_arm.to_3x3() @ B
    pb.rotation_mode = "QUATERNION"
    pb.rotation_quaternion = R_local.to_quaternion()
    bpy.context.view_layer.update()
    return True


for side in ("Left", "Right"):
    level("%s%s" % (side, opts.bone_suffix))
if opts.also_forearm:
    for side in ("Left", "Right"):
        level("%s%s" % (side, opts.forearm_suffix))

# Objects that must NOT follow the rig while it is posed.
frozen = []
for name in [n.strip() for n in opts.freeze_objects.split(",") if n.strip()]:
    target_obj = bpy.data.objects.get(name)
    if target_obj is None or target_obj.type != "MESH":
        log("TPOSE freeze: no mesh %r" % name)
        continue
    for mod in target_obj.modifiers:
        if mod.type == "ARMATURE" and mod.show_viewport:
            mod.show_viewport = False
            frozen.append("%s:%s" % (name, mod.name))
if frozen:
    bpy.context.view_layer.update()
    log("TPOSE disabled armature modifiers on: %s" % ", ".join(frozen))

if opts.dry_run:
    log("TPOSE dry-run: nothing changed")
    print("DONE_TPOSE")
    raise SystemExit(0)

# ---------------------------------------------------------------- verification
# Read the DEFORMED MESH, not the bones. The bones said 19.70 deg all along while the mesh
# never moved, so a bone-only check cannot distinguish a working pose from a broken one.
for side in ("Left", "Right"):
    pb = rig.pose.bones.get("%s%s" % (side, opts.bone_suffix))
    if pb is None:
        continue
    d = (M3 @ (pb.tail - pb.head)).normalized()
    log("TPOSE %-5s bone now %+6.2f deg below horizontal  dir=(%+.3f, %+.3f, %+.3f)"
        % (side, math.degrees(math.asin(max(-1.0, min(1.0, -d.z)))), d.x, d.y, d.z))

mesh_obj = bpy.data.objects.get(opts.mesh)
verification = {}
if mesh_obj is None or mesh_obj.type != "MESH":
    log("TPOSE WARNING: no mesh %r to verify against" % opts.mesh)
else:
    group_index = {g.name: g.index for g in mesh_obj.vertex_groups}

    def centroid_of(group_name, coords):
        gi = group_index.get(group_name)
        if gi is None:
            return None
        idx = [v.index for v in mesh_obj.data.vertices
               if any(g.group == gi and g.weight > 0.0 for g in v.groups)]
        if not idx:
            return None
        acc = Vector((0.0, 0.0, 0.0))
        for i in idx:
            acc += coords[i]
        return acc / len(idx), len(idx)

    dg = bpy.context.evaluated_depsgraph_get()
    dg.update()
    baked = bpy.data.meshes.new_from_object(mesh_obj.evaluated_get(dg))
    posed_world = [mesh_obj.matrix_world @ v.co for v in baked.vertices]
    rest_world = [mesh_obj.matrix_world @ v.co for v in mesh_obj.data.vertices]
    bpy.data.meshes.remove(baked)

    for side in ("Left", "Right"):
        anchor = centroid_of("%s%s" % (side, opts.shoulder_suffix), posed_world)
        tip = centroid_of("%sHand" % side, posed_world)
        rest_tip = centroid_of("%sHand" % side, rest_world)
        if not anchor or not tip:
            continue
        a, b = anchor[0], tip[0]
        d = b - a
        ang = math.degrees(math.asin(max(-1.0, min(1.0, -d.normalized().z))))
        entry = {
            "anchor_verts": anchor[1],
            "hand_verts": tip[1],
            "arm_angle_below_horizontal_deg": round(ang, 3),
            "hand_centroid": [round(c, 5) for c in b],
            "hand_moved_m": round((b - rest_tip[0]).length, 5) if rest_tip else None,
        }
        verification[side] = entry
        log("TPOSE %-5s MESH shoulder->hand %+6.2f deg below horizontal, hand moved %.4f m"
            % (side, ang, entry["hand_moved_m"] or 0.0))

    moved = [(posed_world[i] - rest_world[i]).length
             for i in range(min(len(posed_world), len(rest_world)))]
    stats = {
        "vertices": len(moved),
        "moved_over_1cm": sum(1 for d in moved if d > 0.01),
        "moved_over_5cm": sum(1 for d in moved if d > 0.05),
        "max_move_m": round(max(moved), 5) if moved else 0.0,
    }
    verification["movement"] = stats
    log("TPOSE MESH %d/%d vertices moved >1 cm, max %.4f m"
        % (stats["moved_over_1cm"], stats["vertices"], stats["max_move_m"]))

    # The arm-angle measurement needs a shoulder group and a HAND group. A garment has no
    # hand geometry, so on a T-shirt both lookups come back empty and an arm-angle-only
    # gate reports a working pose as a failure -- measured on Shirt_Real, which had moved
    # 1200 of its 3086 vertices by up to 0.195 m when it was declared to have not moved.
    measured = bool(verification.get("Left") or verification.get("Right"))
    if not measured:
        if stats["moved_over_1cm"] == 0:
            raise SystemExit("TPOSE FAILED: the pose did not reach the mesh "
                             "(no vertex moved >1 cm and no arm groups to measure)")
        log("TPOSE note: no %s/Hand groups on %r, so the arm angle could not be measured; "
            "passing on movement alone (%d vertices moved)"
            % (opts.shoulder_suffix, opts.mesh, stats["moved_over_1cm"]))

target = opts.out or opts.file
bpy.ops.wm.save_as_mainfile(filepath=target, compress=True)
log("TPOSE SAVED %s (%.1f MB)" % (target, os.path.getsize(target) / 1024 / 1024))
if opts.report:
    with open(opts.report.replace(".txt", ".json"), "w") as fh:
        json.dump(verification, fh, indent=2)
print("DONE_TPOSE")
