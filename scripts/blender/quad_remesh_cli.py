"""Quad Remesher retopology, headless, reproducible.

WHY A CLI AND NOT THE ADDON. The Blender addon runs the remesh as a MODAL operator on Blender's
timer: bpy.ops.qremesher.remesh() returns {'RUNNING_MODAL'} immediately, the work happens in an
external process, and the addon polls for it. Anything that occupies Blender's main thread - a
subprocess wait, a time.sleep - stalls that polling and the operation never completes. Driving the
engine directly avoids the modal queue entirely: we launch xremesh.exe, wait for it as an ordinary
subprocess, and re-import the result.

The engine's contract, read from the installed addon (qr_exe.py / qr_operators.py) rather than guessed:

    xremesh.exe -s <settings.txt>

and settings.txt holds one Key=Value per line:

    HostApp=Blender
    HostAppVer=5.1.0
    FileIn="<absolute path>"          input mesh, FBX
    FileOut="<absolute path>"         output mesh, FBX
    ProgressFile="<absolute path>"    engine writes an integer stage here
    TargetQuadCount=8000
    CurvatureAdaptivness=50.0
    ExactQuadCount=0                  1 = hit TargetQuadCount exactly
    UseVertexColorMap=False
    UseMaterialIds=1
    UseIndexedNormals=1
    AutoDetectHardEdges=1
    SymAxis=X                         omit the key entirely for no symmetry
    SymLocal=1

Usage:

    blender --background --factory-startup --python quad_remesh_cli.py -- ^
        --input <file.blend|file.fbx|file.obj> ^
        --output <out.fbx|out.blend> ^
        [--object NAME] [--quads 8000] [--symmetry X|Y|Z|XY|XZ|YZ|XYZ|none] ^
        [--adaptive 50] [--exact] [--material-ids] [--normals] [--hard-edges] ^
        [--engine PATH] [--keep-temp]

Everything after `--` is ours; everything before it is Blender's.
"""
import argparse
import json
import os
import subprocess
import sys
import tempfile
import time

import bpy

DEFAULT_ENGINE = (r"C:\ProgramData\Exoside\QuadRemesher\Datas_Blender"
                  r"\QuadRemesherEngine_1.4\xremesh.exe")

MESH_EXTENSIONS = {".fbx", ".obj", ".ply", ".stl", ".glb", ".gltf"}


def log(message):
    print("[qr] %s" % message, flush=True)
    sys.stdout.flush()


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="quad_remesh_cli")
    parser.add_argument("--input", required=True)
    parser.add_argument("--output", required=True)
    parser.add_argument("--object", default=None,
                        help="mesh object to remesh; default = active object, else the only mesh")
    parser.add_argument("--quads", type=int, default=8000)
    parser.add_argument("--symmetry", default="X",
                        help="X/Y/Z combination, or 'none'")
    parser.add_argument("--adaptive", type=float, default=50.0)
    parser.add_argument("--exact", action="store_true",
                        help="hit the quad count exactly (engine ExactQuadCount=1)")
    parser.add_argument("--material-ids", action="store_true", default=True)
    parser.add_argument("--no-material-ids", dest="material_ids", action="store_false")
    parser.add_argument("--normals", action="store_true", default=True)
    parser.add_argument("--no-normals", dest="normals", action="store_false")
    parser.add_argument("--hard-edges", action="store_true", default=True)
    parser.add_argument("--no-hard-edges", dest="hard_edges", action="store_false")
    parser.add_argument("--engine", default=DEFAULT_ENGINE)
    parser.add_argument("--keep-temp", action="store_true")
    return parser.parse_args(args)


def clear_scene():
    """Empty the scene via the data API.

    read_factory_settings also works headlessly, but it reloads add-ons and is slower; removing
    datablocks directly is equivalent for our purposes and keeps behaviour identical to the GUI path.
    """
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)
    for coll in list(bpy.data.collections):
        bpy.data.collections.remove(coll)


