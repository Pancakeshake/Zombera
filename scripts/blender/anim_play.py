"""Open a .blend, put the timeline on the action's own range, and start the loop playing.

WHY A SEPARATE SCRIPT. `bpy.ops.screen.animation_play()` is area-sensitive, and it needs an area whose
space actually owns playback. Measured: passing a VIEW_3D area via temp_override left
`screen.is_animation_playing == False` - the call returned without starting anything, so the file opened
on a still frame and looked like the animation had failed. This picks the right area and reports whether
playback really started, rather than assuming the operator worked.

Also exported for reuse: `timeline_context()` and `ensure_playing()`.

Usage:
    blender <file.blend> --python anim_play.py -- [--start N] [--end N]
Run with the .blend as a launch argument so it loads before any script runs.
"""
import contextlib
import sys

import bpy


def log(m):
    print("[anim-play] %s" % m, flush=True)
    sys.stdout.flush()


def find_playback_area(window):
    """The area whose space owns playback, or None.

    Preference order is deliberate: the Timeline is the canonical player, but the 3D View and Dope Sheet
    also carry playback controls, so any of them is usable.
    """
    if window is None or window.screen is None:
        return None
    areas = list(window.screen.areas)
    for want in ("TIMELINE", "DOPESHEET_EDITOR", "VIEW_3D"):
        for area in areas:
            if area.type == want:
                return area
    return areas[0] if areas else None


@contextlib.contextmanager
def timeline_context():
    """temp_override carrying window/screen and the playback area with a real region."""
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    if window is None:
        raise RuntimeError("no Blender window available")
    area = find_playback_area(window)
    if area is None:
        raise RuntimeError("no area available for playback")
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    with bpy.context.temp_override(window=window, screen=window.screen, area=area, region=region):
        yield area


def ensure_playing(log=print):
    """Start playback and verify it actually started."""
    with timeline_context() as area:
        bpy.ops.screen.animation_play()
    screen = bpy.context.screen
    playing = bool(screen and screen.is_animation_playing)
    log("playback area=%s  is_animation_playing=%s" % (area.type, playing))
    return playing


def run():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []

    def opt(name):
        if name in args:
            return int(args[args.index(name) + 1])
        return None

    scn = bpy.context.scene
    rig = next((o for o in bpy.data.objects if o.type == "ARMATURE" and o.animation_data
                and o.animation_data.action), None)
    if rig is None:
        log("no animated armature found - nothing to play")
        return
    act = rig.animation_data.action
    f0, f1 = int(act.frame_range[0]), int(act.frame_range[1])

    start = opt("--start") or f0
    end = opt("--end") or f1
    scn.frame_start = start
    scn.frame_end = end
    scn.frame_set(start)

    log("file    : %s" % bpy.data.filepath)
    log("rig     : %r  action=%r" % (rig.name, act.name))
    log("timeline: %d..%d" % (start, end))

    # Make sure the character is what the viewport is looking at, not the imported source rig.
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    mesh = bpy.data.objects.get("Nurse")
    if mesh is not None:
        mesh.hide_viewport = False
        mesh.hide_render = False
        mesh.select_set(True)
        bpy.context.view_layer.objects.active = mesh
    src = bpy.data.objects.get("Root")
    if src is not None and src is not rig:
        src.hide_viewport = True

    playing = ensure_playing(log)
    if not playing:
        log("COULD NOT START PLAYBACK - press Space in the Timeline to play manually")
    else:
        log("PLAYING - the loop is running on screen")
    log("DONE_PLAY")


run()
