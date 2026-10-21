"""Re-export a rigged retopo so its FBX coordinates carry the magnitude Unity's import expects.

THE PROBLEM, measured from Unity's own import data rather than inferred. Unity reports `fileScale = 0.01`
for these FBX files - the same value it reports for the shipping character FBXs - and multiplies the file's
coordinates by it. For a shipping character that is correct, because its file holds ~170-unit coordinates
and 170 x 0.01 = 1.70 m. The retopo's file holds ~1.7-unit coordinates, so the same 0.01 turns a 1.7 m
character into 17 mm, and a 17 mm mesh cannot bind to a skeleton whose bones sit at metre distances. The
render is a collapsed star, and nothing in the asset inspector says why.

    dense   raw 125.7 x 170.0   x 0.01  ->  1.257 x 1.700 m     correct
    retopo  raw   1.257 x   1.7 x 0.01  ->  0.0126 x 0.017 m   100x too small

Probed by re-importing under four importer configurations: `useFileScale=false, globalScale=1` recovers the
retopo's raw magnitudes as 125.7357 x 34.6957 x 170.0000 - the right proportions, uniformly 100x down, and
the bindpose inverse translation moves 0.0096 -> 0.9586 with it. So the geometry, the axis convention, the
bone names and the weights are all already correct. ONE NUMBER is wrong: the file's coordinate magnitude.

THE FIX IS THEREFORE AN EXPORT PARAMETER, NOT A REBUILD. `global_scale` multiplies the exported coordinates
without touching the scene, so the mesh, the bone transforms and the bindposes all scale together and stay
consistent with each other. Scaling the scene instead (mesh vertices x100, armature object scale 0.01) gives
the same geometry but a different file SKELETON, which is not wanted: the shipping prefab's skeleton is the
one that will drive this mesh.

Verified on export by re-importing into an empty scene and checking that the LOCAL coordinates now read in
the same magnitude as a reference shipping FBX of the same rig.

Usage:
    blender -b --factory-startup --python scripts/blender/export_retopo_centimetres.py -- ^
        --rigged <rigged.blend> --fbx <out.fbx> --reference-fbx <a shipping character FBX of the same rig> ^
        [--object char1] [--factor 100]
"""
import argparse
import os
import sys

import bpy
from mathutils import Vector


