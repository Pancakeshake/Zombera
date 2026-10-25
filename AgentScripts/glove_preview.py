"""Render the delivered glove as clay, framed on ONE hand, three angles, so the shape can be read.

    blender -b clothes-fit\\gloves\\perfect-glove-unwrapped.blend --python AgentScripts\\glove_preview.py -- \
        --outdir clothes-fit/gloves/deliver

Two things made earlier renders hard to read and are fixed here:
  * the camera was aimed at a hardcoded point with a fixed 0.36 m frame, so hands were cropped and the two
    bodies were framed differently - here the frame is derived from that hand's own bounding box;
  * the object holds a PAIR 1.5 m apart, so a wide frame shows one hand plus a stray glove - the pair is split
    by X for framing, and only the hand being rendered is aimed at.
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


def hand_bounds(obj, positive):
    """Bounding box of one hand's glove: the pair is separated in X relative to the object origin."""
    origin = obj.matrix_world.translation
    points = [obj.matrix_world @ v.co for v in obj.data.vertices]
    half = [p for p in points if (p.x - origin.x) > 0.0] if positive else \
           [p for p in points if (p.x - origin.x) <= 0.0]
    if not half:
        return None
    low = Vector((min(p.x for p in half), min(p.y for p in half), min(p.z for p in half)))
    high = Vector((max(p.x for p in half), max(p.y for p in half), max(p.z for p in half)))
    return (low + high) * 0.5, high - low


def main(argv):
    box = options(argv, {"outdir": "clothes-fit/gloves/deliver", "margin": "1.30"})
    outdir = os.path.abspath(box["outdir"])
    os.makedirs(outdir, exist_ok=True)
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = False
    scene.render.resolution_x = 820
    scene.render.resolution_y = 1100
    scene.view_settings.view_transform = "Standard"

    world = bpy.data.worlds.new("preview_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.30, 0.31, 0.33, 1.0)
    scene.world = world
    for label, energy, rotation in (("key", 4.0, (54.0, 0.0, 30.0)), ("fill", 1.7, (78.0, 0.0, -110.0)),
                                    ("rim", 2.4, (108.0, 0.0, 175.0)), ("kick", 1.2, (20.0, 0.0, 120.0))):
        data = bpy.data.lights.new(label, type="SUN")
        data.energy = energy
        data.angle = 0.20
        light = bpy.data.objects.new(label, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        scene.collection.objects.link(light)
    camera = bpy.data.cameras.new("cam")
    camera.type = "ORTHO"
    cam = bpy.data.objects.new("cam", camera)
    scene.collection.objects.link(cam)
    scene.camera = cam

    clay = bpy.data.materials.new("clay")
    clay.use_nodes = True
    principled = clay.node_tree.nodes["Principled BSDF"]
    principled.inputs["Base Color"].default_value = (0.42, 0.42, 0.43, 1.0)
    principled.inputs["Roughness"].default_value = 0.45

    aspect = scene.render.resolution_x / scene.render.resolution_y
    for suffix, body_name, positive in (("M", "UMA_Human_Male", True), ("F", "UMA_Human_Female", True)):
        glove = bpy.data.objects.get("Swat Gloves_" + suffix)
        body = bpy.data.objects.get(body_name)
        if glove is None:
            say("SKIP %s" % suffix)
            continue
        glove.data.materials.clear()
        glove.data.materials.append(clay)
        for poly in glove.data.polygons:
            poly.material_index = 0
        bounds = hand_bounds(glove, positive)
        if bounds is None:
            say("SKIP %s no hand" % suffix)
            continue
        centre, size = bounds
        span = max(size.z, size.x / aspect, size.y) * float(box["margin"])
        camera.ortho_scale = span
        say("FRAME %s centre=(%.3f, %.3f, %.3f) size=(%.3f, %.3f, %.3f) ortho=%.3f"
            % (suffix, centre.x, centre.y, centre.z, size.x, size.y, size.z, span))
        for other in bpy.data.objects:
            if other.type == "MESH":
                other.hide_render = other.name not in (glove.name, body_name)
        for yaw, tag in ((0.0, "front"), (90.0, "side"), (180.0, "back"), (35.0, "three-quarter")):
            angle = math.radians(yaw)
            direction = Vector((math.sin(angle), -math.cos(angle), 0.0))
            cam.location = centre + direction * 3.0
            cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
            path = os.path.join(outdir, "preview-%s-%s.png" % (suffix, tag))
            scene.render.filepath = path
            bpy.ops.render.render(write_still=True)
            say("RENDER %s" % path)


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
