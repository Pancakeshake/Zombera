"""Bake a Y-up orientation into the rig, then export - the convention Unity expects.

WHY. My first export read in Blender as (1.58, 0.289, 1.70) - height on Z - while the original asset reads
as (0.867, 1.713, 0.378) - height on Y. Blender's importer applies its own Y-up -> Z-up conversion, so a
straight re-import always looks upright and cannot detect the difference. Unity, however, treats an FBX as
Y-up: a file whose geometry is Z-up will arrive lying on its back.

The fix is to orient the GEOMETRY the way the exporter's axis declaration claims it is. Rotating the rig
-90 degrees about X maps Blender's +Z (height) onto +Y, so "Y up" is then true of the data and the
exporter's declaration agrees with it. Verified by measuring the round trip: the height must come back on
Z after re-import (Blender converting Y-up back to Z-up), which is what the original asset does.

Usage: blender -b --factory-startup --python bake_yup_export.py -- ^
    --mesh <rigged.blend> --output <out.fbx> [--textures <dir>] [--object Nurse] [--rotate 0]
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
    print("[yup] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="bake_yup_export")
    p.add_argument("--mesh", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--object", default="Nurse")
    p.add_argument("--textures", default=None)
    p.add_argument("--rotate", type=float, default=-90.0,
                   help="degrees about X applied to geometry before export (default -90 = Z-up -> Y-up)")
    return p.parse_args(args)


def measure(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = [min(p[i] for p in pts) for i in range(3)]
    hi = [max(p[i] for p in pts) for i in range(3)]
    ext = [hi[i] - lo[i] for i in range(3)]
    return {"verts": len(obj.data.vertices), "polys": len(obj.data.polygons),
            "uv_layers": [u.name for u in obj.data.uv_layers],
            "materials": [m.name if m else None for m in obj.data.materials],
            "extents": [round(v, 4) for v in ext],
            "height_axis": "XYZ"[ext.index(max(ext))]}


def run(opts):
    rep = STATE["report"]
    bpy.ops.wm.open_mainfile(filepath=opts.mesh)
    target = bpy.data.objects.get(opts.object)
    if target is None:
        raise SystemExit("object %r not found" % opts.object)
    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    if arm is None:
        raise SystemExit("no armature in %s" % opts.mesh)

    rep["before"] = measure(target)
    log("before: extents=%s height_axis=%s  meshRotX=%.1f  armScale=%s"
        % (rep["before"]["extents"], rep["before"]["height_axis"],
           math.degrees(target.rotation_euler.x),
           tuple(round(v, 4) for v in arm.scale)))

    # Rotate the mesh DATA so its local height lands on Y, matching how the original asset is built.
    #
    # MEASURED, reading both files: both declare UpAxis = 1 (Y-up), and Blender's exporter writes Y-up
    # regardless of axis_up/axis_forward. The difference is in the geometry alone -
    #
    #     Nurse_Zombie.fbx   LOCAL extents (160.5, 170.0, 29.3)  height on LOCAL Y, object rotation +90 X
    #     Blender export     LOCAL extents (1.580, 0.289, 1.700) height on LOCAL Z, object rotation 0
    #
    # TRAP, and it silently voided the first two attempts: transform_apply does NOTHING to a mesh that has
    # an ARMATURE modifier - Blender will not bake a transform into skinned deformation data, so the object
    # kept reporting localHeight=Z after a -90 and a +90 rotation alike. The modifier is disabled for the
    # bake and restored afterwards.
    deps_mods = [m for m in target.modifiers if m.type == "ARMATURE"]
    for m in deps_mods:
        m.show_viewport = False

    rot = Matrix.Rotation(math.radians(opts.rotate), 4, "X")
    for obj in (target, arm):
        obj.matrix_world = rot @ obj.matrix_world
    bpy.context.view_layer.update()

    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.select_set(True)
    bpy.context.view_layer.objects.active = target
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    target.parent = arm
    target.matrix_parent_inverse = Matrix.Identity(4)
    for m in deps_mods:
        m.show_viewport = True
    bpy.context.view_layer.update()

    def local_extents(o):
        xs = [v.co.x for v in o.data.vertices]
        ys = [v.co.y for v in o.data.vertices]
        zs = [v.co.z for v in o.data.vertices]
        return (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))

    le = local_extents(target)
    log("after rotate %.0f: LOCAL extents=(%.3f, %.3f, %.3f)  local height axis=%s"
        % (opts.rotate, le[0], le[1], le[2], "XYZ"[le.index(max(le))]))
    rep["local_extents"] = [round(v, 4) for v in le]
    rep["local_height_axis"] = "XYZ"[le.index(max(le))]
    log("object transforms: mesh scale=%s  armature scale=%s"
        % (tuple(round(v, 4) for v in target.scale), tuple(round(v, 4) for v in arm.scale)))

    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    target.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = target

    os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
    # Default axis settings on purpose: the geometry has been oriented to match them.
    bpy.ops.export_scene.fbx(
        filepath=opts.output,
        use_selection=True,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_NONE",
        object_types={"MESH", "ARMATURE"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        use_tspace=True,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
        embed_textures=False,
    )
    size = os.path.getsize(opts.output)
    log("WROTE %s (%.2f MB)" % (opts.output, size / 1024 / 1024))
    rep["export"] = {"path": opts.output, "bytes": size}

    if opts.textures:
        os.makedirs(opts.textures, exist_ok=True)
        for img in bpy.data.images:
            if not img.users or img.name in {"Render Result", "Viewer Node"}:
                continue
            if not img.name.startswith(("Nurse_", "Material_")):
                continue
            stem = img.name if img.name.lower().endswith(".png") else "%s.png" % img.name
            p = os.path.join(opts.textures, stem)
            try:
                img.filepath_raw = p
                img.file_format = "PNG"
                img.save()
                log("wrote texture %s" % p)
            except Exception as exc:  # noqa: BLE001
                log("could not write %r: %s" % (img.name, exc))

    # ---- verify the round trip. Blender converts the file's Y-up back to Z-up on import, so if the
    # orientation was written correctly the height must come back on Z.
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=opts.output)
    mesh = max((o for o in bpy.data.objects if o.type == "MESH"),
               key=lambda o: len(o.data.vertices), default=None)
    if mesh is None:
        raise SystemExit("re-import produced no mesh")
    back = measure(mesh)
    log("VERIFY re-imported: extents=%s height_axis=%s" % (back["extents"], back["height_axis"]))
    back_arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    log("  armature=%s bones=%d  vgroups=%d" % (
        back_arms[0].name if back_arms else None,
        len(back_arms[0].data.bones) if back_arms else 0, len(mesh.vertex_groups)))

    checks = {
        "height_on_Z": back["height_axis"] == "Z",
        "verts_match": back["verts"] == rep["before"]["verts"],
        "polys_match": back["polys"] == rep["before"]["polys"],
        "has_uv": bool(back["uv_layers"]),
        "has_material": bool(back["materials"]),
        "has_armature": bool(back_arms),
        "has_weights": len(mesh.vertex_groups) > 0,
    }
    for k, v in checks.items():
        log("  check %-16s %s" % (k, "OK" if v else "FAIL"))
    rep["reimport"] = back
    rep["checks"] = checks
    rep["ok"] = all(checks.values())
    log("DONE_YUP ok=%s" % rep["ok"])


def main():
    opts = parse_opts()
    run(opts)
    path = os.path.splitext(opts.output)[0] + ".yup.json"
    with open(path, "w", encoding="utf-8") as fh:
        json.dump(STATE["report"], fh, indent=2)
    log("report: %s" % path)


main()