def log(m):
    print("[cm-export] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="export_retopo_centimetres")
    p.add_argument("--rigged", required=True, help="the _rigged.blend holding the retopo mesh + its armature")
    p.add_argument("--fbx", required=True)
    p.add_argument("--object", default="char1")
    p.add_argument("--armature", default=None)
    p.add_argument("--factor", type=float, default=100.0,
                   help="export coordinate multiplier (default 100, the reciprocal of Unity's fileScale)")
    p.add_argument("--reference-fbx", dest="reference_fbx", default=None,
                   help="a shipping source FBX of the same rig, to compare magnitudes against")
    p.add_argument("--out-blend", dest="out_blend", default=None)
    return p.parse_args(args)


def world_bounds(obj):
    if obj.type == "MESH":
        pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    else:
        pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    if not pts:
        return (0.0, 0.0, 0.0), 0.0
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return hi - lo, hi.z


def describe(label):
    out = {}
    for o in bpy.data.objects:
        if o.type == "ARMATURE":
            out["armature"] = o.name
            out["armature_scale"] = tuple(round(v, 6) for v in o.scale)
            out["bones"] = len(o.data.bones)
        if o.type == "MESH":
            size, top = world_bounds(o)
            out["mesh"] = o.name
            out["verts"] = len(o.data.vertices)
            out["tris"] = sum(len(p.vertices) - 2 for p in o.data.polygons)
            out["world_top_z"] = round(top, 4)
            out["world_size"] = tuple(round(v, 4) for v in size)
            zs = [v.co.z for v in o.data.vertices]
            out["local_z"] = (round(min(zs), 4), round(max(zs), 4)) if zs else None
    log("  %-16s %s" % (label, out))
    return out


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=os.path.abspath(opts.rigged))

    obj = bpy.data.objects.get(opts.object)
    if obj is None:
        obj = next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh in %s" % opts.rigged)
    arm = bpy.data.objects.get(opts.armature) if opts.armature else obj.find_armature()
    if arm is None:
        raise SystemExit("mesh '%s' has no armature; refusing to export a static mesh" % obj.name)

    weighted = sum(1 for v in obj.data.vertices if any(g.weight > 0 for g in v.groups))
    log("source '%s' verts=%d tris=%d weighted=%d/%d  armature '%s' bones=%d"
        % (obj.name, len(obj.data.vertices), sum(len(p.vertices) - 2 for p in obj.data.polygons),
           weighted, len(obj.data.vertices), arm.name, len(arm.data.bones)))
    if weighted != len(obj.data.vertices):
        raise SystemExit("only %d/%d vertices are weighted - a re-export would ship an unskinned mesh"
                         % (weighted, len(obj.data.vertices)))

    before = describe("before")

    # ---- The whole change: multiply the MESH DATA, and set the ARMATURE's object scale to the reciprocal.
    #
    # NOT `global_scale`. Measured, and it is the trap: `export_scene.fbx(global_scale=100)` writes the factor
    # as a NODE SCALE on the armature - the re-import comes back with `armature_scale=(100,100,100)` while the
    # mesh's local coordinates stay at 1.7. Unity reads the mesh's own bindposes from inside that node, and
    # they stayed metre-scale: measured 0.0096 against the shipping rig's 0.9586. The world bounds looked
    # right (1.2574 x 1.7000) and the bind was still wrong - the half-fix that renders as a collapsed figure
    # while every number on the asset page looks fine.
    #
    # And NOT `arm.scale = factor` either. Measured: the mesh is a CHILD of the armature, so scaling the
    # armature up 100 moves the mesh 100x in world space too - the run reported world height 16999.998 for a
    # 1.7 m character. The mesh's vertices were already scaled by hand, so the armature must be scaled the
    # OTHER way to cancel its effect on the child while still passing 0.01 through to the exported rig.
    #
    #   mesh vertices  x factor          -> file coordinates in the shipping magnitude (~170)
    #   armature scale  1 / factor       -> world placement unchanged (1.70 m)
    #
    # Scaling the DATA rather than the export means the vertices, the bone rest positions and the bindposes
    # all move together, so the deform relationship survives.
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj

    for v in obj.data.vertices:
        v.co *= opts.factor
    obj.data.update()
    log("scaled %d vertices x%g" % (len(obj.data.vertices), opts.factor))

    arm.scale = (1.0 / opts.factor, 1.0 / opts.factor, 1.0 / opts.factor)
    bpy.context.view_layer.update()
    log("set armature '%s' object scale to %s" % (arm.name, tuple(round(v, 6) for v in arm.scale)))

    after = describe("after")
    # The character must not move: this is a units change, not a resize. If the world bounds grew, the mesh
    # and the rig did not scale together.
    if before.get("world_size") and after.get("world_size") and before["world_size"][2]:
        ratio = after["world_size"][2] / before["world_size"][2]
        log("  world height %s -> %s  (ratio %.4f, must be 1.0)"
            % (before["world_size"][2], after["world_size"][2], ratio))
        if abs(ratio - 1.0) > 0.01:
            raise SystemExit("the scale moved the character (world height x%.3f); the mesh and the armature "
                             "did not scale together - refusing to export" % ratio)

    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    arm.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=os.path.abspath(opts.fbx),
        use_selection=True,
        object_types={"MESH", "ARMATURE"},
        apply_scale_options="FBX_SCALE_NONE",
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="COPY",
        embed_textures=False,
        use_mesh_modifiers=False,
        use_armature_deform_only=False,
    )
    log("WROTE %s (%d bytes)" % (opts.fbx, os.path.getsize(opts.fbx)))

    if opts.out_blend:
        bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opts.out_blend))
        log("saved %s" % opts.out_blend)

    # ---- Re-import and verify. `export_scene.fbx` returning says nothing about what landed in the file.
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.abspath(opts.fbx))
    result = describe("re-imported")

    reference = None
    if opts.reference_fbx and os.path.exists(opts.reference_fbx):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=os.path.abspath(opts.reference_fbx))
        reference = describe("reference")

    # LOCAL coordinates in the file are what Unity multiplies by fileScale, so the check that matters is
    # that they now read in the same magnitude as a shipping character's.
    local = result.get("local_z")
    if local and local[1] < 10.0:
        raise SystemExit("the exported mesh still has small local coordinates (local Z %s); Unity's 0.01 "
                         "fileScale would shrink it again" % (local,))
    if reference and reference.get("local_z") and local:
        ratio = local[1] / reference["local_z"][1] if reference["local_z"][1] else 0
        log("  CHECK local Z max: retopo=%.2f reference=%.2f  ratio=%.3f  (want ~1.0)"
            % (local[1], reference["local_z"][1], ratio))
        if not (0.5 <= abs(ratio) <= 2.0):
            raise SystemExit("the exported coordinates are %.2fx the reference rig's; Unity would scale this "
                             "mesh wrongly" % ratio)

    log("DONE_CM_EXPORT")


main()
