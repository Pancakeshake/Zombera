"""Render a mesh's silhouette from the front, so its POSE is visible rather than inferred from bounds.

A remesh handed a POSED armature can come back in the rest pose (or vice versa), and the give-away is the
arm span: a T-pose measures roughly the character's height across, an A-pose or a run cycle much less.
Bounds alone cannot distinguish "different pose" from "different scale", so this makes it something you
look at.

Usage:
    blender -b --factory-startup --python scripts/blender/render_mesh_silhouette.py -- ^
        --input <file.blend|fbx> --out <png> --object <name> [--tile 512]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Vector


def log(m):
    print("[sil] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="render_mesh_silhouette")
    p.add_argument("--input", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--res", type=int, default=512)
    return p.parse_args(args)


def main():
    opts = parse_opts()

    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)

    ext = os.path.splitext(opts.input)[1].lower()
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=opts.input)
    else:
        bpy.ops.import_scene.fbx(filepath=opts.input)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if opts.object:
        meshes = [m for m in meshes if m.name == opts.object] or meshes
    # Retopo runs leave both a result and a 'Retopo_<name>' engine duplicate; prefer the plain name.
    meshes = [m for m in meshes if not m.name.startswith("Retopo_")] or meshes
    if not meshes:
        raise SystemExit("no mesh")
    obj = meshes[0]

    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    log("mesh '%s'  verts=%d polys=%d" % (obj.name, len(obj.data.vertices), len(obj.data.polygons)))
    log("  world X[%.3f..%.3f] Y[%.3f..%.3f] Z[%.3f..%.3f]" % (lo.x, hi.x, lo.y, hi.y, lo.z, hi.z))
    span = hi.x - lo.x
    height = hi.z - lo.z
    log("  arm span / height = %.3f   (T-pose ~1.0+, A-pose or running much less)"
        % (span / height if height else 0))

    # Flat white emission, so the silhouette is unambiguous and lighting cannot be confused for shape.
    mat = bpy.data.materials.new("sil")
    mat.use_nodes = True
    nt = mat.node_tree
    for n in list(nt.nodes):
        nt.nodes.remove(n)
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    emit.inputs[0].default_value = (1.0, 1.0, 1.0, 1.0)
    emit.inputs[1].default_value = 1.0
    nt.links.new(emit.outputs[0], out.inputs[0])
    obj.data.materials.clear()
    obj.data.materials.append(mat)

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 8
    scene.cycles.use_denoising = False
    scene.render.resolution_x = opts.res
    scene.render.resolution_y = int(opts.res * 1.3)
    scene.render.film_transparent = False

    world = bpy.data.worlds.new("sil_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.02, 0.02, 0.03, 1.0)
    scene.world = world

    cam_data = bpy.data.cameras.new("sil_cam")
    cam_data.type = "ORTHO"
    cam_data.ortho_scale = max(height, span) * 1.15
    cam = bpy.data.objects.new("sil_cam", cam_data)
    scene.collection.objects.link(cam)
    cam.location = ((lo.x + hi.x) / 2, -5.0, (lo.z + hi.z) / 2)
    cam.rotation_euler = (math.radians(90), 0, 0)
    scene.camera = cam

    scene.render.filepath = opts.out
    scene.render.image_settings.file_format = "PNG"
    bpy.ops.render.render(write_still=True)
    log("wrote %s" % opts.out)
    log("DONE_SIL")


main()
