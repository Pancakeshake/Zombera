"""Render the transferred UV layout as a checker, so distortion is visible instead of inferred.

    blender -b clothes-fit\\gloves\\perfect-glove-uv.blend --python AgentScripts\\glove_uv_check.py -- \
        --outdir clothes-fit/gloves/uv
"""

import math
import os
import sys

import bpy
from mathutils import Vector


def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def checker_material(scale):
    material = bpy.data.materials.new("uv_checker")
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    for node in list(nodes):
        nodes.remove(node)
    output = nodes.new("ShaderNodeOutputMaterial")
    shader = nodes.new("ShaderNodeBsdfPrincipled")
    texture = nodes.new("ShaderNodeTexChecker")
    coord = nodes.new("ShaderNodeTexCoord")
    texture.inputs["Scale"].default_value = scale
    texture.inputs["Color1"].default_value = (0.75, 0.35, 0.08, 1.0)
    texture.inputs["Color2"].default_value = (0.05, 0.25, 0.55, 1.0)
    shader.inputs["Roughness"].default_value = 0.55
    links.new(coord.outputs["UV"], texture.inputs["Vector"])
    links.new(texture.outputs["Color"], shader.inputs["Base Color"])
    links.new(shader.outputs["BSDF"], output.inputs["Surface"])
    return material


def main(argv):
    box = options(argv, {"outdir": "clothes-fit/gloves/uv", "scale": "40"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    material = checker_material(float(box["scale"]))

    for name in ("Swat Gloves_M", "Swat Gloves_F"):
        obj = bpy.data.objects.get(name)
        if obj is None or obj.data.uv_layers.active is None:
            say("SKIP %s" % name)
            continue
        obj.data.materials.clear()
        obj.data.materials.append(material)
        for poly in obj.data.polygons:
            poly.material_index = 0

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 760
    scene.render.resolution_y = 1150
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("check_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.18, 0.19, 0.21, 1.0)
    scene.world = world
    for label, energy, rotation in (("key", 3.0, (56.0, 0.0, 34.0)), ("fill", 1.5, (74.0, 0.0, -116.0)),
                                    ("rim", 1.8, (110.0, 0.0, 196.0))):
        data = bpy.data.lights.new(label, type="SUN")
        data.energy = energy
        data.angle = 0.16
        light = bpy.data.objects.new(label, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        scene.collection.objects.link(light)
    camera = bpy.data.cameras.new("cam")
    camera.type = "ORTHO"
    camera.ortho_scale = 0.36
    cam = bpy.data.objects.new("cam", camera)
    scene.collection.objects.link(cam)
    scene.camera = cam

    for suffix, body, centre in (("M", "UMA_Human_Male", Vector((0.63, 0.03, 1.19))),
                                 ("F", "UMA_Human_Female", Vector((2.37, 0.03, 1.18)))):
        for other in bpy.data.objects:
            if other.type == "MESH":
                other.hide_render = other.name not in ("Swat Gloves_" + suffix, body)
        for yaw, tag in ((0.0, "front"), (85.0, "side"), (150.0, "back")):
            angle = math.radians(yaw + (180.0 if suffix == "F" else 0.0))
            direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
            cam.location = centre + direction * 2.4
            cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
            path = os.path.join(outdir, "checker-%s-%s.png" % (suffix, tag))
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            say("RENDER %s" % path)


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
