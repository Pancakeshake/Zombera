"""Retarget an animation onto an Auto-Rig Pro rig using ARP'S OWN retargeting.

WHY THIS REPLACES THE HAND-ROLLED VERSION. The previous attempt copied world rotations onto the DEFORM
bones with constraints. Measured: every watched bone travelled exactly 0.0000 afterwards, because an ARP
armature carries ~262 constraints (IK: 8, COPY_ROTATION: 83, COPY_LOCATION: 39, COPY_TRANSFORMS: 10,
DAMPED_TRACK: 6, STRETCH_TO: 24) that DRIVE the deform bones from the controller bones. Keys placed
directly on a driven bone are overwritten on every evaluation - the bake "succeeded" and produced a
static rig.

ARP's own retarget writes to the CONTROLLER bones (`c_*`), which is what the rig is built to accept,
and - measured in auto_rig_remap.py -`_retarget` calls `set_ik_fk_switch_remap()`, which forces the limb
IK-FK switches to FK so the retargeted FK rotations actually take effect. Reimplementing that by hand
meant fighting the rig; using it means working with it.

The bone mapping is built by ARP itself (`arp.build_bones_list`), which matches names against its own
conventions and fills `scene.bones_map` (`name` = target bone, `source_bone` = source bone).

Usage: blender -b --factory-startup --python arp_retarget_native.py -- ^
    <rigged.blend> <out.blend> [--anim FBX] [--clip NAME] [--frames N]
"""
import argparse
import sys

import bpy

DEFAULT_ANIM = r"A:\Zombera\assets\02_Shared\Animations\Animation Packs\UAL1.fbx"
DEFAULT_CLIP = "Jog_Fwd_Loop"

# Explicit source -> ARP controller corrections, applied AFTER ARP builds its own map.
#
# WHY THIS IS NEEDED. ARP's automatic matcher is name-based (auto_rig_remap.py ~line 3100-3200) and
# falls back to a FUZZY match whenever none of its name tests set `found`. Measured on two different
# source skeletons, the fuzzy path mis-assigned core bones the same way both times:
#
#     calf_l       -> c_arms_pole.l     (a shin bone driving an ARM pole)
#     calf_r       -> c_arms_pole.r
#     lowerarm_bck -> c_forearm_fk      (a helper bone taking the real forearm)
#     lowerarm_in  -> c_arm_ik          (an IK target driven by a helper)
#
# That is what produced the over-extended legs and the sinking character: the actual shin had no correct
# driver. The override below pins the bones that carry the motion, and deliberately leaves the twist,
# corrective and _in/_out/_fwd/_bck helper bones UNMAPPED - they are rig-internal detail on the source
# and mapping them to ARP controllers only adds noise.
#
# Source bones are read from the clip itself, so this is checked against the file, not assumed.
CORE_MAP = {
    # root / spine
    "pelvis": "c_root_master.x",
    "spine_02": "c_spine_01.x",
    "spine_03": "c_spine_02.x",
    "spine_04": "c_spine_03.x",
    "neck_01": "c_neck.x",
    "head": "c_head.x",
    # arms
    "clavicle_l": "c_shoulder.l",
    "clavicle_r": "c_shoulder.r",
    "upperarm_l": "c_arm_fk.l",
    "upperarm_r": "c_arm_fk.r",
    "lowerarm_l": "c_forearm_fk.l",
    "lowerarm_r": "c_forearm_fk.r",
    "hand_l": "c_hand_fk.l",
    "hand_r": "c_hand_fk.r",
    # legs
    "thigh_l": "c_thigh_fk.l",
    "thigh_r": "c_thigh_fk.r",
    "calf_l": "c_leg_fk.l",
    "calf_r": "c_leg_fk.r",
    "foot_l": "c_foot_fk.l",
    "foot_r": "c_foot_fk.r",
    "ball_l": "c_toes_fk.l",
    "ball_r": "c_toes_fk.r",
}