def load_input(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
        return "blend"
    if ext in MESH_EXTENSIONS:
        clear_scene()
        if ext == ".fbx":
            bpy.ops.import_scene.fbx(filepath=path)
        elif ext == ".obj":
            bpy.ops.wm.obj_import(filepath=path)
        elif ext == ".ply":
            bpy.ops.wm.ply_import(filepath=path)
        elif ext == ".stl":
            bpy.ops.wm.stl_import(filepath=path)
        else:
            bpy.ops.import_scene.gltf(filepath=path)
        return ext.lstrip(".")
    raise SystemExit("unsupported input format: %s" % ext)


def pick_object(name):
    if name:
        obj = bpy.data.objects.get(name)
        if obj is None:
            raise SystemExit("object %r not found" % name)
        if obj.type != "MESH":
            raise SystemExit("object %r is %s, not MESH" % (name, obj.type))
        return obj
    active = bpy.context.view_layer.objects.active
    if active and active.type == "MESH":
        return active
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if len(meshes) == 1:
        return meshes[0]
    raise SystemExit("cannot pick a mesh: %d candidates %s; pass --object"
                     % (len(meshes), [o.name for o in meshes]))


def ensure_uv_map(obj):
    """The engine carries material ids across, and a UV layer keeps the result re-mappable later."""
    if not obj.data.uv_layers:
        obj.data.uv_layers.new(name="UVMap")
        log("added a UVMap to %r (it had none)" % obj.name)


def export_fbx(obj, path):
    """Export just the target mesh, axis-converted the same way the addon does."""
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={"MESH"},
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_NONE",
        bake_space_transform=False,
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        path_mode="COPY",
        embed_textures=False,
        axis_forward="-Z",
        axis_up="Y",
    )


