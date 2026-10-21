"""Render the baked character and the original side by side under identical lighting.

Every numeric comparison in this investigation has been a value read through some transfer function, and
they have disagreed with each other by more than the effect being measured. This removes the argument:
one scene, one light, one camera, both materials on the SAME geometry, so the only difference between
the two halves of the image is the texture.

The failure mode this is built to expose: if the baked material is genuinely about half the original's
brightness, the two halves differ visibly in the render regardless of how any of the numbers are read.

Usage:
    blender -b --factory-startup --python scripts/blender/render_baked_vs_source.py -- ^
        --blend <Nurse_baked.blend> --target Nurse --source Nurse_source --out <png>
"""
import argparse
import math
import sys

import bpy


def log(m):
    print("[render] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="render_baked_vs_source")
    p.add_argument("--blend", required=True)
    p.add_argument("--target", default="Nurse")
    p.add_argument("--source", default="Nurse_source")
    p.add_argument("--out", required=True)
    p.add_argument("--res", type=int, default=768)
    return p.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    target = bpy.data.objects.get(opts.target)
    source = bpy.data.objects.get(opts.source)
    if target is None or source is None:
        raise SystemExit("target %r or source %r not found" % (opts.target, opts.source))

    baked_mat = next((m for m in target.data.materials if m), None)
    source_mat = next((m for m in source.data.materials if m), None)
    log("baked material '%s'  source material '%s'"
        % (baked_mat.name if baked_mat else None, source_mat.name if source_mat else None))

    # Two copies of the SAME geometry, side by side. Using one mesh for both halves means any difference
    # in the render is the material and nothing else - not silhouette, not normals, not UV layout.
    base_mesh = target.data
    right = target
    right.name = "cmp_baked"
    right.data = base_mesh
    right.location = (0.0, 0.0, 0.0)
    right.data.materials.clear()
    right.data.materials.append(baked_mat)

    left = bpy.data.objects.new("cmp_source", base_mesh)
    bpy.context.scene.collection.objects.link(left)
    left.location = (0.0, 0.0, 0.0)
    # A separate mesh datablock, so the material assignment is independent of the right-hand copy.
    left.data = base_mesh.copy()
    left.data.materials.clear()
    left.data.materials.append(source_mat)

    # Side by side, using the object's own width so the gap scales with the model.
    width = max(target.dimensions.x, 0.5)
    offset = width * 0.75
    left.location = (-offset, 0.0, 0.0)
    right.location = (offset, 0.0, 0.0)

    height = target.dimensions.z
    centre_z = height / 2.0

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = False
    scene.render.resolution_x = opts.res
    scene.render.resolution_y = int(opts.res * 1.15)
    scene.render.film_transparent = False

    # Neutral world so nothing is lit by a coloured sky.
    world = bpy.data.worlds.new("cmp_world")
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
    bg.inputs[1].default_value = 1.0
    scene.world = world

    # ONE key light, front-left and above: a single direction means a shading difference between the two
    # halves cannot be blamed on the lighting rig.
    key = bpy.data.lights.new("cmp_key", type="SUN")
    key.energy = 3.0
    key.angle = math.radians(15)
    key_obj = bpy.data.objects.new("cmp_key", key)
    scene.collection.objects.link(key_obj)
    key_obj.rotation_euler = (math.radians(55), 0.0, math.radians(-35))

    # Camera framing both copies.
    cam_data = bpy.data.cameras.new("cmp_cam")
    cam_data.lens = 50
    cam = bpy.data.objects.new("cmp_cam", cam_data)
    scene.collection.objects.link(cam)
    span = offset * 2.0 + width
    distance = span * 1.5
    cam.location = (0.0, -distance, centre_z)
    cam.rotation_euler = (math.radians(90), 0.0, 0.0)
    scene.camera = cam

    scene.render.filepath = opts.out
    scene.render.image_settings.file_format = "PNG"
    bpy.ops.render.render(write_still=True)
    log("wrote %s" % opts.out)
    log("left half = '%s' (source material)   right half = '%s' (baked material)"
        % (source_mat.name if source_mat else "?", baked_mat.name if baked_mat else "?"))
    log("DONE_RENDER")


main()
