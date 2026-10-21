"""Render the exported body under a UV checker and a UV gradient, to show what the layout costs.

Numbers said 92% of used texels are shared between unrelated parts. A realistic skin render does not
contradict that, and the reason is worth SEEING rather than asserting: skin is a near-homogeneous
field, so content shared between the head and the foot is still plausible skin in both places. What a
collapsed layout actually costs shows up under two tests:

  checker   - squares that should be uniform across the body instead change size and repeat. Reads
              as texel density, and is the test an artist would run.
  uv map    - every texel coloured by its own (u, v). Any two body parts that share texels come out
              the SAME COLOUR, so duplication is visible directly rather than inferred.

Run:
  blender --background --factory-startup --python AgentScripts/render_uv_checks.py -- --file <fbx> --out <dir>
"""

import argparse
import os
import sys

import bpy
import numpy as np
from mathutils import Vector


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser()
    parser.add_argument("--file", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--res", type=int, default=1024)
    parser.add_argument("--checks", type=int, default=16)
    return parser.parse_args(args)


def checker_pixels(res, checks):
    """Two greys in a grid, with a coloured tick every 4th cell so orientation is readable."""
    step = res // checks
    image = np.zeros((res, res, 4), dtype=np.float32)
    image[:, :, 3] = 1.0
    for y in range(res):
        for x in range(res):
            cx, cy = x // step, y // step
            dark = (cx + cy) % 2 == 0
            value = 0.22 if dark else 0.78
            image[y, x, 0] = value
            image[y, x, 1] = value
            image[y, x, 2] = value
            # Red tick on every 4th boundary column, green on every 4th row: makes repeats countable.
            if cx % 4 == 0 and x % step < max(1, step // 8):
                image[y, x, 0] = 0.85
                image[y, x, 1] = 0.15
                image[y, x, 2] = 0.15
            if cy % 4 == 0 and y % step < max(1, step // 8):
                image[y, x, 0] = 0.15
                image[y, x, 1] = 0.75
                image[y, x, 2] = 0.25
    return image


def gradient_pixels(res):
    """Colour = (u, v, 0.3). Two parts sharing texels therefore render identically."""
    image = np.zeros((res, res, 4), dtype=np.float32)
    image[:, :, 3] = 1.0
    for y in range(res):
        v = (y + 0.5) / res
        image[y, :, 1] = v
    for x in range(res):
        u = (x + 0.5) / res
        image[:, x, 0] = u
    image[:, :, 2] = 0.3
    return image


def make_image(name, pixels, res):
    image = bpy.data.images.new(name, width=res, height=res, alpha=True)
    image.pixels = pixels.reshape(-1).tolist()
    return image


def emission_material(name, image):
    material = bpy.data.materials.new(name)
    material.use_nodes = True
    tree = material.node_tree
    for node in list(tree.nodes):
        tree.nodes.remove(node)
    output = tree.nodes.new("ShaderNodeOutputMaterial")
    emission = tree.nodes.new("ShaderNodeEmission")
    texture = tree.nodes.new("ShaderNodeTexImage")
    texture.image = image
    texture.interpolation = "Closest"
    tree.links.new(texture.outputs["Color"], emission.inputs["Color"])
    tree.links.new(emission.outputs["Emission"], output.inputs["Surface"])
    return material


def setup_scene(res):
    scene = bpy.context.scene
    available = [i.identifier for i in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            break
    scene.render.resolution_x = 640
    scene.render.resolution_y = 860
    scene.view_settings.view_transform = "Standard"   # no filmic tone mapping on a flat colour test
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
    scene.world = world

    camera_data = bpy.data.cameras.new("cam")
    camera_data.lens = 60
    camera = bpy.data.objects.new("cam", camera_data)
    bpy.context.collection.objects.link(camera)
    scene.camera = camera
    return camera


def aim(camera, body, direction, reach):
    points = [body.matrix_world @ Vector(c) for c in body.bound_box]
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    camera.location = centre + direction.normalized() * reach * 1.9
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()


def main():
    opts = parse_opts()
    os.makedirs(opts.out, exist_ok=True)
    res = opts.res
    views = {"front": Vector((0.0, -1.0, 0.0)), "back": Vector((0.0, 1.0, 0.0))}

    for label, pixels in (("checker", checker_pixels(res, opts.checks)),
                          ("uvmap", gradient_pixels(res))):
        bpy.ops.wm.read_homefile(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=opts.file)
        body = max([o for o in bpy.data.objects if o.type == "MESH"],
                   key=lambda o: len(o.data.vertices))
        image = make_image(label, pixels, res)
        material = emission_material(label, image)
        body.data.materials.clear()
        body.data.materials.append(material)

        camera = setup_scene(res)
        points = [body.matrix_world @ Vector(c) for c in body.bound_box]
        reach = max(max(p[i] for p in points) - min(p[i] for p in points) for i in range(3))

        for view, direction in views.items():
            aim(camera, body, direction, reach)
            path = os.path.join(opts.out, "uv-%s-%s.png" % (label, view))
            bpy.context.scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            print("[uvrender] wrote %s" % path)


main()
