"""Render an exported garment worn on the master body, isolated, plus a UV-checker pass.

WHY A SEPARATE RENDER, NOT THE ONE IN THE EXPORT
------------------------------------------------
The master holds a dozen garments and props, so a plain render of the scene shows the backpack
straps, weapons and hat on top of the shirt and it is impossible to tell whether the shirt is
sitting on the body or merely somewhere in front of it. This hides every mesh except the body and
the imported export, so the fit is the only thing in frame.

The UV-checker pass exists because the source shell had NO UV layer and one was projected during
export. A numeric "100% of loops inside [0,1]" does not prove the unwrap is not folded or
overlapping, and an overlap only becomes visible under a checker.

Read-only with respect to the master: it is opened, never saved.

USAGE
-----
blender --background --factory-startup --python AgentScripts/render_export_worn.py -- ^
    --blend "C:\\...\\Master_with_UMA.blend" --fbx A:\\...\\Shirt_Shell.fbx ^
    --outdir A:\\Zombera\\master-shirt-export\\worn
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector


def log(message):
    print("[worn] %s" % message, flush=True)


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="render_export_worn")
    parser.add_argument("--blend", required=True)
    parser.add_argument("--fbx", required=True)
    parser.add_argument("--outdir", required=True)
    parser.add_argument("--body", default="UMA_Human_Male")
    parser.add_argument("--prefix", default="Shirt_Shell")
    return parser.parse_args(args)


def world_points(obj, evaluated=False):
    if evaluated:
        depsgraph = bpy.context.evaluated_depsgraph_get()
        probe = obj.evaluated_get(depsgraph)
        data = probe.to_mesh()
        points = [obj.matrix_world @ v.co for v in data.vertices]
        probe.to_mesh_clear()
        return points
    return [obj.matrix_world @ v.co for v in obj.data.vertices]


def checker_image(name, size=256, squares=8):
    image = bpy.data.images.new(name, size, size)
    cell = max(1, size // squares)
    pixels = [0.0] * (size * size * 4)
    for y in range(size):
        for x in range(size):
            light = ((x // cell) + (y // cell)) % 2 == 0
            value = 0.85 if light else 0.12
            index = (y * size + x) * 4
            pixels[index] = value
            pixels[index + 1] = value
            pixels[index + 2] = value
            pixels[index + 3] = 1.0
    image.pixels = pixels
    return image


def apply_checker(mesh_obj, image):
    material = bpy.data.materials.new("UV_Checker")
    material.use_nodes = True
    tree = material.node_tree
    principled = next(n for n in tree.nodes if n.type == "BSDF_PRINCIPLED")
    texture = tree.nodes.new("ShaderNodeTexImage")
    texture.image = image
    tree.links.new(texture.outputs["Color"], principled.inputs["Base Color"])
    principled.inputs["Roughness"].default_value = 0.9
    mesh_obj.data.materials.clear()
    mesh_obj.data.materials.append(material)


def setup(target_points, width=760, height=980):
    scene = bpy.context.scene
    available = [item.identifier for item in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            break
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False

    low = [min(p[i] for p in target_points) for i in range(3)]
    high = [max(p[i] for p in target_points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    world = bpy.data.worlds.get("studio") or bpy.data.worlds.new("studio")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0),
                                   ("fill", (1.2, -0.9, -2.4), 1.6)):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = rotation
        bpy.context.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam
    return cam, centre, reach


def shoot(cam, centre, reach, prefix, tag):
    written = []
    views = {
        "front": Vector((0.0, -1.0, 0.05)),
        "side": Vector((-1.0, 0.0, 0.05)),
        "three_quarter": Vector((-0.85, -0.85, 0.22)),
    }
    for name, direction in views.items():
        cam.location = centre + direction.normalized() * reach * 1.55
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        path = "%s-%s-%s.png" % (prefix, tag, name)
        bpy.context.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        written.append(path)
        log("rendered %s" % path)
    return written


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    for obj in list(bpy.data.objects):
        if obj.type == "MESH" and obj.name != opts.body:
            # Hide the original shells AND every other garment/prop, so only body + export show.
            obj.hide_render = True
            obj.hide_viewport = True
    log("hid every mesh except %r" % opts.body)

    bpy.ops.import_scene.fbx(filepath=opts.fbx, automatic_bone_orientation=True)
    imported = [o for o in bpy.data.objects
                if o.type == "MESH" and not o.hide_render and o.name != opts.body]
    if not imported:
        raise SystemExit("the imported FBX produced no visible mesh")
    garment = imported[0]
    log("imported garment %r verts=%d uv=%s"
        % (garment.name, len(garment.data.vertices),
           [layer.name for layer in garment.data.uv_layers]))

    body = bpy.data.objects.get(opts.body)
    points = world_points(body, evaluated=True) + world_points(garment)
    cam, centre, reach = setup(points)

    os.makedirs(opts.outdir, exist_ok=True)
    written = shoot(cam, centre, reach, os.path.join(opts.outdir, opts.prefix), "clean")

    # UV checker: proves the projected unwrap is not folded or overlapping.
    apply_checker(garment, checker_image("uvchecker"))
    written += shoot(cam, centre, reach, os.path.join(opts.outdir, opts.prefix), "uvcheck")
    log("done: %d images" % len(written))


main()
