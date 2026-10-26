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

--symmetry IS IN THE FBX's FRAME, NOT THE MODEL'S - MEASURED, AND IT SILENTLY RUINS THE MESH.
The UMA body enters this pipeline with a -95.93 deg rotation about Y in its object matrix, so in the
FBX's local frame **X is the body's HEIGHT** and Y is its left-right (arm-span) axis. Passing
`--symmetry X` therefore asks the engine to mirror the model TOP-TO-BOTTOM, and it obliges: the result
was a mesh with a foot at each end and no torso, 47% of its 11,737 vertices more than 1 cm from the
input surface and 0.399 m out at worst. Nothing errors - the run reports ok=True.

Measured on the same input, distance from every result vertex to the input surface:

    --symmetry X      median 0.0025   p90 0.228   max 0.399   over 1 cm: 5474/11737
    --symmetry none   median 0.00018  p90 0.0013  max 0.0087  over 1 cm: 0/11902
    --symmetry Y      median 0.00017  p90 0.0013  max 0.0087  over 1 cm: 0/12132   <- correct axis

Use `--symmetry Y` for this body (it keeps the mesh symmetric, which garments want), or `none`. The
axis to pick is the MODEL's left-right axis as expressed in the FBX, which is NOT necessarily X.
Always verify a remesh by surface distance rather than by eye: `AgentScripts/compare_meshes.py` does
exactly this, and it is what caught the above.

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
    parser.add_argument("--keep-small", type=float, default=2.0,
                        help="keep loose pieces smaller than this PERCENT of the surface out of the "
                             "remesh and join them back as authored (0 = remesh everything)")
    parser.add_argument("--use-vertex-color", action="store_true",
                        help="let a vertex-colour attribute vary the local quad density (see "
                             "scripts/complete-asset/density_paint.py for the encoding)")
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
    """Leave exactly one object selected, and say so if that could not be achieved.

    THE DESELECT HAS TO WALK `bpy.data.objects`, NOT THE VIEW LAYER. It used to iterate
    `bpy.context.view_layer.objects`, which misses anything the current context does not enumerate - and
    the object that actually broke this was the `--keep-source` copy, which is created SELECTED. Measured,
    immediately before a failing remesh:

        selected inside override: ['Frying_Pan', 'Frying_Pan_source'] (active=Frying_Pan)

    The copy was in the scene and selected, the deselect loop never touched it, and the operator's guard
    is `len(context.selected_objects) != 1` - so it refused with "You must select one and only one
    object." from a file whose single target object was perfectly selectable. Selection state is global to
    the object in Blender, so deselecting every object in `bpy.data` is both correct and sufficient.
    """
    for other in bpy.data.objects:
        try:
            other.select_set(False)
        except RuntimeError:
            # Objects not in the current view layer refuse; that is fine, they cannot be in
            # context.selected_objects either.
            pass
    obj.hide_select = False
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    selected = [o for o in bpy.context.selected_objects if o is not None]
    if len(selected) != 1:
        log("WARNING select_only left %d selected: %s" % (len(selected), [o.name for o in selected]))
    return selected


def loose_pieces(mesh):
    """Every connected piece of the mesh, as lists of face indices, plus its surface area."""
    import bmesh

    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    seen = set()
    pieces = []
    for face in bm.faces:
        if face.index in seen:
            continue
        stack, piece = [face], []
        seen.add(face.index)
        while stack:
            current = stack.pop()
            piece.append(current.index)
            for edge in current.edges:
                for other in edge.link_faces:
                    if other.index not in seen:
                        seen.add(other.index)
                        stack.append(other)
        pieces.append((piece, sum(f.calc_area() for f in (bm.faces[i] for i in piece))))
    bm.free()
    return pieces


