"""Line up every retopo a batch produced, so they can be seen together in one render.

A table of vertex counts cannot show whether nine characters actually look right, and the failure modes
that reached the screen in this project - smeared UVs, untextured white silhouettes - are all invisible in
a stats dump. This assembles the batch into a single scene, strips each to a plain static mesh so they all
sit in the same space regardless of how their rigs differ, spaces them along one axis, and frames them.

Usage:
    blender -b --factory-startup --python scripts/blender/lineup_batch_retopos.py -- ^
        --dir <batch dir> --output <lineup.blend> [--spacing 1.1]
"""
import argparse
import glob
import os
import sys

import bpy
from mathutils import Matrix, Vector


def log(m):
    print("[lineup] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="lineup_batch_retopos")
    p.add_argument("--dir", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--spacing", type=float, default=1.15)
    p.add_argument("--recursive", action="store_true",
                   help="search subfolders too - the batch writes one folder per character")
    return p.parse_args(args)


def world_bounds(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def main():
    opts = parse_opts()
    pattern = os.path.join(opts.dir, "**", "*_rigged.blend") if opts.recursive \
        else os.path.join(opts.dir, "*_rigged.blend")
    files = sorted(glob.glob(pattern, recursive=opts.recursive))
    if not files:
        raise SystemExit("no *_rigged.blend matching %s" % pattern)

    # Start from an empty scene; everything that matters is imported.
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    placed = []
    for i, path in enumerate(files):
        name = os.path.basename(path).replace("_rigged.blend", "")

        # Append just the mesh, by asking the library what it holds rather than guessing a name.
        with bpy.data.libraries.load(path, link=False) as (src, dst):
            dst.objects = [n for n in src.objects]
        mesh = None
        for o in dst.objects:
            if o is None:
                continue
            if o.type == "MESH" and mesh is None:
                mesh = o
            else:
                bpy.data.objects.remove(o, do_unlink=True)
        if mesh is None:
            log("  %-22s no mesh - skipped" % name)
            continue

        if not mesh.users_collection:
            scene.collection.objects.link(mesh)

        # Strip to a static mesh: drop the rig, apply the transforms. The point of the lineup is the
        # appearance of the geometry and its texture, so a live armature would only add a way to fail.
        arm = mesh.find_armature()
        world = mesh.matrix_world.copy()
        mesh.parent = None
        mesh.matrix_world = world
        for m in list(mesh.modifiers):
            mesh.modifiers.remove(m)
        if arm is not None:
            bpy.data.objects.remove(arm, do_unlink=True)
        for o in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
            bpy.data.objects.remove(o, do_unlink=True)

        bpy.ops.object.select_all(action="DESELECT")
        mesh.select_set(True)
        bpy.context.view_layer.objects.active = mesh
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

        # Space along X, feet on the ground.
        lo, hi = world_bounds(mesh)
        mesh.location = ((i - (len(files) - 1) / 2.0) * opts.spacing, 0.0, -lo.z)
        bpy.context.view_layer.update()

        tex = 0
        for mat in mesh.data.materials:
            if mat and mat.use_nodes:
                tex += sum(1 for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image)
        lo2, hi2 = world_bounds(mesh)
        log("  %-22s verts=%d polys=%d textures=%d  height=%.3f  x=%.2f"
            % (name, len(mesh.data.vertices), len(mesh.data.polygons), tex,
               hi2.z - lo2.z, mesh.location.x))
        placed.append(mesh)

    log("placed %d character(s)" % len(placed))
    if not placed:
        raise SystemExit("nothing was placed")

    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    log("saved %s" % opts.output)
    log("DONE_LINEUP")


main()
