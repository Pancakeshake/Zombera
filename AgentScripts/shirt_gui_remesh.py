"""GUI-hosted QuadriFlow driver -- the remesh step that cannot run under `--background`.

WHY THIS EXISTS. Both remeshers on this machine are modal, measured rather than assumed:
`bpy.ops.qremesher.remesh()` returns RUNNING_MODAL and `bpy.ops.object.quadriflow_remesh()` returns
CANCELLED. Modal operators need a window-manager event loop to make progress and `--background` has none,
so neither one ever finishes there. Every non-modal fallback is worse: voxel remesh welds the garment's
apertures shut (no arm, neck or body can pass through), and decimate returns triangles.

So this runs WITHOUT `--background`. Two traps it has to avoid, both hit on the first attempt:

  * A script cannot block after starting the operator -- that stops the event loop too. It registers a
    `bpy.app.timers` callback instead, which the event loop pumps, and watches the mesh there.
  * After `bpy.ops.wm.open_mainfile()` inside a timer the operator context has no active object, so
    `bpy.ops.object.mode_set.poll()` fails. The source .blend is therefore opened by the COMMAND LINE,
    and the operator is called inside `temp_override(...)` carrying the real window/screen/area/region.

Progress is written to <out>/gui-remesh.log line by line so the caller can watch the filesystem instead
of guessing. On success it writes gui-remesh.json and hard-exits (`os._exit`): calling
`bpy.ops.wm.quit_blender()` from inside a timer raises an access violation.

Usage (note: no --background, source blend on the command line):
    blender --factory-startup <src.blend> --python shirt_gui_remesh.py -- --out <dir>
        --target 2000 [--obj Name] [--name Shirt_Lo] [--timeout 900]
"""
import argparse
import json
import os
import sys
import time
import traceback

import bpy

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="shirt_gui_remesh")
p.add_argument("--out", required=True)
p.add_argument("--target", type=int, default=2000)
p.add_argument("--obj", default=None)
p.add_argument("--name", default="Shirt_Lo")
p.add_argument("--timeout", type=float, default=900.0)
p.add_argument("--engine", default="quadriflow", choices=["quadriflow", "qremesher"])
opts = p.parse_args(raw)

os.makedirs(opts.out, exist_ok=True)
LOG = os.path.join(opts.out, "gui-remesh.log")
_logf = open(LOG, "w", encoding="utf-8")


def log(text):
    line = "[%s] %s" % (time.strftime("%H:%M:%S"), text)
    print(line, flush=True)
    _logf.write(line + "\n")
    _logf.flush()


STATE = {"phase": "start", "t0": 0.0, "initial": None, "last": None, "stable": 0, "obj": None,
         "names_before": set()}


def quit_now(code=0):
    log("QUITTING")
    _logf.close()
    os._exit(code)


def finish(ok, note=""):
    ob = STATE["obj"]
    try:
        if ob is not None and ob.name in bpy.data.objects:
            me = ob.data
            quads = sum(1 for f in me.polygons if len(f.vertices) == 4)
            ob.name = opts.name
            ob.data.name = opts.name
            out_blend = os.path.join(opts.out, "%s.blend" % opts.name)
            bpy.ops.wm.save_as_mainfile(filepath=out_blend)
            log("RESULT verts=%d faces=%d quads=%d(%.1f%%) ok=%s %s"
                % (len(me.vertices), len(me.polygons), quads,
                   100.0 * quads / max(1, len(me.polygons)), ok, note))
            with open(os.path.join(opts.out, "gui-remesh.json"), "w", encoding="utf-8") as fh:
                json.dump({"ok": ok, "note": note, "out": out_blend, "faces": len(me.polygons),
                           "verts": len(me.vertices), "quads": quads, "engine": opts.engine,
                           "target": opts.target}, fh, indent=2)
            log("SAVED %s" % out_blend)
            quit_now(0 if ok else 2)
            return
        log("NOTHING TO SAVE ok=%s %s" % (ok, note))
    except Exception:  # noqa: BLE001
        log("SAVE FAILED:\n" + traceback.format_exc())
    quit_now(3)


