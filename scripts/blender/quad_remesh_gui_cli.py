"""Quad Remesher retopology, reproducible from the command line.

STATUS OF THE "JUST RUN xremesh.exe" IDEA - TESTED AND REFUTED.
The obvious design (launch the engine directly, wait for retopo.fbx) does not work. Measured five ways:

    settings from the addon, launched from plain PowerShell   -> exit 0, no mesh
    the same, with the parent actively polling progress.txt   -> exit 0, no mesh
    launched from `blender --background`                      -> exit 0, no mesh
    engine log                                               "HostApp com failed. (FERRCNT0/3;ErrNMW)"
    progress.txt                                              -1

...while the SAME input and the SAME settings succeed when a GUI Blender is hosting:
"2.153s: Remeshing succeeded." and a 389 KB retopo.fbx.

ErrNMW reads as "No Main Window". The engine requires a live host application and will not run
standalone; the addon consequently drives Remesh as a MODAL operator on a Blender timer, which is also
why `--background` cannot serve it. (The addon hard-codes `g_useDLL = False`, so the DLL route through
xremeshlib.dll's QRLib_* API exists but is unexercised by this version and is not used here.)

WHAT THIS SCRIPT DOES
Keeps the host requirement and drops everything else that was fragile:

    1. run in a normal Blender window (required), not --background
    2. enable the add-on and start the remesh with its operator
    3. poll progress.txt OURSELVES rather than waiting on the operator's modal, which stalled after the
       engine had already finished
    4. import the engine's retopo.fbx and save the result
    5. quit, unless --keep-open was asked for

Every wait is on a Blender TIMER - never time.sleep - because a blocked main thread is the same thread
that must service the engine's handshake. Measured: blocking there stalls the remesh indefinitely.

HOW --quads ACTUALLY BEHAVES - MEASURED, all at --quads 5000:

    --adaptive 50 (default)   -> 12,480 polys
    --exact                   ->  5,176 polys   <- the only mode that honours the number
    --adaptive 0              ->  4,604 polys
    --adaptive 100            -> 36,788 polys

So `--quads` is a soft hint unless `--exact` is passed. Comparison run A/B against the default at
8000: 16,774 polys. Pass `--exact` whenever the count matters.

Usage:

    blender --factory-startup --python quad_remesh_gui_cli.py -- ^
        --input <file.blend|fbx|obj> --output <out.blend|fbx> ^
        [--object NAME] [--quads 8000] [--exact] [--adaptive 50] ^
        [--symmetry X|none|XYZ] [--timeout 1800] [--keep-source] [--keep-open] [--report PATH]

--keep-open leaves the Blender window up when the run finishes, so the result can be inspected and the
file saved by hand. The run itself is already written to --output either way.

No --background flag exists here on purpose: it cannot work, and failing loudly beats degrading quietly.
"""
import argparse
import importlib.util
import json
import os
import shutil
import sys
import time

import bpy


