"""Render one asset from a blend: three views, framed on the body when there is one.

    blender -b <file.blend> --python AgentScripts/render_asset.py -- --object "Swat Armour" --out <prefix>
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True)
p.add_argument("--out", required=True)
p.add_argument("--views", default="front,three_quarter,back")
p.add_argument("--res", type=int, default=760)
a = p.parse_args(tail)

scene = bpy.context.scene
target = bpy.data.objects.get(a.object)
if target is None:
    raise SystemExit("no %r in %s" % (a.object, bpy.data.filepath))

body = bpy.data.objects.get("UMA_Human_Male")
frame = body or target
if frame.name not in bpy.context.scene.collection.objects:
    bpy.context.scene.collection.objects.link(frame)
if target.name not in bpy.context.scene.collection.objects:
    bpy.context.scene.collection.objects.link(target)

keep = {frame.name, target.name}
for obj in bpy.data.objects:
    if obj.type in {"MESH", "CURVE"} and obj.name not in keep:
        obj.hide_viewport = True
        obj.hide_render = True

scene.render.engine = "CYCLES"
scene.cycles.samples = 32
scene.cycles.use_denoising = True
world = scene.world or bpy.data.worlds.new("World")
scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.13, 0.13, 0.15, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.85

camera = bpy.data.cameras.new("RCAM")
camera.type = "ORTHO"
cam = bpy.data.objects.new("RCAM", camera)
scene.collection.objects.link(cam)
scene.camera = cam
for name, energy, rot in (("RKEY", 3.4, (55, 0, 35)), ("RFILL", 1.5, (70, 0, -140))):
    light = bpy.data.lights.new(name, "SUN")
    light.energy = energy
    obj = bpy.data.objects.new(name, light)
    scene.collection.objects.link(obj)
    obj.rotation_euler = tuple(math.radians(v) for v in rot)

# the frame object may itself need the depsgraph (fitted garments sit in a parented space)
bpy.context.view_layer.update()
depsgraph = bpy.context.evaluated_depsgraph_get()
rig = bpy.data.objects.get("Hips")
matrix = rig.matrix_world if (rig is not None and frame.name != "UMA_Human_Male") else frame.matrix_world
points = [matrix @ v.co for v in frame.data.vertices]
low = Vector((min(q.x for q in points), min(q.y for q in points), min(q.z for q in points)))
high = Vector((max(q.x for q in points), max(q.y for q in points), max(q.z for q in points)))
centre = (low + high) * 0.5
span = high - low

aspect = a.res / (a.res * 1.16)
scene.render.resolution_x, scene.render.resolution_y = a.res, int(a.res * 1.16)
vectors = {"front": Vector((0, -1, 0)), "three_quarter": Vector((0.7, -0.7, 0.1)),
           "back": Vector((0, 1, 0)), "side": Vector((1, 0, 0))}
for name in a.views.split(","):
    direction = vectors[name.strip()]
    cam.location = centre + direction.normalized() * (max(span) * 3)
    cam.data.ortho_scale = max(span.x / aspect, span.z) * 1.10
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = "%s-%s.png" % (a.out, name.strip())
    bpy.ops.render.render(write_still=True)
    print("RENDER", scene.render.filepath)
print("DONE")