def split_small_pieces(target, percent):
    """Take the pieces too small for the quad budget OUT of the remesh and keep them as authored.

    WHY. A remesh target is a face count, so it is spent by surface area, and the engine DROPS loose pieces
    that are too small to resolve rather than giving them a face or two. Measured on the SWAT armour at a
    1500-quad budget: the authored mesh has 15 pieces and the remesh came back with 11. The four that went
    were the radio body (0.0241 m2), a cable piece (0.0201), the antenna (0.0045) and the radio's knob
    (0.0010) - 2.1% of the surface between them - and the shell came back with 1,106 of the 1,540 faces, so
    the budget was not the reason. The survivors were all above 2.2% of the surface and the casualties all
    below 1.0%, which is the gap the threshold is set in.

    The render is what made it obvious: the authored radio, its antenna and the collar's inner folds are
    simply absent from the remesh, and the bake then smears the radio's dark albedo across whatever quad
    covers the chest behind it - which reads as a dark spot, not as missing geometry.
    """
    pieces = loose_pieces(target.data)
    if not pieces:
        return None
    total = sum(area for _piece, area in pieces)
    if total <= 0.0:
        return None
    threshold = total * percent / 100.0
    small = [piece for piece, area in pieces if area < threshold]
    small_faces = [index for piece in small for index in piece]

    widths = sorted(area / total * 100.0 for _piece, area in pieces)
    log("pieces=%d areas_pct=%s" % (len(pieces), ", ".join("%.2f" % w for w in widths)))
    if not small_faces or len(small_faces) >= len(target.data.polygons):
        log("keep-small: nothing to keep (threshold %.4f m2 = %.2f%% of %.4f m2)"
            % (threshold, percent, total))
        return None

    kept = target.copy()
    kept.data = target.data.copy()
    kept.name = "%s_small" % target.name
    for coll in target.users_collection:
        coll.objects.link(kept)
    kept.hide_render = True

    import bmesh

    wanted = set(small_faces)
    body = bmesh.new()
    body.from_mesh(kept.data)
    body.faces.ensure_lookup_table()
    # Delete the faces that are staying in the remesh, so this copy holds ONLY the kept pieces. Deleting
    # `small_faces` here instead leaves the shell and remeshes the props - which is what ran first, and it
    # reported itself honestly ("167 faces, 719 left in the remesh target") only because the counts are
    # printed: 719 faces of shell went through a 1500-quad budget while the radio sat untouched.
    bmesh.ops.delete(body, geom=[face for face in body.faces if face.index not in wanted],
                     context="FACES")
    body.to_mesh(kept.data)
    body.free()
    kept.data.update()
    if len(kept.data.polygons) != len(small_faces):
        raise RuntimeError("keep-small: the kept copy holds %d faces, expected the %d small ones"
                           % (len(kept.data.polygons), len(small_faces)))

    # No material slots on the kept piece: it is joined back into the remesh result, which already carries
    # the source's slots, and a second slot would make the bake's material lookup ambiguous.
    kept.data.materials.clear()

    rest = bmesh.new()
    rest.from_mesh(target.data)
    rest.faces.ensure_lookup_table()
    bmesh.ops.delete(rest, geom=[rest.faces[i] for i in small_faces], context="FACES")
    rest.to_mesh(target.data)
    rest.free()
    target.data.update()

    STATE["kept_small"] = kept.name
    log("keep-small: %d piece(s) under %.2f%% kept as authored: %d faces, %d left in the remesh target"
        % (len(small), percent, len(small_faces), len(target.data.polygons)))
    return kept


