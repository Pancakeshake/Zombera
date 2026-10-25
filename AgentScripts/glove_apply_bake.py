"""Apply the baked atlas to the rebuilt glove, render it on the hand, and save the textured deliverable.

    blender -b clothes-fit\gloves\dev\texsource.blend --python AgentScripts\glove_apply_bake.py -- \
        --target clothes-fit\gloves\perfect-glove.blend --bakedir clothes-fit/gloves/baked \
        --out clothes-fit\gloves/perfect-glove-textured.blend --renderdir clothes-fit/gloves/baked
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


def append_meshes(path, wanted):
    before = set(bpy.data.objects.keys())
    with bpy.data.libraries.load(path, link=False) as (source, target):
        target.objects = [name for name in source.objects if name in wanted]
    loaded = [bpy.data.objects[key] for key in bpy.data.objects.keys()
              if key not in before and bpy.data.objects[key].type == "MESH"]
    for obj in loaded:
        bpy.context.scene.collection.objects.link(obj)
    return loaded


def make_material(suffix, bakedir):
    material = bpy.data.materials.new("Glove_Baked_" + suffix)
    material.use_nodes = True
    nodes = material.node_tree.nodes
    links = material.node_tree.links
    shader = nodes.get("Principled BSDF")
    base = nodes.new("ShaderNodeTexImage")
    base.image = bpy.data.images.load(os.path.join(bakedir, "Swat_Gloves_basecolor_%s.png" % suffix))
    base.image.colorspace_settings.name = "sRGB"
    links.new(base.outputs["Color"], shader.inputs["Base Color"])
    rough = nodes.new("ShaderNodeTexImage")
    rough.image = bpy.data.images.load(os.path.join(bakedir, "Swat_Gloves_roughness_%s.png" % suffix))
    rough.image.colorspace_settings.name = "Non-Color"
    links.new(rough.outputs["Color"], shader.inputs["Roughness"])
    normal = nodes.new("ShaderNodeTexImage")
    normal.image = bpy.data.images.load(os.path.join(bakedir, "Swat_Gloves_normal_%s.png" % suffix))
    normal.image.colorspace_settings.name = "Non-Color"
    normal_map = nodes.new("ShaderNodeNormalMap")
    links.new(normal.outputs["Color"], normal_map.inputs["Color"])
    links.new(normal_map.outputs["Normal"], shader.inputs["Normal"])
    shader.inputs["Metallic"].default_value = 0.0
    return material


def studio():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 760
    scene.render.resolution_y = 1150
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("bake_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.18, 0.19, 0.21, 1.0)
    scene.world = world
    for name, energy, rotation in (("key", 3.5, (56.0, 0.0, 34.0)), ("fill", 1.6, (74.0, 0.0, -116.0)),
                                   ("rim", 2.0, (110.0, 0.0, 196.0))):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = 0.16
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        scene.collection.objects.link(light)
    camera = bpy.data.cameras.new("cam")
    camera.type = "ORTHO"
    camera.ortho_scale = 0.36
    cam = bpy.data.objects.new("cam", camera)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam


def look(cam, centre, yaw_deg):
    yaw = math.radians(yaw_deg)
    direction = Vector((math.sin(yaw), -math.cos(yaw), 0.0))
    cam.location = centre + direction * 2.4
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()


def main(argv):
    box = options(argv, {"target": "clothes-fit/gloves/perfect-glove.blend",
                         "bakedir": "clothes-fit/gloves/baked",
                         "out": "clothes-fit/gloves/perfect-glove-textured.blend",
                         "renderdir": "clothes-fit/gloves/baked",
                         "render": "1"})
    bakedir = os.path.abspath(box["bakedir"])
    appended = append_meshes(os.path.abspath(box["target"]), {"Swat Gloves_M", "Swat Gloves_F"})
    for obj in appended:
        for suffix in ("M", "F"):
            if obj.name.startswith("Swat Gloves_" + suffix):
                obj.name = "Perfect_" + suffix
                obj.data.materials.clear()
                obj.data.materials.append(make_material(suffix, bakedir))
                for poly in obj.data.polygons:
                    poly.material_index = 0
                say("TEXTURED %s with the baked atlas" % obj.name)
    # hide the authored source gloves so only the rebuilt ones show
    for suffix in ("M", "F"):
        old = bpy.data.objects.get("Swat Gloves_" + suffix)
        if old is not None:
            old.hide_render = True
    if box["render"] == "1":
        cam = studio()
        for suffix, body, centre in (("M", "UMA_Human_Male", Vector((0.63, 0.03, 1.19))),
                                     ("F", "UMA_Human_Female", Vector((2.37, 0.03, 1.18)))):
            for obj in bpy.data.objects:
                if obj.type == "MESH" and obj.name not in ("Perfect_" + suffix, body):
                    obj.hide_render = True
            for yaw, tag in ((0.0, "front"), (85.0, "side")):
                look(cam, centre, yaw + (180.0 if suffix == "F" else 0.0))
                path = os.path.join(os.path.abspath(box["renderdir"]), "textured-%s-%s.png" % (suffix, tag))
                bpy.context.scene.render.filepath = path
                bpy.ops.render.render(write_still=True)
                say("RENDER %s" % path)
    # deliverable: only the textured gloves, textures packed in
    for obj in list(bpy.data.objects):
        if obj.type == "MESH" and obj.name not in ("Perfect_M", "Perfect_F"):
            bpy.data.objects.remove(obj, do_unlink=True)
    bpy.ops.file.pack_all()
    out = os.path.abspath(box["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    say("SAVED %s (%.1f MB)" % (out, os.path.getsize(out) / 1048576.0))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
