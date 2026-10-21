"""Retarget with ONLY the core deform bones mapped - no fingers, no twist/corrective helpers.

Isolates whether the gross mesh deformation comes from the extra mappings. Matching all 65 source bones
(including 27 finger bones) produced a mesh of the right size but grossly deformed; ARP's finger
controllers expect their own base/tip convention, so Mixamo/UE-style finger keys drive them wrongly. The
hand stays rigid, which is the right trade for a zombie anyway.

Usage: blender -b --factory-startup --python arp_retarget_coreonly.py -- <rigged.blend> <out.blend> ^
           <anim.fbx> <clip> [--keep-open] [--frames N]

--keep-open requires a GUI Blender (no --background). The script then defers one timer tick, runs the
retarget, sets the timeline to the clip's own frame range, and STARTS PLAYBACK, so the result is looping
on screen when the window comes up.
"""
import argparse
import contextlib
import importlib.util
import os
import sys

import bpy

DEFAULT_ANIM = (r"A:\Zombera\Assets\02_Shared\Animations\ZombieFemaleAnimations"
                r"\Art\Animations\ZombieFemale_Run01ForwardInPlace.FBX")
DEFAULT_CLIP = "Base Layer"

CORE_MAP = {
    "pelvis": "c_root_master.x",
    "spine_02": "c_spine_01.x",
    "spine_03": "c_spine_02.x",
    "spine_04": "c_spine_03.x",
    "neck_01": "c_neck.x",
    "head": "c_head.x",
    "clavicle_l": "c_shoulder.l",
    "clavicle_r": "c_shoulder.r",
    "upperarm_l": "c_arm_fk.l",
    "upperarm_r": "c_arm_fk.r",
    "lowerarm_l": "c_forearm_fk.l",
    "lowerarm_r": "c_forearm_fk.r",
    "hand_l": "c_hand_fk.l",
    "hand_r": "c_hand_fk.r",
    "thigh_l": "c_thigh_fk.l",
    "thigh_r": "c_thigh_fk.r",
    "calf_l": "c_leg_fk.l",
    "calf_r": "c_leg_fk.r",
    "foot_l": "c_foot_fk.l",
    "foot_r": "c_foot_fk.r",
    "ball_l": "c_toes_fk.l",
    "ball_r": "c_toes_fk.r",
}


def log(m):
    print("[core-only] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="arp_retarget_coreonly")
    p.add_argument("rigged")
    p.add_argument("output")
    p.add_argument("--anim", default=DEFAULT_ANIM)
    p.add_argument("--clip", default=None)
    p.add_argument("--keep-open", action="store_true")
    p.add_argument("--frames", type=int, default=0)
    p.add_argument("rest", nargs="*", help=argparse.SUPPRESS)
    opts = p.parse_args(args)

    # A clip name containing a space ("Base Layer") arrives split into several argv entries when the
    # command is launched through a wrapper - measured twice: "unrecognized arguments: Layer". Named
    # flags cannot be split this way, so accept the clip either way and drop the fragments.
    if opts.clip is None and opts.rest:
        opts.clip = " ".join(opts.rest)
    elif opts.rest:
        opts.clip = "%s %s" % (opts.clip, " ".join(opts.rest))
    if not opts.clip:
        opts.clip = DEFAULT_CLIP
    return opts


@contextlib.contextmanager
def ui_context():
    """A context carrying window/screen/area/region and an active object.

    MEASURED, twice: the FBX importer calls bpy.ops.object.mode_set internally and dies with
    "Operator bpy.ops.object.mode_set.poll() Context missing active object" when run from a bare timer
    callback - even after setting view_layer.objects.active explicitly, and even once the window reports
    ready. Running inside temp_override with the window's real VIEW_3D area and WINDOW region is the
    established fix (the same one the quad-remesh and ARP-rig scripts use).
    """
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    if window is None:
        raise RuntimeError("no Blender window available")
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=screen, area=area, region=region):
        yield


def ensure_active_object():
    """Guarantee an active object before importing - the importer's mode_set needs one."""
    if bpy.context.view_layer.objects.active is not None:
        return True
    for o in bpy.context.view_layer.objects:
        if o.type in {"MESH", "ARMATURE"}:
            o.select_set(True)
            bpy.context.view_layer.objects.active = o
            log("set %r active before import (none was active)" % o.name)
            return True
    return False


