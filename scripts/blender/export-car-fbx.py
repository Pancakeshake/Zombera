"""Export a multi-object prop (a car body plus its four wheels) to one FBX, with its textures on disk.

WHY THIS IS NOT `rig_with_padded.py`. That stage exists to swap padded bakes into a rigged file and is
built around exactly one subject object with exactly one baked material - it takes `--object`, and every
loop in it is scoped to that object. A split car is five objects that share one material, and running the
single-subject exporter on it would ship the body and silently drop all four wheels.

TEXTURES ARE WRITTEN OUT AS PNGs. The source cars keep their textures packed inside the .blend, which is
right for the master and useless for Unity - an FBX does not carry them. Every image a material actually
samples is written next to the FBX, and images that nothing samples are skipped, using the same
"what the material samples is the definition of what it needs" rule as the pad and export stages.

Usage:
    blender -b --factory-startup --python export-car-fbx.py -- ^
        --blend <in.blend> --fbx <out.fbx> [--textures <dir>] [--name Sedan] [--report <path.json>]
"""
import argparse
import json
import os
import re
import shutil
import sys

import bpy

STATE = {"report": {}}


def log(m):
    print("[carfbox] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="export-car-fbx")
    p.add_argument("--blend", required=True)
    p.add_argument("--fbx", required=True)
    p.add_argument("--textures", default=None)
    p.add_argument("--name", default=None)
    p.add_argument("--join", action="store_true",
                   help="merge every mesh into one object before export (one draw call, no wheel pivots)")
    p.add_argument("--parent-wheels", dest="parent_wheels", action="store_true",
                   help="make the body the root and parent the wheels under it, keeping their pivots")
    p.add_argument("--save-blend", dest="save_blend", default=None,
                   help="also save the assembled scene here, so the .blend on disk has the same structure "
                        "as the FBX instead of only the pre-export objects")
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def safe(name):
    """A filename Unity will accept. Material image names here look like `Image_0.017`, and a second dot
    confuses some importers into reading `.017` as the extension."""
    return re.sub(r"[^A-Za-z0-9_.-]", "_", name).replace(".", "_")


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("no mesh objects in %s" % opts.blend)

    # ---- JOIN, for the distant LOD tiers.
    #
    # The body-plus-four-wheels split exists so a wheel can rotate and so the cut is clean; neither matters
    # at 40 m, where the cost does. Five objects is five draw calls, and fifty cars is 250 - which in a game
    # with RTS squad mechanics bites long before triangle count does. Joining here rather than in the
    # decimate stage keeps the split available for LOD0, where the pivots are the whole point.
    if opts.join and len(meshes) > 1:
        target = max(meshes, key=lambda o: len(o.data.polygons))
        bpy.ops.object.select_all(action="DESELECT")
        for o in meshes:
            o.hide_render = False
            o.select_set(True)
        bpy.context.view_layer.objects.active = target
        try:
            # `join` is context-sensitive; an explicit override is what makes it work under --background.
            with bpy.context.temp_override(active_object=target, selected_editable_objects=meshes,
                                           selected_objects=meshes):
                bpy.ops.object.join()
            log("joined %d objects into %r (single draw call)" % (len(meshes), target.name))
        except Exception as exc:  # noqa: BLE001
            log("JOIN FAILED: %s: %s - exporting %d separate objects instead"
                % (type(exc).__name__, exc, len(meshes)))
        meshes = [o for o in bpy.data.objects if o.type == "MESH"]

    # ---- PARENT the wheels under the body, for a real transform hierarchy.
    #
    # This is the alternative to joining, and for a vehicle it is usually the better one. Joining collapses
    # five objects into one mesh: one draw call, but the wheels are now welded to the shell and can never
    # turn again. Parenting keeps them separate objects - so each still spins on its own axle - while making
    # the body the root, so moving or rotating the car moves everything with it. Without a parent, dragging
    # the body leaves four wheels behind at the origin, which is the usual way a split vehicle is discovered
    # to be five unrelated objects.
    #
    # The body is chosen as the LARGEST mesh rather than by name, so this works on any asset whose parts are
    # not named the way this pipeline names them.
    #
    # `matrix_parent_inverse` is what keeps the children still: parenting in Blender re-interprets a child's
    # local transform as relative to its new parent, so without it every wheel jumps by the body's offset.
    if opts.parent_wheels and len(meshes) > 1:
        body = max(meshes, key=lambda o: len(o.data.polygons))
        kids = [o for o in meshes if o is not body]
        for k in kids:
            keep = k.matrix_world.copy()
            k.parent = body
            k.matrix_parent_inverse = body.matrix_world.inverted()
            k.matrix_world = keep
        log("parented %d object(s) under the body %r (pivots kept)" % (len(kids), body.name))
        for k in kids:
            log("  %-26s parent=%-20s local origin=(%.3f, %.3f, %.3f)"
                % (k.name, body.name, k.matrix_world.translation.x, k.matrix_world.translation.y,
                   k.matrix_world.translation.z))

    if opts.save_blend:
        bpy.ops.wm.save_as_mainfile(filepath=opts.save_blend)
        log("SAVED %s (the .blend now matches what the FBX carries)" % opts.save_blend)

    bpy.context.view_layer.update()
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    total_tris = 0
    for o in meshes:
        o.hide_render = False
        o.select_set(True)
        total_tris += sum(len(p.vertices) - 2 for p in o.data.polygons)
    bpy.context.view_layer.objects.active = meshes[0]

    os.makedirs(os.path.dirname(os.path.abspath(opts.fbx)), exist_ok=True)
    # Identical flags to every other exporter in this repo that is known to land correctly in Unity.
    # `axis_up="Y"` with untouched Z-up geometry is the combination that imports upright; a baked
    # pre-rotation on top of it is what shipped an upside-down character (finding 6).
    bpy.ops.export_scene.fbx(
        filepath=opts.fbx, use_selection=True, object_types={"MESH"},
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", global_scale=1.0,
        axis_forward="-Z", axis_up="Y",
        use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=True,
        add_leaf_bones=False, bake_anim=False, path_mode="AUTO", embed_textures=False)
    log("WROTE %s (%.2f MB) objects=%d tris=%d"
        % (opts.fbx, os.path.getsize(opts.fbx) / 1024 / 1024, len(meshes), total_tris))
    rep.update({"objects": [o.name for o in meshes], "tris": total_tris,
                "fbx": opts.fbx, "fbx_mb": round(os.path.getsize(opts.fbx) / 1024 / 1024, 2)})

    if opts.textures:
        os.makedirs(opts.textures, exist_ok=True)
        wanted = set()
        for o in meshes:
            for mat in o.data.materials:
                if mat is None or not mat.use_nodes:
                    continue
                for node in mat.node_tree.nodes:
                    if node.type == "TEX_IMAGE" and node.image is not None:
                        wanted.add(node.image.name)
        written = []
        for name in sorted(wanted):
            img = bpy.data.images.get(name)
            if img is None:
                continue
            out = os.path.join(opts.textures, "%s.png" % safe(name))
            try:
                # A packed image has no file on disk to copy, so it is re-saved through Blender.
                img.filepath_raw = out
                img.file_format = "PNG"
                img.save()
                written.append((os.path.basename(out), round(os.path.getsize(out) / 1024 / 1024, 2)))
            except Exception as exc:  # noqa: BLE001
                log("  FAILED to write %r: %s: %s" % (name, type(exc).__name__, exc))
        log("wrote %d texture(s) to %s" % (len(written), opts.textures))
        for w in written:
            log("  %-40s %.2f MB" % w)
        rep["textures"] = written
        if not written:
            log("WARNING no textures were written - the FBX will import untextured")

    rep["ok"] = True
    log("DONE_CARFBX")


def main():
    opts = parse_opts()
    run(opts)
    path = opts.report or (os.path.splitext(opts.fbx)[0] + ".export.json")
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    print("[carfbox] report: %s" % path)


main()
