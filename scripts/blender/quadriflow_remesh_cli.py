"""Headless QuadriFlow stage-1 remesh, argument-compatible with `quad_remesh_gui_cli.py`.

QuadriFlow runs under `--background`, so unlike the QR CLI there is no window, timer or add-on. It loads
the input, remeshes `<Item>` and saves the same objects QR saves (`<Item>` and, with `--keep-source`,
`<Item>_source`). Given: target_faces=--quads, use_mesh_symmetry=(--symmetry != none),
use_preserve_boundary=True (authored openings), use_preserve_sharp=True (measured best), seed=0.
QR-only flags (--adaptive, --use-vertex-color, --fix-materials, --keep-open, --keep-small) are accepted
and ignored with a printed note. Prints exactly one QF_DONE line, or QF_FAILED and writes no output.
"""
import argparse
import json
import os
import sys
import time

import bpy, bmesh
from mathutils import Vector

QR_ONLY = {
    "adaptive": "adaptive quad count (QuadriFlow targets --quads exactly)",
    "use_vertex_color": "vertex-colour density (no QuadriFlow equivalent)",
    "fix_materials": "UV re-projection after remesh (the bake re-UVs anyway)",
    "keep_small": "keep-small pieces (QuadriFlow remeshes every component together)",
}

def log(message):
    print("[qf-cli] %s" % message, flush=True)