def override_ctx():
    win = bpy.context.window_manager.windows[0]
    screen = win.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), None) or (
        screen.areas[0] if screen.areas else None)
    region = None
    if area is not None:
        region = next((r for r in area.regions if r.type == "WINDOW"), None)
    return dict(window=win, screen=screen, area=area, region=region)


def tick():
    try:
        if STATE["phase"] == "start":
            meshes = [o for o in bpy.data.objects if o.type == "MESH"]
            if not meshes:
                log("NO MESH IN FILE")
                finish(False, "no mesh")
                return None
            ob = bpy.data.objects[opts.obj] if opts.obj else max(meshes, key=lambda o: len(o.data.polygons))
            STATE["obj"] = ob
            STATE["initial"] = len(ob.data.polygons)
            log("object=%s verts=%d faces=%d windows=%d mode=%s"
                % (ob.name, len(ob.data.vertices), len(ob.data.polygons),
                   len(bpy.context.window_manager.windows), ob.mode))

            for o in bpy.context.view_layer.objects:
                o.select_set(False)
            ob.select_set(True)
            bpy.context.view_layer.objects.active = ob

            ctx = override_ctx()
            log("override window=%s screen=%s area=%s region=%s"
                % (bool(ctx["window"]), bool(ctx["screen"]),
                   ctx["area"].type if ctx["area"] else None, bool(ctx["region"])))

            with bpy.context.temp_override(object=ob, active_object=ob,
                                           selected_objects=[ob], selected_editable_objects=[ob],
                                           **ctx):
                if opts.engine == "quadriflow":
                    log("poll=%s" % bpy.ops.object.quadriflow_remesh.poll())
                    res = bpy.ops.object.quadriflow_remesh(
                        use_mesh_symmetry=False, use_preserve_sharp=False,
                        use_preserve_boundary=True, preserve_attributes=False,
                        smooth_normals=True, mode="FACES", target_faces=opts.target, seed=0)
                else:
                    bpy.ops.preferences.addon_enable(module="quad_remesher_1_4")
                    bpy.context.scene.qremesher.target_count = opts.target
                    bpy.context.scene.qremesher.adapt_quad_count = True
                    bpy.context.scene.qremesher.use_materials = True
                    bpy.context.scene.qremesher.use_normals = True
                    bpy.context.scene.qremesher.autodetect_hard_edges = True
                    bpy.context.scene.qremesher.hide_input = False
                    res = bpy.ops.qremesher.remesh()
            log("operator returned %s" % (res,))
            STATE["names_before"] = {o.name for o in bpy.data.objects}
            STATE["phase"] = "watch"
            STATE["t0"] = time.time()
            return 0.5

        if STATE["phase"] == "watch":
            # Quad Remesher does NOT edit in place: the addon imports retopo.fbx as a NEW object and
            # leaves the input alone. Watching the input's face count therefore never fires -- which is
            # exactly how the first version of this sat until its timeout.
            fresh = [o for o in bpy.data.objects
                     if o.type == "MESH" and o.name not in STATE["names_before"]]
            if fresh:
                STATE["obj"] = max(fresh, key=lambda o: len(o.data.polygons))

            ob = STATE["obj"]
            faces = len(ob.data.polygons)
            elapsed = time.time() - STATE["t0"]
            changed = faces != STATE["initial"] and (fresh or faces != STATE["initial"])
            STATE["stable"] = STATE["stable"] + 1 if faces == STATE["last"] else 0
            if STATE["last"] is None or STATE["stable"] == 0:
                log("watching faces=%d new_objects=%d elapsed=%.1fs"
                    % (faces, len(fresh), elapsed))
            STATE["last"] = faces

            if changed and STATE["stable"] >= 4:
                finish(True, "settled after %.1fs (new object %s)" % (elapsed, ob.name))
                return None
            if elapsed > opts.timeout:
                finish(False, "TIMEOUT after %.1fs (faces=%d new=%d)" % (elapsed, faces, len(fresh)))
                return None
            return 0.5

        return None
    except Exception:  # noqa: BLE001
        log("TICK EXCEPTION:\n" + traceback.format_exc())
        finish(False, "exception")
        return None


log("START engine=%s target=%d" % (opts.engine, opts.target))
bpy.app.timers.register(tick, first_interval=0.5)
