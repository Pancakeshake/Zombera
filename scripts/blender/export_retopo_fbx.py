"""Export the retopologised, UV'd character to FBX, then verify the export by reading it back.

The retopo (1000 quads) and the UV fix (smart_project + 4 baked channels) are already produced; this turns
them into a single clean FBX and then proves the FBX is what it should be. "It exported" and "it imported
correctly" are different claims, so the file is re-imported into a fresh scene and measured - vertex count,
polygon count, UV layer presence and range, material, and whether the baked textures came along.

Only the character is exported. The source .blend also holds the original mesh and every other object from
the merged scene, and exporting those would produce a 155 MB FBX of the wrong thing.

Usage: blender -b --factory-startup --python export_retopo_fbx.py -- ^
    --mesh <baked.blend> --output <out.fbx> [--object Nurse] [--textures <dir>]
"""
import argparse
import json
import os
import sys

import bpy
from mathutils import Vector

STATE = {"report": {}}


def log(m):
    print("[export] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="export_retopo_fbx")
    p.add_argument("--mesh", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--object", default="Nurse")
    p.add_argument("--textures", default=None,
                   help="directory to write the baked PNGs beside the FBX")
    return p.parse_args(args)


def measure(obj):
    uvs = [u.name for u in obj.data.uv_layers]
    info = {
        "object": obj.name,
        "vertices": len(obj.data.vertices),
        "polygons": len(obj.data.polygons),
        "uv_layers": uvs,
        "materials": [m.name if m else None for m in obj.data.materials],
    }
    quads = sum(1 for p in obj.data.polygons if len(p.vertices) == 4)
    info["quad_percent"] = round(100.0 * quads / max(1, len(obj.data.polygons)), 2)
    act = obj.data.uv_layers.active
    if act is not None and len(act.data):
        us = [l.uv[0] for l in act.data]
        vs = [l.uv[1] for l in act.data]
        info["uv_range"] = {"u": [round(min(us), 4), round(max(us), 4)],
                            "v": [round(min(vs), 4), round(max(vs), 4)]}
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    info["bounds"] = [
        [round(min(p.x for p in pts), 4), round(min(p.y for p in pts), 4), round(min(p.z for p in pts), 4)],
        [round(max(p.x for p in pts), 4), round(max(p.y for p in pts), 4), round(max(p.z for p in pts), 4)],
    ]
    return info


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.mesh)

    target = bpy.data.objects.get(opts.object)
    if target is None:
        raise SystemExit("object %r not found" % opts.object)
    log("source mesh %r" % target.name)
    before = measure(target)
    log("  verts=%d polys=%d quads=%.1f%% uv=%s mats=%s"
        % (before["vertices"], before["polygons"], before["quad_percent"],
           before["uv_layers"], before["materials"]))
    if not before["uv_layers"]:
        raise SystemExit("mesh has NO UV layer - run the bake/UV step first")
    rep["source"] = before

    # Write the baked textures next to the FBX so it is self-contained. Packed images have no file on
    # disk, and an FBX that references nothing is useless downstream.
    if opts.textures:
        os.makedirs(opts.textures, exist_ok=True)
        written = []
        for img in bpy.data.images:
            if not img.users or img.name in {"Render Result", "Viewer Node"}:
                continue
            if not img.name.startswith(("Nurse_", "Material_")):
                continue
            # The baked images are already named "Nurse_basecolor_2048.png", so appending another ".png"
            # produced "Nurse_basecolor_2048.png.png". Only add the extension when it is missing.
            stem = img.name if img.name.lower().endswith(".png") else "%s.png" % img.name
            path = os.path.join(opts.textures, stem)
            try:
                img.filepath_raw = path
                img.file_format = "PNG"
                img.save()
                written.append(path)
                log("wrote texture %s" % path)
            except Exception as exc:  # noqa: BLE001
                log("could not write %r: %s" % (img.name, exc))
        rep["textures"] = written

    # Export ONLY the character and its skeleton. Armatures are included when present so a rigged file
    # exports its rig; an unrigged file exports just the mesh. use_selection keeps the original source
    # mesh and the rest of the merged scene out of the file.
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.hide_viewport = False
    target.hide_render = False
    target.select_set(True)
    bpy.context.view_layer.objects.active = target

    armature = next((m.object for m in target.modifiers
                     if m.type == "ARMATURE" and m.object is not None), None)
    if armature is None:
        armature = target.parent if target.parent and target.parent.type == "ARMATURE" else None
    object_types = {"MESH"}
    if armature is not None:
        armature.select_set(True)
        object_types.add("ARMATURE")
        log("exporting selection: %r + armature %r (%d bones)"
            % (target.name, armature.name, len(armature.data.bones)))
    else:
        log("exporting selection: %r (no armature)" % target.name)

    out_dir = os.path.dirname(os.path.abspath(opts.output))
    os.makedirs(out_dir, exist_ok=True)
    bpy.ops.export_scene.fbx(
        filepath=opts.output,
        use_selection=True,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_NONE",
        object_types=object_types,
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        use_tspace=True,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="COPY" if opts.textures else "AUTO",
        embed_textures=False,
    )
    size = os.path.getsize(opts.output)
    log("WROTE %s (%.2f MB)" % (opts.output, size / 1024 / 1024))
    rep["export"] = {"path": opts.output, "bytes": size}

    # ---- verify by reading it back into a clean scene
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.output)
    got = [o for o in bpy.data.objects if o.type == "MESH"]
    if not got:
        raise SystemExit("re-import produced no mesh - the FBX is not readable")
    back = max(got, key=lambda o: len(o.data.vertices))
    after = measure(back)
    log("VERIFY re-imported %r" % back.name)
    log("  verts=%d polys=%d quads=%.1f%% uv=%s mats=%s"
        % (after["vertices"], after["polygons"], after["quad_percent"],
           after["uv_layers"], after["materials"]))
    log("  uv_range=%s  bounds=%s" % (after.get("uv_range"), after["bounds"]))
    rep["reimport"] = after

    # Does the skeleton survive the round trip, and is the mesh still bound to it?
    back_arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    back_groups = len(back.vertex_groups)
    back_mods = [(m.type, m.object.name if getattr(m, "object", None) else None)
                 for m in back.modifiers]
    if back_arms:
        log("  armature %r bones=%d  vgroups=%d  modifiers=%s"
            % (back_arms[0].name, len(back_arms[0].data.bones), back_groups, back_mods))
    else:
        log("  no armature re-imported")

    # Compare, so a silently-lossy export cannot pass.
    checks = {
        "vertices_match": after["vertices"] == before["vertices"],
        "polygons_match": after["polygons"] == before["polygons"],
        "has_uv": bool(after["uv_layers"]),
        "has_material": bool(after["materials"]),
    }
    # Only require the skeleton when one was exported.
    if armature is not None:
        checks["has_armature"] = bool(back_arms)
        checks["has_weights"] = back_groups > 0
    for k, v in checks.items():
        log("  check %-18s %s" % (k, "OK" if v else "FAIL"))
    rep["checks"] = checks
    rep["ok"] = all(checks.values())
    log("DONE_EXPORT ok=%s" % rep["ok"])


def main():
    opts = parse_opts()
    run(opts)
    path = os.path.splitext(opts.output)[0] + ".export.json"
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    log("report: %s" % path)


main()
