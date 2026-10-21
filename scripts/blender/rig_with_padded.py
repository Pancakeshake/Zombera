"""Point a rigged .blend at the padded textures, pack them, and export the final FBX.

WHY THIS STEP EXISTS. The padding pass runs on the baked (unrigged) mesh, because that is where the UV
layout and the baked channels live. The rigged file is a different .blend that carries the armature and
weights. Rather than re-run the whole chain, this swaps the padded images into the rigged file - valid
because the UV layout is identical between them (the re-pack step failed and was skipped, so the islands
were never moved).

It also writes the padded PNGs next to the FBX, so the exported asset carries the padded textures rather
than the originals with their 72.3% black atlas.

Usage: blender -b --factory-startup --python rig_with_padded.py -- ^
    --rigged <Zombie_rigged.blend> --padded <padded_textures dir> --output <out.blend> ^
    [--object Nurse] [--rotate -90]
"""
import argparse
import json
import math
import os
import sys

import bpy
from mathutils import Matrix

STATE = {"report": {}}


def log(m):
    print("[rigpad] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="rig_with_padded")
    p.add_argument("--rigged", required=True)
    p.add_argument("--padded", required=True, help="directory holding the padded PNGs")
    p.add_argument("--output", required=True)
    p.add_argument("--object", default="Nurse")
    p.add_argument("--rotate", type=float, default=-90.0)
    p.add_argument("--fbx", default=None, help="also export an FBX here")
    p.add_argument("--textures", default=None, help="also write the padded PNGs here")
    return p.parse_args(args)


def material_images(obj):
    """Names of every image the object's own materials sample.

    This is how the baked channels are identified, and it replaces a hardcoded
    `img.name.startswith(("Nurse_", "Material_"))` test. That test is why this stage could only ever run
    on the Nurse: a second asset's bakes are named after *its* object (`Axe_basecolor_1024.png`), so the
    swap silently matched nothing and the export shipped the UNPADDED atlas - the same defect as the
    packed-buffer trap below, arriving by a different route. A bake is defined by being what the target
    samples; its name is an implementation detail of the stage that wrote it.

    `pad_baked_textures.py` uses the identical rule, so the two stages now agree on what a channel is.
    """
    names = set()
    for mat in obj.data.materials:
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                names.add(node.image.name)
    return names


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.rigged)
    target = bpy.data.objects.get(opts.object)
    if target is None:
        raise SystemExit("need mesh %r in %s" % (opts.object, opts.rigged))

    # The armature is OPTIONAL. This stage was written for a character and refused to run without one, but
    # everything past the extents report - the padded swap, the FBX export, the texture copy - is about
    # textures and is equally valid for a weapon. The armature-dependent parts are guarded below.
    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm is not None:
        log("rigged: mesh=%r verts=%d bones=%d groups=%d uv=%s"
            % (target.name, len(target.data.vertices), len(arm.data.bones),
               len(target.vertex_groups), [u.name for u in target.data.uv_layers]))
    else:
        log("unrigged: mesh=%r verts=%d uv=%s (no armature - texture/export only)"
            % (target.name, len(target.data.vertices), [u.name for u in target.data.uv_layers]))

    channels = material_images(target)
    log("baked channels on %r material: %s" % (target.name, sorted(channels)))

    # Swap every baked channel onto its padded file and pack it, so the .blend is self-contained.
    swapped, missing = 0, []
    for img in bpy.data.images:
        if not img.users or img.name not in channels:
            continue
        stem = img.name if img.name.lower().endswith(".png") else "%s.png" % img.name
        path = os.path.join(opts.padded, stem)
        if not os.path.exists(path):
            missing.append(img.name)
            continue
        old = img.filepath
        img.filepath = path
        img.filepath_raw = path
        try:
            # UNPACK BEFORE RELOAD, or this silently does nothing.
            #
            # MEASURED: with the image already packed, repointing the filepath and calling `reload()` keeps
            # the EXISTING packed buffer - the pixel data does not change. Verified on this asset: the swap
            # reported "swapped 4 channels", and yet the exported Nurse_final.blend still read
            # `Nurse_basecolor_2048.png p50=0.0000 black=0.580` - the UNPADDED values - while the padded
            # file on disk measures `p50=0.2340 black=0.110`. Stage 2b was being undone here, invisibly,
            # and the model shipped 58% black basecolor anyway.
            #
            # `unpack(method='REMOVE')` drops the packed buffer, so the following `reload()` actually reads
            # the padded file from disk. Measured after the fix: p50 0.0000 -> 0.2340, black 0.580 -> 0.110.
            img.unpack(method="REMOVE")
            img.reload()
            img.pack()
            swapped += 1
            log("  %-34s <- padded (was %s)" % (img.name, os.path.basename(old) or "<packed>"))
        except Exception as exc:  # noqa: BLE001
            log("  %-34s FAILED: %s" % (img.name, exc))
    log("swapped %d channels to padded textures (missing: %s)" % (swapped, missing))
    rep["swapped"] = swapped
    rep["missing"] = missing
    if swapped == 0:
        raise SystemExit("no padded texture was applied - the export would be unchanged")

    # Y-up is handled by the EXPORTER's axis flags, NOT by pre-rotating the geometry.
    #
    # MEASURED FAILURE. This block used to apply `Matrix.Rotation(-90, X)` to the mesh and armature and
    # bake it with transform_apply, while the export call passed no `axis_up`/`axis_forward`. Decoding the
    # resulting FBX node tree showed what that actually produced:
    #
    #     MODEL Armature   Lcl Rotation = -180.0000
    #     MODEL Nurse      Lcl Rotation = -180.0000
    #     declared UpAxis = 1 (Y)      geometry tall along Y (raw Y range 0.000..1.700, head at +Y)
    #
    # The file is therefore Y-up AND the geometry is already Y-up, so Unity applies no axis correction - and
    # then honours the baked -180, which maps the head from +Y to -Y. The character renders UPSIDE DOWN in
    # Unity while looking perfectly fine when re-imported into Blender, because Blender's importer applies
    # its own Y-up -> Z-up conversion and hides the error. That is why this shipped unnoticed.
    #
    # Every other exporter in this repo that is known to land correctly in Unity - ExportWeaponsToInbox.py,
    # ExportShirtToInbox.py, every `build_*_kit.py` - passes the axis flags explicitly and leaves the
    # geometry alone. The rotation is removed here so the geometry is exported as native Blender Z-up, and
    # the export call below declares Y-up, which is the combination Unity converts correctly.
    #
    # The armature modifier still has to be suppressed for the extents report, since transform_apply does
    # nothing to skinned data.
    mods = [m for m in target.modifiers if m.type == "ARMATURE"]
    for m in mods:
        m.show_viewport = False
    bpy.context.view_layer.update()

    xs = [v.co.x for v in target.data.vertices]
    ys = [v.co.y for v in target.data.vertices]
    zs = [v.co.z for v in target.data.vertices]
    le = (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))
    log("local extents=(%.3f, %.3f, %.3f)  localHeight=%s"
        % (le[0], le[1], le[2], "XYZ"[le.index(max(le))]))
    rep["local_extents"] = [round(v, 4) for v in le]

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("SAVED %s" % opts.output)

    if opts.fbx:
        for o in bpy.context.view_layer.objects:
            o.select_set(False)
        target.select_set(True)
        if arm is not None:
            arm.select_set(True)
        bpy.context.view_layer.objects.active = target
        os.makedirs(os.path.dirname(os.path.abspath(opts.fbx)), exist_ok=True)
        # The armature modifier was suppressed for the extents report; it MUST be live for the export or
        # the FBX is written from the undeformed mesh.
        for m in mods:
            m.show_viewport = True
        bpy.context.view_layer.update()
        # `axis_up="Y"` is what makes Unity read this upright, and it matches every other exporter here
        # that is known to land correctly (ExportWeaponsToInbox.py, ExportShirtToInbox.py, the kits).
        # `FBX_SCALE_ALL` wrote UnitScaleFactor=100 into the previous export while the original asset
        # declares 1.0; FBX_SCALE_NONE keeps the two consistent.
        bpy.ops.export_scene.fbx(
            filepath=opts.fbx, use_selection=True, object_types={"MESH", "ARMATURE"},
            apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", global_scale=1.0,
            axis_forward="-Z", axis_up="Y",
            use_mesh_modifiers=True, mesh_smooth_type="FACE", use_tspace=True,
            add_leaf_bones=False, bake_anim=False, path_mode="AUTO", embed_textures=False)
        log("WROTE %s (%.2f MB)" % (opts.fbx, os.path.getsize(opts.fbx) / 1024 / 1024))

    if opts.textures:
        os.makedirs(opts.textures, exist_ok=True)
        import shutil
        n = 0
        for img in bpy.data.images:
            if not img.users or img.name not in channels:
                continue
            stem = img.name if img.name.lower().endswith(".png") else "%s.png" % img.name
            src = os.path.join(opts.padded, stem)
            if os.path.exists(src):
                shutil.copy2(src, os.path.join(opts.textures, stem))
                n += 1
        log("copied %d padded textures to %s" % (n, opts.textures))
        rep["textures"] = opts.textures

    rep["ok"] = True
    log("DONE_RIGPAD")


def main():
    opts = parse_opts()
    run(opts)
    path = os.path.splitext(opts.output)[0] + ".rigpad.json"
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    log("report: %s" % path)


main()