def load_uv_module():
    """Load qr_uv_project.py from this script's own directory.

    A plain `import qr_uv_project` would only work when Blender happens to have scripts/blender on
    sys.path, which is not true when the script is launched by absolute path. Loading by file location
    makes the dependency explicit and independent of the working directory.
    """
    here = os.path.dirname(os.path.abspath(__file__))
    path = os.path.join(here, "qr_uv_project.py")
    if not os.path.exists(path):
        raise SystemExit("missing helper next to this script: %s" % path)
    spec = importlib.util.spec_from_file_location("qr_uv_project", path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module

STATE = {
    "phase": "init",
    "started": 0.0,
    "deadline": 0.0,
    "report": {},
    "progress_seen": None,
    "retopo_path": None,
}


def log(message):
    print("[qr-cli] %s" % message, flush=True)
    sys.stdout.flush()


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="quad_remesh_gui_cli")
    parser.add_argument("--input", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--object", default=None)
    parser.add_argument("--quads", type=int, default=8000)
    parser.add_argument("--symmetry", default="X")
    parser.add_argument("--adaptive", type=float, default=50.0)
    parser.add_argument("--exact", action="store_true")
    parser.add_argument("--timeout", type=float, default=1800.0)
    parser.add_argument("--keep-source", action="store_true")
    parser.add_argument("--fix-materials", action="store_true",
                        help="re-project UVs from the pre-remesh mesh and adopt its material "
                             "(requires --keep-source)")
    parser.add_argument("--keep-open", action="store_true",
                        help="leave the Blender window open when the run finishes")
    parser.add_argument("--report", default=None)
    return parser.parse_args(args)


def ensure_addon():
    """Enable the Quad Remesher add-on; it registers Scene.qremesher.

    Under --factory-startup no user add-on is loaded, so without this every settings assignment fails
    with "'Scene' object has no attribute 'qremesher'". Extension-style names are tried too.
    """
    import addon_utils

    for module in ("quad_remesher_1_4", "bl_ext.user_default.quad_remesher_1_4"):
        try:
            addon_utils.enable(module, default_set=True, persistent=True)
        except Exception:  # noqa: BLE001
            continue
        enabled = addon_utils.check(module)
        if enabled[1] or enabled[0]:
            log("add-on enabled: %s" % module)
            return True
    if not hasattr(bpy.context.scene, "qremesher"):
        raise SystemExit("Quad Remesher add-on unavailable (scene.qremesher missing)")
    return True


def ui_context():
    """A context carrying window/screen/area/region.

    bpy.ops.qremesher.remesh() reads context.selected_objects, and a timer callback has no window
    context - measured: "AttributeError: 'Context' object has no attribute 'selected_objects'".
    The window comes from window_manager, because inside a timer context.window is None.
    """
    wm = bpy.context.window_manager
    window = bpy.context.window or (wm.windows[0] if len(wm.windows) else None)
    if window is None:
        raise RuntimeError("no Blender window available")
    screen = window.screen
    area = next((a for a in screen.areas if a.type == "VIEW_3D"), screen.areas[0])
    region = next((r for r in area.regions if r.type == "WINDOW"), area.regions[0])
    return bpy.context.temp_override(window=window, screen=screen, area=area, region=region)


def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for coll in list(bpy.data.collections):
        bpy.data.collections.remove(coll)


def load_input(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
        return
    clear_scene()
    if ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path)
    elif ext == ".obj":
        bpy.ops.wm.obj_import(filepath=path)
    else:
        raise SystemExit("unsupported input format: %s" % ext)


def pick_object(name):
    if name:
        obj = bpy.data.objects.get(name)
        if obj is None:
            raise SystemExit("object %r not found" % name)
    else:
        active = bpy.context.view_layer.objects.active
        obj = active if (active and active.type == "MESH") else None
        if obj is None:
            meshes = [o for o in bpy.data.objects if o.type == "MESH"]
            if len(meshes) != 1:
                raise SystemExit("pass --object; %d mesh candidates" % len(meshes))
            obj = meshes[0]
    if obj.type != "MESH":
        raise SystemExit("object %r is %s, not MESH" % (obj.name, obj.type))
    return obj


def select_only(obj):
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    obj.hide_select = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj


def read_progress():
    """Read the engine's progress file.

    Layout, from the addon's QRCheckProgressData.get_progress_status: line 0 is a float - in [0,1]
    while running, 2 on success, negative on error - and line 1 is an error message when present.
    """
    path = STATE.get("progress_path")
    if not path or not os.path.exists(path):
        return None, ""
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as handle:
            lines = [ln.strip() for ln in handle.read().splitlines() if ln.strip()]
    except OSError:
        return None, ""
    if not lines:
        return None, ""
    try:
        value = float(lines[0])
    except ValueError:
        return None, ""
    message = lines[1] if len(lines) > 1 else ""
    return value, message


def begin():
    opts = STATE["opts"]
    STATE["started"] = time.time()
    ensure_addon()

    log("input  : %s" % opts.input)
    log("output : %s" % opts.output)
    load_input(opts.input)
    log("loaded (objects=%d)" % len(bpy.data.objects))

    target = pick_object(opts.object)
    STATE["target_name"] = target.name
    before = {
        "object": target.name,
        "verts": len(target.data.vertices),
        "polys": len(target.data.polygons),
        "uv_layers": [uv.name for uv in target.data.uv_layers],
        "materials": [m.name if m else None for m in target.data.materials],
    }
    STATE["report"]["before"] = before
    log("target : %r verts=%d polys=%d" % (target.name, before["verts"], before["polys"]))

    if not target.data.uv_layers:
        target.data.uv_layers.new(name="UVMap")
        log("added a UVMap (target had none)")

    if opts.keep_source:
        src = target.copy()
        src.data = target.data.copy()
        src.name = "%s_source" % target.name
        for coll in target.users_collection:
            coll.objects.link(src)
        src.hide_render = True
        log("kept pre-remesh copy as %r" % src.name)

    scn = bpy.context.scene
    scn.qremesher.target_count = opts.quads
    scn.qremesher.adaptive_size = opts.adaptive
    scn.qremesher.adapt_quad_count = not opts.exact
    scn.qremesher.use_materials = True
    scn.qremesher.use_normals = True
    scn.qremesher.autodetect_hard_edges = True
    sym = (opts.symmetry or "none").upper()
    scn.qremesher.symmetry_x = "X" in sym
    scn.qremesher.symmetry_y = "Y" in sym
    scn.qremesher.symmetry_z = "Z" in sym
    scn.qremesher.hide_input = False
    STATE["report"]["settings"] = {
        "target_count": opts.quads, "adaptive_size": opts.adaptive,
        "adapt_quad_count": not opts.exact, "symmetry": sym,
    }
    log("settings: %s" % STATE["report"]["settings"])

    # The add-on always writes here; the path is derived from QRTempFolder in qr_operators.py.
    temp_root = os.path.join(os.environ.get("TEMP", "/tmp"), "Exoside", "QuadRemesher", "Blender")
    STATE["progress_path"] = os.path.join(temp_root, "progress.txt")
    STATE["retopo_path"] = os.path.join(temp_root, "retopo.fbx")
    STATE["input_path"] = os.path.join(temp_root, "inputMesh.fbx")
    STATE["addon_temp_root"] = temp_root
    for stale in (STATE["progress_path"], STATE["retopo_path"]):
        try:
            os.remove(stale)
        except OSError:
            pass
    log("watching %s" % STATE["progress_path"])

    select_only(target)
    with ui_context():
        result = bpy.ops.qremesher.remesh()
    log("qremesher.remesh() -> %s" % (result,))

    STATE["phase"] = "polling"
    STATE["deadline"] = time.time() + opts.timeout
    bpy.app.timers.register(poll, first_interval=0.5)


def poll():
    """Timer tick: watch progress.txt ourselves; on success, import the engine's mesh."""
    opts = STATE["opts"]
    value, message = read_progress()

    if value != STATE["progress_seen"] and value is not None:
        log("progress=%s%s" % (value, (" (%s)" % message) if message else ""))
        STATE["progress_seen"] = value

    # Success: the engine wrote retopo.fbx. Import it rather than trusting the operator's modal,
    # which stalled after the engine had already reported success.
    if value == 2:
        if not os.path.exists(STATE["retopo_path"]):
            STATE["report"]["error"] = "progress reported success but retopo.fbx is missing"
            STATE["phase"] = "error"
            return finish()
        STATE["phase"] = "done"
        log("engine reported success; importing %s" % STATE["retopo_path"])
        try:
            import_retopo()
        except Exception as exc:  # noqa: BLE001
            STATE["report"]["error"] = "import failed: %s: %s" % (type(exc).__name__, exc)
            STATE["phase"] = "error"
        return finish()

    if value is not None and value < 0:
        STATE["report"]["error"] = "engine error %s: %s" % (value, message)
        STATE["phase"] = "error"
        log("engine error: %s %s" % (value, message))
        return finish()

    if time.time() > STATE["deadline"]:
        STATE["report"]["error"] = "timed out after %.0fs (progress=%s)" % (opts.timeout, value)
        STATE["phase"] = "timeout"
        log("TIMEOUT after %.0fs" % opts.timeout)
        return finish()

    # Failure that surfaces as the engine dying with no progress file written.
    if value is None and (time.time() - STATE["started"]) > 20:
        engine_log = os.path.join(
            os.environ.get("ALLUSERSPROFILE", r"C:\ProgramData"),
            "Exoside", "QuadRemesher", "Datas_Blender",
            "QuadRemesherEngine_1.4", "_UserLog_Remesher.txt")
        if os.path.exists(engine_log):
            try:
                with open(engine_log, "r", encoding="utf-8", errors="replace") as handle:
                    tail = handle.read().strip().splitlines()[-3:]
                STATE["report"]["engine_log_tail"] = tail
            except OSError:
                pass
    return 0.5


def import_retopo():
    """Replace the working mesh with the engine's output, keeping the material and name."""
    target = bpy.data.objects.get(STATE["target_name"])
    old_materials = [m for m in target.data.materials] if target else []
    old_matrix = target.matrix_world.copy()

    # Delete the pre-remesh object so the imported mesh becomes the single source of truth. The
    # --keep-source copy (if any) is deliberately left alone.
    if target is not None:
        bpy.data.objects.remove(target, do_unlink=True)

    before_objs = {o.name for o in bpy.data.objects}
    bpy.ops.import_scene.fbx(filepath=STATE["retopo_path"])
    new_objs = [o for o in bpy.data.objects
                if o.name not in before_objs and o.type == "MESH"]
    if not new_objs:
        raise RuntimeError("FBX import produced no mesh")
    result = new_objs[0]
    result.name = STATE["target_name"]
    result.data.name = STATE["target_name"]
    result.matrix_world = old_matrix

    # Re-attach the original material if the FBX did not carry one.
    if not result.data.materials and old_materials:
        for mat in old_materials:
            result.data.materials.append(mat)
        log("re-attached %d material slot(s) from the pre-remesh mesh" % len(old_materials))

    STATE["report"]["after"] = {
        "object": result.name,
        "verts": len(result.data.vertices),
        "polys": len(result.data.polygons),
        "uv_layers": [uv.name for uv in result.data.uv_layers],
        "materials": [m.name if m else None for m in result.data.materials],
    }
    log("imported %r verts=%d polys=%d materials=%s"
        % (result.name, len(result.data.vertices), len(result.data.polygons),
           STATE["report"]["after"]["materials"]))

    remove_engine_duplicates(result)


def remove_engine_duplicates(result):
    """Delete the add-on's own copy of the remesh result, if it made one.

    MEASURED: the add-on's modal can complete late - after the CLI has already polled progress and
    imported the mesh itself - and it imports the engine's FBX under a name like "Retopo_Nurse". That
    left TWO identical 16755-vert objects at identical bounds in the output, which looks like the
    remesh ran twice. It is matched by TOPOLOGY, not by name, so a differently-named duplicate is
    still caught.
    """
    victims = []
    for obj in bpy.data.objects:
        if obj is result or obj.type != "MESH":
            continue
        if obj.name.endswith("_source"):
            continue
        # Same size AND same world position => the same mesh imported twice.
        same_topology = (len(obj.data.vertices) == len(result.data.vertices)
                         and len(obj.data.polygons) == len(result.data.polygons))
        if not same_topology:
            continue
        same_place = (obj.matrix_world.translation - result.matrix_world.translation).length < 1e-6
        if same_place:
            victims.append(obj.name)

    for name in victims:
        obj = bpy.data.objects.get(name)
        if obj is not None:
            bpy.data.objects.remove(obj, do_unlink=True)
    if victims:
        STATE["report"]["removed_engine_duplicates"] = victims
        log("removed %d duplicate object(s) from the add-on: %s" % (len(victims), victims))


def save_output():
    opts = STATE["opts"]
    target = bpy.data.objects.get(STATE["target_name"])
    if target is None:
        raise RuntimeError("target %r missing at save time" % STATE["target_name"])
    out_ext = os.path.splitext(opts.output)[1].lower()
    out_dir = os.path.dirname(os.path.abspath(opts.output))
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)
    if out_ext == ".blend":
        bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    elif out_ext == ".fbx":
        select_only(target)
        bpy.ops.export_scene.fbx(
            filepath=opts.output, use_selection=True, object_types={"MESH"},
            global_scale=1.0, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
            bake_space_transform=False, use_mesh_modifiers=True, mesh_smooth_type="FACE",
            path_mode="COPY", embed_textures=False, axis_forward="-Z", axis_up="Y")
    else:
        raise SystemExit("unsupported output format: %s" % out_ext)
    log("wrote %s" % opts.output)


