"""Transfer the authored glove's UV layout onto the rebuilt glove, then use its atlas directly.

    blender -b clothes-fit\gloves\dev\texsource.blend --python AgentScripts\glove_transfer_uv.py -- \
        --target clothes-fit\gloves\perfect-glove.blend --out clothes-fit\gloves/perfect-glove-uv.blend

A bake left black holes wherever a ray from the new glove missed the authored one (the two shells are 1-7 cm
apart and do not follow the same shape). A UV transfer has no rays: every new vertex takes the UV of the
nearest point on the authored glove, so the original atlas applies directly and nothing can be left unfilled.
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


def studio():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 760
    scene.render.resolution_y = 1150
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("uv_world")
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
                         "out": "clothes-fit/gloves/perfect-glove-uv.blend",
                         "renderdir": "clothes-fit/gloves/uv", "render": "1"})
    appended = append_meshes(os.path.abspath(box["target"]), {"Swat Gloves_M", "Swat Gloves_F"})
    for obj in appended:
        for suffix in ("M", "F"):
            if not obj.name.startswith("Swat Gloves_" + suffix):
                continue
            obj.name = "Perfect_" + suffix
            source = bpy.data.objects.get("Swat Gloves_" + suffix)
            if source is None:
                say("MISSING source Swat Gloves_%s" % suffix)
                continue
            modifier = obj.modifiers.new("uv_transfer", "DATA_TRANSFER")
            modifier.object = source
            modifier.use_loop_data = True
            modifier.data_types_loops = {"UV"}
            modifier.loop_mapping = "POLYINTERP_NEAREST"
            modifier.layers_uv_select_src = "ALL"
            modifier.layers_uv_select_dst = "NAME"
            bpy.context.view_layer.objects.active = obj
            for other in bpy.context.selected_objects:
                other.select_set(False)
            obj.select_set(True)
            bpy.ops.object.modifier_apply(modifier=modifier.name)
            if source.data.materials:
                obj.data.materials.clear()
                obj.data.materials.append(source.data.materials[0])
            for poly in obj.data.polygons:
                poly.material_index = 0
            uvs = obj.data.uv_layers.active
            inverted = 0
            if uvs:
                values = [uvs.data[i].uv for i in range(len(uvs.data))]
                inverted = sum(1 for uv in values if uv.x < -0.001 or uv.x > 1.001 or uv.y < -0.001 or uv.y > 1.001)
            say("TRANSFERRED %s uv layers=%s outside-0-1=%d/%d"
                % (obj.name, [u.name for u in obj.data.uv_layers], inverted,
                   len(uvs.data) if uvs else 0))
    for suffix in ("M", "F"):
        old = bpy.data.objects.get("Swat Gloves_" + suffix)
        if old is not None:
            old.hide_render = True
    if box["render"] == "1":
        cam = studio()
        os.makedirs(os.path.abspath(box["renderdir"]), exist_ok=True)
        for suffix, body, centre in (("M", "UMA_Human_Male", Vector((0.63, 0.03, 1.19))),
                                     ("F", "UMA_Human_Female", Vector((2.37, 0.03, 1.18)))):
            for obj in bpy.data.objects:
                if obj.type == "MESH" and obj.name not in ("Perfect_" + suffix, body):
                    obj.hide_render = True
            for yaw, tag in ((0.0, "front"), (85.0, "side")):
                look(cam, centre, yaw + (180.0 if suffix == "F" else 0.0))
                path = os.path.join(os.path.abspath(box["renderdir"]), "uv-%s-%s.png" % (suffix, tag))
                bpy.context.scene.render.filepath = path
                bpy.ops.render.render(write_still=True)
                say("RENDER %s" % path)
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