def write_settings(path, file_in, file_out, progress_file, opts):
    sym = (opts.symmetry or "none").upper()
    if sym == "NONE":
        sym = ""
    else:
        sym = "".join(c for c in sym if c in "XYZ")

    lines = [
        "HostApp=Blender",
        "HostAppVer=%s" % bpy.app.version_string,
        'FileIn="%s"' % file_in,
        'FileOut="%s"' % file_out,
        'ProgressFile="%s"' % progress_file,
        "TargetQuadCount=%d" % opts.quads,
        "CurvatureAdaptivness=%s" % opts.adaptive,
        "ExactQuadCount=%d" % (1 if opts.exact else 0),
        "UseVertexColorMap=False",
        "UseMaterialIds=%d" % (1 if opts.material_ids else 0),
        "UseIndexedNormals=%d" % (1 if opts.normals else 0),
        "AutoDetectHardEdges=%d" % (1 if opts.hard_edges else 0),
    ]
    if sym:
        lines.append("SymAxis=%s" % sym)
        lines.append("SymLocal=1")

    with open(path, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
    return sym, lines


def run_engine(engine, settings_path, timeout_s=1800):
    """Launch xremesh.exe and wait for it as a normal subprocess.

    No timer, no modal operator: this is the whole point of the CLI path.
    """
    if not os.path.exists(engine):
        raise SystemExit("engine not found: %s" % engine)

    started = time.time()
    proc = subprocess.Popen(
        [engine, "-s", settings_path],
        stdout=subprocess.PIPE,
        stderr=subprocess.STDOUT,
        cwd=os.path.dirname(engine),
        universal_newlines=True,
    )
    # Drain output so a chatty engine cannot fill a pipe buffer and deadlock.
    output_lines = []
    while True:
        line = proc.stdout.readline()
        if line:
            output_lines.append(line.rstrip())
            if len(output_lines) <= 40:
                log("engine: %s" % line.rstrip())
        elif proc.poll() is not None:
            break
        if time.time() - started > timeout_s:
            proc.kill()
            raise SystemExit("engine timed out after %ds" % timeout_s)
    proc.wait()
    return proc.returncode, output_lines, time.time() - started


def import_result(path):
    clear_scene()
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("engine produced no mesh in %s" % path)
    return meshes


def main():
    opts = parse_args()

    log("engine   : %s" % opts.engine)
    log("input    : %s" % opts.input)
    log("output   : %s" % opts.output)

    fmt = load_input(opts.input)
    log("loaded as %s" % fmt)

    obj = pick_object(opts.object)
    before = {"object": obj.name, "verts": len(obj.data.vertices),
              "polys": len(obj.data.polygons),
              "uv_layers": [uv.name for uv in obj.data.uv_layers],
              "materials": [m.name if m else None for m in obj.data.materials]}
    log("target   : %r verts=%d polys=%d" % (obj.name, before["verts"], before["polys"]))

    ensure_uv_map(obj)

    temp_dir = tempfile.mkdtemp(prefix="qr_cli_")
    input_fbx = os.path.join(temp_dir, "inputMesh.fbx")
    output_fbx = os.path.join(temp_dir, "retopo.fbx")
    settings = os.path.join(temp_dir, "RetopoSettings.txt")
    progress = os.path.join(temp_dir, "progress.txt")

    export_fbx(obj, input_fbx)
    log("exported input fbx: %.1f KB" % (os.path.getsize(input_fbx) / 1024.0))

    sym, settings_lines = write_settings(settings, input_fbx, output_fbx, progress, opts)
    log("settings (%s):" % settings)
    for line in settings_lines:
        log("    %s" % line)

    code, engine_output, elapsed = run_engine(opts.engine, settings)
    log("engine exit=%s elapsed=%.1fs" % (code, elapsed))
    if not os.path.exists(output_fbx):
        raise SystemExit("engine produced no output mesh (exit %s)" % code)
    log("retopo fbx: %.1f KB" % (os.path.getsize(output_fbx) / 1024.0))

    meshes = import_result(output_fbx)
    result = meshes[0]
    after = {"object": result.name, "verts": len(result.data.vertices),
             "polys": len(result.data.polygons),
             "uv_layers": [uv.name for uv in result.data.uv_layers],
             "materials": [m.name if m else None for m in result.data.materials]}
    log("result   : %r verts=%d polys=%d" % (result.name, after["verts"], after["polys"]))

    out_ext = os.path.splitext(opts.output)[1].lower()
    if out_ext == ".blend":
        bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    elif out_ext == ".fbx":
        for o in bpy.context.view_layer.objects:
            o.select_set(False)
        result.select_set(True)
        bpy.context.view_layer.objects.active = result
        bpy.ops.export_scene.fbx(filepath=opts.output, use_selection=True,
                                 object_types={"MESH"}, global_scale=1.0,
                                 apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
                                 bake_space_transform=False, mesh_smooth_type="FACE",
                                 path_mode="COPY", embed_textures=False,
                                 axis_forward="-Z", axis_up="Y")
    else:
        raise SystemExit("unsupported output format: %s" % out_ext)
    log("wrote %s" % opts.output)

    report = {
        "engine": opts.engine,
        "input": opts.input,
        "output": opts.output,
        "object": opts.object,
        "settings": settings_lines,
        "symmetry": sym,
        "quads_requested": opts.quads,
        "engine_exit": code,
        "engine_seconds": round(elapsed, 2),
        "temp_dir": temp_dir,
        "before": before,
        "after": after,
    }
    report_path = os.path.splitext(opts.output)[0] + ".qr.json"
    with open(report_path, "w", encoding="utf-8") as handle:
        json.dump(report, handle, indent=2)
    log("report   : %s" % report_path)

    if not opts.keep_temp:
        import shutil

        shutil.rmtree(temp_dir, ignore_errors=True)

    log("DONE verts %d -> %d, polys %d -> %d"
        % (before["verts"], after["verts"], before["polys"], after["polys"]))


main()