def fix_materials():
    """Re-project UVs from the pre-remesh copy and adopt its material.

    Split out of import_retopo because it must run AFTER the new topology exists (there is nothing to
    project onto before that) and BEFORE saving, so the result on disk already carries both.
    """
    uv = load_uv_module()
    source = bpy.data.objects.get("%s_source" % STATE["target_name"])
    target = bpy.data.objects.get(STATE["target_name"])
    if source is None:
        raise RuntimeError("--fix-materials needs the --keep-source copy %r, which is missing"
                           % ("%s_source" % STATE["target_name"]))
    if target is None:
        raise RuntimeError("target %r missing" % STATE["target_name"])

    log("fixing materials: projecting UVs from %r onto %r" % (source.name, target.name))
    uv.project_uvs(source, target, report=STATE["report"], log=log)
    uv.adopt_material(source, target, report=STATE["report"], log=log)

    # The source copy has served its purpose; leaving it render-visible next to the result is
    # confusing, so it stays hidden but is kept in the file for a re-run.
    source.hide_render = True


def finish():
    opts = STATE["opts"]
    try:
        if STATE["phase"] == "done":
            if opts.fix_materials:
                fix_materials()
            save_output()
    except Exception as exc:  # noqa: BLE001
        STATE["report"]["save_error"] = "%s: %s" % (type(exc).__name__, exc)
        log("SAVE FAILED: %s" % STATE["report"]["save_error"])

    STATE["report"]["phase"] = STATE["phase"]
    STATE["report"]["elapsed_s"] = round(time.time() - STATE["started"], 2)
    STATE["report"]["ok"] = STATE["phase"] == "done" and "save_error" not in STATE["report"]

    report_path = opts.report or (os.path.splitext(opts.output)[0] + ".qr.json")
    try:
        with open(report_path, "w", encoding="utf-8") as handle:
            json.dump(STATE["report"], handle, indent=2)
        log("report: %s" % report_path)
    except Exception as exc:  # noqa: BLE001
        log("REPORT WRITE FAILED: %s" % exc)

    log("DONE phase=%s ok=%s elapsed=%.1fs"
        % (STATE["phase"], STATE["report"]["ok"], STATE["report"]["elapsed_s"]))

    if opts.keep_open:
        # Selecting the result and framing it makes the window immediately useful rather than leaving
        # whatever the operator happened to leave selected.
        STATE["report"]["kept_open"] = True
        try:
            target = bpy.data.objects.get(STATE.get("target_name", ""))
            if target is not None:
                select_only(target)
        except Exception:  # noqa: BLE001
            pass
        log("--keep-open: leaving Blender open. The result is already saved to %s" % opts.output)
        log("Inspect it, or edit and re-save by hand. Close the window when you are done.")
        return None

    bpy.ops.wm.quit_blender()
    return None


def main():
    if bpy.app.background:
        raise SystemExit(
            "Quad Remesher needs a live host window; --background cannot work "
            "(the engine reports 'HostApp com failed / ErrNMW'). Run without --background.")
    STATE["opts"] = parse_args()
    log("Blender %s (GUI mode - required by the engine)" % bpy.app.version_string)
    bpy.app.timers.register(begin, first_interval=0.5)


main()