def join_small_pieces(result):
    """Put the kept pieces back onto the remesh result, as one object."""
    name = STATE.get("kept_small")
    if not name:
        return
    kept = bpy.data.objects.get(name)
    if kept is None:
        log("keep-small: %r vanished before the join" % name)
        return
    before = len(result.data.polygons)

    # smart_project in the bake stage needs exactly one UV layer, and two objects arriving with different
    # layer names would leave two after the join. Both sets of UVs are about to be discarded anyway.
    for obj in (result, kept):
        while obj.data.uv_layers:
            obj.data.uv_layers.remove(obj.data.uv_layers[0])
        obj.data.uv_layers.new(name="UVMap")

    select_only(result)
    kept.select_set(True)
    bpy.context.view_layer.objects.active = result
    bpy.ops.object.join()

    joined = len(result.data.polygons) - before
    STATE["report"]["kept_small"] = {"pieces_object": name, "faces": joined}
    log("keep-small: joined %d authored faces back into %r (%d polys)"
        % (joined, result.name, len(result.data.polygons)))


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

    if opts.keep_small > 0.0:
        split_small_pieces(target, opts.keep_small)

    scn = bpy.context.scene
    scn.qremesher.target_count = opts.quads
    scn.qremesher.adaptive_size = opts.adaptive
    scn.qremesher.adapt_quad_count = not opts.exact
    scn.qremesher.use_materials = True
    scn.qremesher.use_normals = True
    scn.qremesher.autodetect_hard_edges = True
    # Local density from a vertex-colour attribute. The add-on's tooltip documents the encoding: red
    # multiplies local density by up to 4, cyan divides it by up to 4, white is neutral - so the map can
    # take budget AWAY from areas that are already right and give it to the areas that are not.
    scn.qremesher.use_vertex_color = bool(opts.use_vertex_color)
    if opts.use_vertex_color:
        layer = next((layer.name for layer in target.data.color_attributes), None)
        if layer is None:
            raise RuntimeError("--use-vertex-color but %r carries no colour attribute; run "
                               "scripts/complete-asset/density_paint.py on it first" % target.name)
        log("vertex colour density from attribute %r (%d verts, domain %s)"
            % (layer, len(target.data.vertices), target.data.color_attributes[layer].domain))
    sym = (opts.symmetry or "none").upper()
    scn.qremesher.symmetry_x = "X" in sym
    scn.qremesher.symmetry_y = "Y" in sym
    scn.qremesher.symmetry_z = "Z" in sym
    scn.qremesher.hide_input = False
    STATE["report"]["settings"] = {
        "target_count": opts.quads, "adaptive_size": opts.adaptive,
        "adapt_quad_count": not opts.exact, "symmetry": sym,
        "use_vertex_color": bool(opts.use_vertex_color),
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

    # SELECTION MUST HAPPEN INSIDE THE OVERRIDE. This is the bug that made every weapon retopo fail with
    # "You must select one and only one object" while the file's object was demonstrably selectable.
    #
    # `begin()` runs from a Blender TIMER callback, and a timer callback has no window context - reading
    # `bpy.context.selected_objects` there raises `AttributeError: 'Context' object has no attribute
    # 'selected_objects'` outright. `bpy.context.view_layer` does resolve there, but it is not the same
    # view layer the operator ends up reading: `ui_context()` overrides `window`, and the operator's guard
    # is `len(context.selected_objects) != 1` evaluated under that override. Selecting outside and
    # inspecting inside therefore looks at two different things, and the selection made outside is
    # invisible to the guard.
    #
    # The earlier code selected outside the override and got away with it only while the object happened
    # to arrive already selected from the file - which is why the same stage worked for the Nurse and for
    # an FBX-imported source and failed for an appended one.
    try:
        with ui_context():
            select_only(target)
            log("selected inside override: %s (active=%s)"
                % ([o.name for o in bpy.context.selected_objects if o is not None],
                   getattr(bpy.context.view_layer.objects.active, "name", None)))
            result = bpy.ops.qremesher.remesh()
    except Exception as exc:  # noqa: BLE001
        # FAIL FAST. Without this the exception escapes `begin`, the poll timer is never registered, and
        # the GUI Blender sits until `--timeout` (30 minutes by default) with no further output. Measured:
        # a run died here and then hung, which reads as a slow engine rather than an immediate failure.
        STATE["report"]["error"] = "qremesher.remesh() raised: %s: %s" % (type(exc).__name__, exc)
        STATE["phase"] = "error"
        log("REMESH FAILED: %s: %s" % (type(exc).__name__, exc))
        finish()
        return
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
    join_small_pieces(result)


def _same_geometry(a, b, tolerance=1e-4):
    """True only when two meshes are the SAME GEOMETRY, vertex for vertex.

    Two imports of the same FBX keep vertex order, so an index-ordered world-space comparison is
    sufficient here - and, unlike equal vertex/polygon counts at an equal origin, two DIFFERENT meshes
    cannot satisfy it by coincidence. A tolerance on each position absorbs import round-off only.
    """
    if a is None or b is None:
        return False
    if len(a.data.vertices) != len(b.data.vertices):
        return False
    if len(a.data.polygons) != len(b.data.polygons):
        return False

    a_matrix = a.matrix_world
    b_matrix = b.matrix_world
    for a_vertex, b_vertex in zip(a.data.vertices, b.data.vertices):
        if (a_matrix @ a_vertex.co - b_matrix @ b_vertex.co).length > tolerance:
            return False
    return True


def remove_engine_duplicates(result):
    """Delete the add-on's own copy of the remesh result, if it made one.

    MEASURED: the add-on's modal can complete late - after the CLI has already polled progress and
    imported the mesh itself - and it imports the engine's FBX under a name like "Retopo_Nurse". That
    left TWO identical 16755-vert objects at identical bounds in the output, which looks like the
    remesh ran twice. It is matched by TOPOLOGY, not by name, so a differently-named duplicate is
    still caught.

    MATCHING IS DELIBERATELY CONSERVATIVE. Counts and an origin are not identity: a hat and a boot at
    the scene origin, or two variants of one weapon in a file, can share both, and whatever is deleted
    is written into the saved output. A candidate is removed only when it is the SAME GEOMETRY vertex
    for vertex; anything that merely looks similar is KEPT and reported, because a leftover duplicate
    can be deleted by hand while a distinct mesh cannot be brought back.
    """
    victims = []
    ambiguous = []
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
        if not same_place:
            continue
        if not _same_geometry(obj, result):
            ambiguous.append(obj.name)
            continue
        victims.append(obj.name)

    for name in victims:
        obj = bpy.data.objects.get(name)
        if obj is not None:
            bpy.data.objects.remove(obj, do_unlink=True)
    if victims:
        STATE["report"]["removed_engine_duplicates"] = victims
        log("removed %d duplicate object(s) from the add-on: %s" % (len(victims), victims))
    if ambiguous:
        STATE["report"]["ambiguous_duplicates_kept"] = ambiguous
        log("REFUSED to remove %d object(s) that share a topology size and an origin but are NOT the "
            "same geometry; kept, because deleting a distinct mesh cannot be undone: %s"
            % (len(ambiguous), ambiguous))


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
        bpy.context.preferences.filepaths.save_version = 0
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