def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="quadriflow_remesh_cli")
    p.add_argument("--input", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--quads", type=int, default=8000)
    p.add_argument("--symmetry", default="X")
    p.add_argument("--adaptive", type=float, default=50.0)
    p.add_argument("--exact", action="store_true")
    p.add_argument("--timeout", type=float, default=1800.0)
    p.add_argument("--keep-source", action="store_true")
    p.add_argument("--keep-small", type=float, default=2.0)
    p.add_argument("--use-vertex-color", action="store_true")
    p.add_argument("--fix-materials", action="store_true")
    p.add_argument("--keep-open", action="store_true")
    p.add_argument("--report", default=None)
    p.add_argument("--preserve-sharp", type=int, default=1)
    opts, unknown = p.parse_known_args(args)
    for flag in unknown:
        log("ignored unknown argument %r" % flag)
    for name, why in QR_ONLY.items():
        if getattr(opts, name.replace("-", "_"), None) not in (None, False, 0, 0.0):
            log("ignored QR-only --%s: %s" % (name.replace("_", "-"), why))
    return opts

def clear_scene():
    for obj in list(bpy.data.objects):
        bpy.data.objects.remove(obj, do_unlink=True)

def load_input(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
    elif ext in (".fbx", ".obj"):
        clear_scene()
        if ext == ".fbx":
            bpy.ops.import_scene.fbx(filepath=path)
        else:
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
        obj = active if (active and active.type == "MESH") else next(
            (o for o in bpy.data.objects if o.type == "MESH"), None)
        if obj is None:
            raise SystemExit("no mesh object in the input")
    if obj.type != "MESH":
        raise SystemExit("object %r is %s, not MESH" % (obj.name, obj.type))
    return obj

def select_only(obj):
    for other in bpy.data.objects:
        try:
            other.select_set(False)
        except RuntimeError:
            pass
    obj.hide_select = False
    obj.hide_viewport = False
    obj.hide_render = False
    try:
        obj.hide_set(False)
    except RuntimeError:
        pass
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

def mesh_metrics(mesh):
    """Faces, face kinds, islands, boundary loops and interior valence != 4."""
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bm.faces.ensure_lookup_table()
    bm.verts.ensure_lookup_table()
    quads = sum(1 for f in bm.faces if len(f.verts) == 4)
    tris = sum(1 for f in bm.faces if len(f.verts) == 3)
    ngons = len(bm.faces) - quads - tris

    seen, islands = set(), 0
    for face in bm.faces:
        if face.index in seen:
            continue
        islands += 1
        stack = [face]
        seen.add(face.index)
        while stack:
            current = stack.pop()
            for edge in current.edges:
                for other in edge.link_faces:
                    if other.index not in seen:
                        seen.add(other.index)
                        stack.append(other)

    boundary = [e for e in bm.edges if len(e.link_faces) == 1]
    edges_of_vert = {}
    for edge in boundary:
        for vert in edge.verts:
            edges_of_vert.setdefault(vert.index, []).append(edge)
    loops, seen_v = 0, set()
    for start in edges_of_vert:
        if start in seen_v:
            continue
        loops += 1
        stack = [start]
        seen_v.add(start)
        while stack:
            index = stack.pop()
            for edge in edges_of_vert.get(index, []):
                for vert in edge.verts:
                    if vert.index not in seen_v:
                        seen_v.add(vert.index)
                        stack.append(vert.index)

    irregular = sum(1 for v in bm.verts
                    if not v.is_boundary and len(v.link_edges) != 4)
    bm.free()
    return {
        "faces": len(mesh.polygons), "quads": quads, "tris": tris, "ngons": ngons,
        "islands": islands, "boundary_loops": loops, "irregular": irregular,
        "verts": len(mesh.vertices),
    }

def world_bounds(obj):
    mw = obj.matrix_world
    pts = [mw @ Vector(corner) for corner in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi

def make_source(target):
    src = target.copy()
    src.data = target.data.copy()
    src.name = "%s_source" % target.name
    for coll in target.users_collection:
        coll.objects.link(src)
    src.hide_render = True
    return src

def preprocess(target):
    """The ONE allowed QuadriFlow fix: weld coincident verts and make normals consistent.

    Nothing is deleted or filled: authored openings and the gap between the two glove islands are
    preserved. Threshold 1e-5 m is two orders below the 2.49 mm glove gap measured on Surgical_Gloves.
    """
    bm = bmesh.new()
    bm.from_mesh(target.data)
    bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=1e-5)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.to_mesh(target.data)
    bm.free()
    target.data.update()
    log("pre-processing fix applied: remove_doubles(1e-5) + recalc_face_normals")

def save_output(opts, target):
    ext = os.path.splitext(opts.output)[1].lower()
    os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
    if ext == ".blend":
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    elif ext == ".fbx":
        select_only(target)
        bpy.ops.export_scene.fbx(
            filepath=opts.output, use_selection=True, object_types={"MESH"},
            global_scale=1.0, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
            bake_space_transform=False, use_mesh_modifiers=True, mesh_smooth_type="FACE",
            path_mode="COPY", embed_textures=False, axis_forward="-Z", axis_up="Y")
    else:
        raise SystemExit("unsupported output format: %s" % ext)
    log("wrote %s" % opts.output)

def fail(reason):
    print("QF_FAILED reason=%s" % reason.replace("\n", " ")[:300], flush=True)
    return 1

def main():
    opts = parse_args()
    started = time.time()
    log("Blender %s (background) input=%s" % (bpy.app.version_string, opts.input))
    load_input(opts.input)
    target = pick_object(opts.object)
    target_name = target.name
    before = mesh_metrics(target.data)
    before_lo, before_hi = world_bounds(target)
    log("target %r faces=%d verts=%d quads=%.1f%%"
        % (target.name, before["faces"], before["verts"],
           100.0 * before["quads"] / max(1, before["faces"])))

    if not target.data.uv_layers:
        target.data.uv_layers.new(name="UVMap")
    old_materials = [m for m in target.data.materials]
    if opts.keep_source:
        log("kept pre-remesh copy as %r" % make_source(target).name)

    original = target.data.copy()
    reason = "unknown"
    attempt = 0
    secs = 0.0
    result = None
    while attempt < 2:
        select_only(target)
        bpy.ops.object.mode_set(mode="OBJECT")
        t0 = time.time()
        try:
            result = bpy.ops.object.quadriflow_remesh(
                mode="FACES", target_faces=int(opts.quads),
                use_mesh_symmetry=(opts.symmetry or "none").upper() != "NONE",
                use_preserve_boundary=True, use_preserve_sharp=bool(opts.preserve_sharp), seed=0)
            secs = time.time() - t0
        except Exception as exc:  # noqa: BLE001
            secs = time.time() - t0
            reason = "%s: %s" % (type(exc).__name__, exc)
            result = None
            log("QuadriFlow attempt %d raised: %s" % (attempt + 1, reason))
        if result is not None and "FINISHED" in result and len(target.data.polygons) > 0:
            break
        if result is not None:
            reason = "operator returned %s (faces=%d)" % (result, len(target.data.polygons))
        if attempt == 0:
            log("retrying once after the single allowed pre-processing fix")
            target.data = original.copy()
            preprocess(target)
            attempt = 1
            continue
        return fail(reason)

    after = mesh_metrics(target.data)
    after_lo, after_hi = world_bounds(target)
    # REFUSE A CORRUPT RESULT: QuadriFlow can return FINISHED and still explode a multi-island mesh.
    # Brown_Cowboy_Boots (6 islands) came back 5.7-10.7x the source size and 1.33 m off centre; reject it.
    size_before = before_hi - before_lo
    size_after = after_hi - after_lo
    delta = ((after_lo + after_hi) - (before_lo + before_hi)) * 0.5
    span = max(size_before) or 1.0
    ratios = [size_after[i] / max(1e-9, size_before[i]) for i in range(3)]
    if delta.length > span * 0.02 or any(r > 1.5 or r < 0.67 for r in ratios):
        return fail("output moved/scaled: centre delta %.3f m, size ratios %s"
                    % (delta.length, tuple(round(r, 2) for r in ratios)))
    if not target.data.materials and old_materials:
        for mat in old_materials:
            target.data.materials.append(mat)
    target.name = target_name
    target.data.name = target_name
    save_output(opts, target)

    payload = {
        "engine": "quadriflow", "object": target_name, "blender": bpy.app.version_string,
        "quads_requested": int(opts.quads), "symmetry": opts.symmetry,
        "use_preserve_sharp": bool(opts.preserve_sharp),
        "use_preserve_boundary": True, "seed": 0, "secs": round(secs, 3),
        "before": before, "after": after, "output": os.path.abspath(opts.output),
    }
    report = opts.report or (os.path.splitext(opts.output)[0] + ".qf.json")
    with open(report, "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2)

    print("QF_DONE object=%s faces_in=%d faces_out=%d quads=%d tris=%d ngons=%d "
          "islands_in=%d islands_out=%d boundary_loops_in=%d boundary_loops_out=%d secs=%.2f"
          % (target_name, before["faces"], after["faces"], after["quads"], after["tris"], after["ngons"],
             before["islands"], after["islands"], before["boundary_loops"],
             after["boundary_loops"], secs), flush=True)
    log("DONE phase=done ok=True elapsed=%.1fs report=%s" % (time.time() - started, report))
    return 0

if __name__ == "__main__":
    sys.exit(main())