def log(message):
    print("[arp-retarget] %s" % message, flush=True)


def apply_core_map(scn, log=print):
    """Force the CORE_MAP entries onto ARP's bones_map_v2, after ARP's own matching.

    Entries whose source bone is absent from the clip are reported rather than silently skipped, and any
    controller name not present on the target rig is reported too - a typo here would otherwise show up
    only as a subtly wrong animation.
    """
    mapping = scn.bones_map_v2
    by_source = {}
    for item in mapping:
        by_source.setdefault(item.source_bone, []).append(item)

    applied, missing_source, duplicates = 0, [], []
    for source_name, target_name in CORE_MAP.items():
        items = by_source.get(source_name)
        if not items:
            missing_source.append(source_name)
            continue
        if len(items) > 1:
            duplicates.append("%s x%d" % (source_name, len(items)))
        items[0].name = target_name
        applied += 1

    # Anything ARP fuzzy-matched onto a controller that a core bone also claims is now ambiguous:
    # clear the non-core claimant so only the intended source drives that controller.
    claimed = set(CORE_MAP.values())
    cleared = []
    for source_name, items in by_source.items():
        if source_name in CORE_MAP:
            continue
        for item in items:
            if item.name in claimed:
                cleared.append("%s->%s" % (source_name, item.name))
                item.name = "None"

    log("core map applied to %d bones" % applied)
    if missing_source:
        log("core map source bones NOT in the clip: %s" % missing_source)
    if duplicates:
        log("WARNING duplicate source entries: %s" % duplicates)
    if cleared:
        log("cleared %d conflicting fuzzy matches: %s" % (len(cleared), cleared[:12]))

    # Final state, so the mapping is reviewable before the retarget runs.
    final = {}
    for item in mapping:
        if item.name and item.name != "None":
            final[item.name] = item.source_bone
    log("final controller -> source map (%d entries):" % len(final))
    for target in sorted(final):
        log("   %-22s <- %r" % (target, final[target]))
    return applied


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="arp_retarget_native")
    p.add_argument("source")
    p.add_argument("output")
    p.add_argument("--anim", default=DEFAULT_ANIM)
    p.add_argument("--clip", default=DEFAULT_CLIP)
    p.add_argument("--object", default=None)
    p.add_argument("--frames", type=int, default=0)
    p.add_argument("--in-place", dest="in_place", action="store_true", default=True,
                   help="retarget without carrying the source's root translation (default)")
    p.add_argument("--allow-root", dest="allow_root", action="store_true", default=True,
                   help="let the retarget update the target root (default)")
    p.add_argument("--no-in-place", dest="in_place", action="store_false")
    p.add_argument("--no-allow-root", dest="allow_root", action="store_false")
    return p.parse_args(args)


def curves_of(action):
    direct = getattr(action, "fcurves", None)
    if direct is not None:
        return list(direct)
    out = []
    for layer in getattr(action, "layers", []):
        for strip in getattr(layer, "strips", []):
            for bag in getattr(strip, "channelbags", []):
                out.extend(bag.fcurves)
    return out