def run(opts):
    bpy.ops.wm.open_mainfile(filepath=opts.rigged)
    import addon_utils
    addon_utils.enable("bl_ext.user_default.auto_rig_pro", default_set=True, persistent=True)

    ensure_active_object()

    tgt = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    before = set(bpy.data.objects)
    with ui_context():
        bpy.ops.import_scene.fbx(filepath=opts.anim, use_anim=True)
    src = next(o for o in bpy.data.objects if o not in before and o.type == "ARMATURE")
    want = [a for a in bpy.data.actions if opts.clip in a.name]
    if not want:
        raise SystemExit("clip %r not found" % opts.clip)
    action = want[0]
    if src.animation_data is None:
        src.animation_data_create()
    src.animation_data.action = action
    log("source %r bones=%d  target %r bones=%d  clip=%r"
        % (src.name, len(src.data.bones), tgt.name, len(tgt.data.bones), action.name))

    scn = bpy.context.scene
    scn.source_rig = src.name
    scn.target_rig = tgt.name
    scn.source_action = action.name
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    src.select_set(True)
    bpy.context.view_layer.objects.active = src

    # ARP's operator polls read context.active_object, which a bare timer callback does not provide -
    # measured: "AttributeError: 'Context' object has no attribute 'active_object'" from
    # auto_rig_remap.py line 1396. Every ARP operator call therefore runs inside the ui_context override.
    with ui_context():
        bpy.ops.arp.build_bones_list()
    mapping = scn.bones_map_v2
    log("ARP produced %d map entries" % len(mapping))

    source_present = {i.source_bone for i in mapping}
    cleared = applied = 0
    for item in mapping:
        if item.source_bone in CORE_MAP:
            item.name = CORE_MAP[item.source_bone]
            applied += 1
        elif item.name and item.name != "None":
            item.name = "None"
            cleared += 1
    missing = [k for k in CORE_MAP if k not in source_present]
    log("applied %d core mappings, cleared %d others, missing sources=%s"
        % (applied, cleared, missing))

    fr = action.frame_range
    start, end = int(fr[0]), int(fr[1])
    if opts.frames:
        end = start + opts.frames
    scn.arp_retarget_in_place = True
    log("retargeting %d..%d with %d mapped bones" % (start, end, applied))
    with ui_context():
        result = bpy.ops.arp.retarget(frame_start=start, frame_end=end)
    log("arp.retarget -> %s" % (result,))

    # The source rig has served its purpose; hide it so only the character is visible.
    src.hide_render = True
    src.hide_viewport = False

    act = tgt.animation_data.action if tgt.animation_data else None
    log("target action %r" % (act.name if act else None))

    # Put the timeline on the clip's own range, otherwise the scene's 1..250 makes the loop look static
    # for most of its length.
    scn.frame_start = start
    scn.frame_end = end
    scn.frame_set(start)
    log("scene frame range set to %d..%d" % (start, end))

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("SAVED %s" % opts.output)

    if opts.keep_open:
        # Show the animation rather than a still frame.
        with ui_context():
            bpy.ops.screen.animation_play()
        log("PLAYBACK STARTED - the loop is running on screen")
        log("DONE_COREONLY kept open")
    else:
        log("DONE_COREONLY")


def wait_for_context(attempt=0):
    """Defer until the window is genuinely ready, then run.

    MEASURED: a fixed `first_interval=0.5` is not enough when the .blend is passed as a launch argument -
    the callback fired at 2.375 s while Blender was still loading, and the FBX importer died with
    "Operator bpy.ops.object.mode_set.poll() Context missing active object", leaving the window open on
    the un-animated file. The retry below waits for the two things the importer actually needs: a real
    window context AND an active object.
    """
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    ready = (
        window is not None
        and window.screen is not None
        and len(window.screen.areas) > 0
        and bpy.context.view_layer is not None
        and bpy.context.view_layer.objects.active is not None
    )
    if not ready:
        if attempt >= 40:
            log("context never became ready after %d attempts - aborting" % attempt)
            return None
        return 1.0
    log("context ready after %d retries" % attempt)
    try:
        run(STATE["opts"])
    except Exception:  # noqa: BLE001
        import traceback
        log("RUN FAILED:\n%s" % traceback.format_exc())
    return None


STATE = {}


def main():
    opts = parse_opts()
    STATE["opts"] = opts
    if bpy.app.background or not opts.keep_open:
        run(opts)
    else:
        log("GUI mode: deferring until the window context is ready")
        bpy.app.timers.register(wait_for_context, first_interval=1.0)


main()
