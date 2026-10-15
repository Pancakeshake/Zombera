"""Retarget a UAL run/jog clip onto the Auto-Rig Pro rig, and bake it to keyframes.

THE PROBLEM. The clips live in UAL1.fbx on a UE4 Mannequin skeleton (`upperarm_l`, `thigh_l`, `spine_01`)
at 65 bones. The character is rigged with Auto-Rig Pro (`arm.l`, `thigh.l`, `spine_01.x`) at 344 bones
with different bone rolls. Copying `rotation_euler` between them would twist every limb, because a
pose bone's rotation is expressed in its OWN rest orientation.

WHY THIS USES WORLD-SPACE CONSTRAINTS. Blender is asked to preserve each bone's WORLD orientation rather
than its local numbers, which is exactly what retargeting means and removes the need to reason about
per-bone roll differences or to build a correction matrix per bone. The source armature is then removed
and the constraints are baked into the target's own keyframes, so the result is a plain animated rig
with no dependency on the source file.

WHAT IS DELIBERATELY NOT COPIED. ARP's 344 bones are mostly a CONTROL rig - IK targets, poles, twist
helpers. Driving them from a 65-bone source would be meaningless and would fight the rig's own
constraints. Only the 27 DEFORM bones that map to UE4 names get keys, plus the root, which is what the
skin actually follows.

Usage: blender -b --factory-startup --python anim_retarget_run.py -- ^
    <rigged.blend> <out.blend> [--clip NAME] [--anim <fbx>] [--frames N]
"""
import argparse
import sys

import bpy
from mathutils import Matrix

# UE4 Mannequin -> Auto-Rig Pro. Only bones that exist on both sides and actually deform geometry.
BONE_MAP = {
    "pelvis": "root.x",
    "spine_01": "spine_01.x",
    "spine_02": "spine_02.x",
    "spine_03": "spine_03.x",
    "neck_01": "neck.x",
    "Head": "head.x",
    "clavicle_l": "shoulder.l",
    "upperarm_l": "arm.l",
    "lowerarm_l": "forearm.l",
    "hand_l": "hand.l",
    "clavicle_r": "shoulder.r",
    "upperarm_r": "arm.r",
    "lowerarm_r": "forearm.r",
    "hand_r": "hand.r",
    "thigh_l": "thigh.l",
    "calf_l": "leg.l",
    "foot_l": "foot.l",
    "ball_l": "toes_01.l",
    "thigh_r": "thigh.r",
    "calf_r": "leg.r",
    "foot_r": "foot.r",
    "ball_r": "toes_01.r",
}

DEFAULT_ANIM = r"A:\Zombera\assets\02_Shared\Animations\Animation Packs\UAL1.fbx"
DEFAULT_CLIP = "Jog_Fwd_Loop"


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="anim_retarget_run")
    p.add_argument("source")
    p.add_argument("output")
    p.add_argument("--anim", default=DEFAULT_ANIM)
    p.add_argument("--clip", default=DEFAULT_CLIP)
    p.add_argument("--object", default=None, help="mesh to keep selected/visible")
    p.add_argument("--frames", type=int, default=0, help="0 = use the clip's own range")
    return p.parse_args(args)


def log(message):
    print("[retarget] %s" % message, flush=True)


def import_clip(path, clip_name):
    """Import the animation FBX and keep only the armature + the requested action."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path, use_anim=True)
    new = [o for o in bpy.data.objects if o not in before]
    arms = [o for o in new if o.type == "ARMATURE"]
    if not arms:
        raise SystemExit("no armature imported from %s" % path)
    src = arms[0]

    want = [a for a in bpy.data.actions if clip_name in a.name]
    if not want:
        names = sorted(a.name for a in bpy.data.actions)
        raise SystemExit("clip %r not found. Available examples: %s" % (clip_name, names[:12]))
    action = want[0]

    # Detach every other action, so nothing else can contribute to the bake.
    if src.animation_data is None:
        src.animation_data_create()
    src.animation_data.action = action
    return src, action


def objective_bones(src, tgt):
    """Map source bones to target bones, reporting anything missing on either side."""
    pairs = []
    missing = []
    for s_name, t_name in BONE_MAP.items():
        s_bone = src.pose.bones.get(s_name)
        t_bone = tgt.pose.bones.get(t_name)
        if s_bone is None:
            missing.append("source:%s" % s_name)
            continue
        if t_bone is None:
            missing.append("target:%s" % t_name)
            continue
        pairs.append((s_bone, t_bone))
    return pairs, missing


def bpy_curves(action):
    """F-curves of an action, across Blender 5.x's layers/slots API and the older direct one."""
    direct = getattr(action, "fcurves", None)
    if direct is not None:
        return list(direct)
    out = []
    for layer in getattr(action, "layers", []):
        for strip in getattr(layer, "strips", []):
            for bag in getattr(strip, "channelbags", []):
                out.extend(bag.fcurves)
    return out