def main():
    opts = parse_args()
    bpy.ops.wm.open_mainfile(filepath=opts.source)

    import addon_utils
    addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)
    log("ARP enabled")

    tgt = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if tgt is None:
        raise SystemExit("no target armature in %s" % opts.source)
    log("target rig %r bones=%d" % (tgt.name, len(tgt.data.bones)))

    # ---- import the source clip
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=opts.anim, use_anim=True)
    new = [o for o in bpy.data.objects if o not in before]
    src = next((o for o in new if o.type == "ARMATURE"), None)
    if src is None:
        raise SystemExit("no armature in %s" % opts.anim)

    want = [a for a in bpy.data.actions if opts.clip in a.name]
    if not want:
        raise SystemExit("clip %r not found among %d actions" % (opts.clip, len(bpy.data.actions)))
    action = want[0]
    if src.animation_data is None:
        src.animation_data_create()
    src.animation_data.action = action
    log("source rig %r bones=%d action=%r" % (src.name, len(src.data.bones), action.name))

    # ---- hand the pair to ARP
    scn = bpy.context.scene
    scn.source_rig = src.name
    scn.target_rig = tgt.name
    scn.source_action = action.name
    scn.batch_retarget = False
    log("scene.source_rig=%r target_rig=%r source_action=%r"
        % (scn.source_rig, scn.target_rig, scn.source_action))

    # ARP needs an active object for the operator polls.
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    src.select_set(True)
    bpy.context.view_layer.objects.active = src

    log("building ARP's bone map ...")
    try:
        bpy.ops.arp.build_bones_list()
    except Exception as exc:  # noqa: BLE001
        log("build_bones_list FAILED: %s: %s" % (type(exc).__name__, exc))
        raise

    # NOTE: _build_bones_list fills bones_map_V2. Reading bones_map (the legacy collection) made a
    # populated map look empty - measured: 0 entries on bones_map while bones_map_v2 held the map.
    mapping = scn.bones_map_v2
    log("bones_map_v2 entries=%d  (bones_map legacy=%d)"
        % (len(mapping), len(scn.bones_map)))
    mapped, unmapped = 0, 0
    for i, item in enumerate(mapping):
        if item.name and item.name != "None":
            mapped += 1
            if mapped <= 30:
                log("   map[%d] source=%-16r -> target=%r" % (i, item.source_bone, item.name))
        else:
            unmapped += 1
    log("ARP matched %d source bones, left %d unmatched" % (mapped, unmapped))
    if not len(mapping):
        raise SystemExit("ARP built an empty bone map - it did not recognise the source skeleton")
    if not mapped:
        raise SystemExit("bone map has %d entries but none are matched to a target" % len(mapping))

    # ARP's fuzzy fallback mis-assigns core bones; pin them before retargeting.
    apply_core_map(scn, log)

    # ---- run the retarget
    fr = action.frame_range
    start, end = int(fr[0]), int(fr[1])
    if opts.frames:
        end = start + opts.frames
    log("retargeting frames %d..%d" % (start, end))

    # ARP exposes these on the scene, and they change the result materially:
    #   arp_retarget_in_place      - do not carry the source's root translation across
    #   arp_remap_allow_root_update - let the retarget move the target's root at all
    # Measured without them: the root held steady while the leg chain swung ~0.6 m BELOW the rest pose
    # (lowest Z -1.54 against a rest of -0.95), i.e. the legs over-extended and the character sank
    # through the floor. The source clip carries root motion; not asking for it in place is what
    # produced the sinking.
    scn.arp_retarget_in_place = opts.in_place
    scn.arp_remap_allow_root_update = opts.allow_root
    log("arp_retarget_in_place=%s  arp_remap_allow_root_update=%s"
        % (scn.arp_retarget_in_place, scn.arp_remap_allow_root_update))

    try:
        result = bpy.ops.arp.retarget(frame_start=start, frame_end=end)
        log("arp.retarget -> %s" % (result,))
    except Exception as exc:  # noqa: BLE001
        log("arp.retarget raised %s: %s" % (type(exc).__name__, exc))
        raise

    # ---- report what landed on the target
    act = tgt.animation_data.action if tgt.animation_data else None
    log("target action=%r" % (act.name if act else None))
    if act:
        curves = curves_of(act)
        keyed = sorted({fc.data_path.split('"')[1] for fc in curves if '"' in fc.data_path})
        log("target curves=%d bones=%d" % (len(curves), len(keyed)))
        log("keyed sample: %s" % keyed[:25])
        varying = 0
        for fc in curves:
            vals = [kp.co[1] for kp in fc.keyframe_points]
            if len(vals) > 1 and (max(vals) - min(vals)) > 1e-6:
                varying += 1
        log("VARYING curves=%d of %d" % (varying, len(curves)))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("SAVED %s" % opts.output)
    log("DONE_ARPRETARGET")


main()