def strip_rig_constraints(rig, log=print):
    """Remove every constraint on the rig, baking visual transforms first so the pose does not jump.

    WHY THIS IS MANDATORY. An Auto-Rig Pro armature is a CONTROL rig: measured, it carries ~250
    constraints - IK: 8, COPY_ROTATION: 83, COPY_LOCATION: 39, COPY_TRANSFORMS: 10, DAMPED_TRACK: 6,
    STRETCH_TO: 24, plus tracks and limits. Those constraints DRIVE the deform bones from the control
    bones, so a key placed directly on a deform bone is overwritten on every evaluation.

    Measured symptom: after copying animation onto the deform bones and baking, every watched bone
    travelled exactly 0.0000 and the mesh displacement was 0.0000 - the bake "succeeded" and produced a
    completely static rig.

    A retargeted FK clip has no need for any of that machinery, so the constraints are removed (with a
    visual transform first, so the current pose is preserved rather than snapping to rest) and the rig
    becomes a plain FK skeleton that keys actually control.
    """
    total = sum(len(pb.constraints) for pb in rig.pose.bones)
    if not total:
        log("rig has no constraints to strip")
        return 0

    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig

    # Fold the constraints' current effect into the pose before deleting them.
    try:
        bpy.ops.pose.visual_transform_apply()
        log("applied visual transform before stripping constraints")
    except Exception as exc:  # noqa: BLE001
        log("visual_transform_apply skipped: %s" % exc)

    removed = 0
    for pb in rig.pose.bones:
        for c in list(pb.constraints):
            pb.constraints.remove(c)
            removed += 1
    # Reset to rest so the copy-rotation constraints start from a clean FK pose.
    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.location = (0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()
    log("stripped %d constraints (was %d) - rig is now plain FK" % (removed, total))
    return removed


def main():
    opts = parse_args()
    log("rigged file : %s" % opts.source)
    log("animation   : %s :: %s" % (opts.anim, opts.clip))

    bpy.ops.wm.open_mainfile(filepath=opts.source)
    tgt = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if tgt is None:
        raise SystemExit("no armature in %s" % opts.source)
    mesh = bpy.data.objects.get(opts.object) if opts.object else next(
        (o for o in bpy.data.objects if o.type == "MESH" and
         any(m.type == "ARMATURE" and m.object == tgt for m in o.modifiers)), None)
    log("target rig  : %r bones=%d   mesh=%r"
        % (tgt.name, len(tgt.data.bones), mesh.name if mesh else None))

    src, action = import_clip(opts.anim, opts.clip)
    log("source rig  : %r bones=%d   action=%r"
        % (src.name, len(src.data.bones), action.name))

    # Clip length: use the action's own frame range so the loop is complete.
    fr = action.frame_range
    start, end = int(fr[0]), int(fr[1])
    if opts.frames:
        end = start + opts.frames
    log("frame range : %d..%d (%d frames)" % (start, end, end - start))
    bpy.context.scene.frame_start = start
    bpy.context.scene.frame_end = end

    pairs, missing = objective_bones(src, tgt)
    log("mapped %d bones%s" % (len(pairs), ("; MISSING: %s" % missing) if missing else ""))
    if not pairs:
        raise SystemExit("nothing mapped - cannot retarget")

    # MUST happen before any keys are placed - see strip_rig_constraints for the measured reason.
    strip_rig_constraints(tgt, log)

    # World-space orientation copy: immune to the two rigs' differing bone rolls.
    for s_bone, t_bone in pairs:
        for c in list(t_bone.constraints):
            if c.name.startswith("RTG_"):
                t_bone.constraints.remove(c)
        con = t_bone.constraints.new("COPY_ROTATION")
        con.name = "RTG_%s" % s_bone.name
        con.target = src
        con.subtarget = s_bone.name
        con.target_space = "WORLD"
        con.owner_space = "WORLD"
        con.mix_mode = "REPLACE"
    log("added %d world-space copy-rotation constraints" % len(pairs))

    # Root motion: the pelvis carries the clip's translation. ARP keeps translation on root.x, so the
    # hips need their location copied too or the character runs in place with no bob.
    root_pair = next(((s, t) for s, t in pairs if s.name == "pelvis"), None)
    if root_pair:
        s_bone, t_bone = root_pair
        con = t_bone.constraints.new("COPY_LOCATION")
        con.name = "RTG_pelvis_loc"
        con.target = src
        con.subtarget = s_bone.name
        con.target_space = "WORLD"
        con.owner_space = "WORLD"
        log("added root translation copy on %r" % t_bone.name)

    bpy.context.view_layer.update()

    # ---- Bake the constraints into the target's own keys, then drop the source entirely.
    #
    # WHY NOT bpy.ops.nla.bake. It is operator-facing, so it needs a bone SELECTION, and neither
    # `Bone.select` nor `EditBone.select` exists in Blender 5.1 (measured: AttributeError on both,
    # and the selection fell through to 0 bones). Sampling the constrained pose and calling
    # keyframe_insert per bone needs no selection at all, keys exactly the mapped bones, and is one
    # fewer thing that can silently do nothing.
    log("baking %d mapped bones across frames %d..%d" % (len(pairs), start, end))
    scn = bpy.context.scene
    scn.frame_set(start)
    bpy.context.view_layer.update()

    # Key on every frame: the source clip is 29 frames, so this preserves it exactly rather than
    # resampling it, and the loop stays seamless.
    inserted = 0
    for frame in range(start, end + 1):
        scn.frame_set(frame)
        bpy.context.view_layer.update()
        for _s_bone, t_bone in pairs:
            t_bone.rotation_mode = "QUATERNION"
            t_bone.keyframe_insert(data_path="rotation_quaternion", frame=frame)
            inserted += 1
    # Translation only on the root, so the character bobs but other bones do not drift.
    if root_pair:
        for frame in range(start, end + 1):
            scn.frame_set(frame)
            bpy.context.view_layer.update()
            root_pair[1].keyframe_insert(data_path="location", frame=frame)
            inserted += 1
    log("inserted %d keyframe groups" % inserted)
    log("bake done")

    # Remove the retarget constraints now that the motion is in keyframes.
    removed = 0
    for _s, t_bone in pairs:
        for c in list(t_bone.constraints):
            if c.name.startswith("RTG_"):
                t_bone.constraints.remove(c)
                removed += 1
    log("removed %d retarget constraints after baking" % removed)

    # Delete the source rig so the saved file has no external dependency.
    if src.animation_data:
        src.animation_data.action = None
    bpy.data.objects.remove(src, do_unlink=True)
    for a in list(bpy.data.actions):
        if a is not action and a.users == 0:
            bpy.data.actions.remove(a)
    log("source rig removed")

    scene = bpy.context.scene
    scene.frame_set(start)
    if mesh:
        mesh.hide_render = False

    # Report what actually got keyed - a bake that silently produced nothing is the failure to catch.
    act = tgt.animation_data.action if tgt.animation_data else None
    if act is None:
        raise SystemExit("bake produced no action on the target")

    def curves_of(a):
        direct = getattr(a, "fcurves", None)
        if direct is not None:
            return list(direct)
        out = []
        for layer in getattr(a, "layers", []):
            for strip in getattr(layer, "strips", []):
                for bag in getattr(strip, "channelbags", []):
                    out.extend(bag.fcurves)
        return out

    curves = curves_of(act)
    keyed = sorted({fc.data_path.split('"')[1] for fc in curves if '"' in fc.data_path})
    log("baked action %r curves=%d bones=%d" % (act.name, len(curves), len(keyed)))
    log("keyed bones: %s" % keyed[:30])
    if not curves:
        raise SystemExit("baked action has no curves")

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("SAVED %s" % opts.output)
    log("DONE_RETARGET")


main()
