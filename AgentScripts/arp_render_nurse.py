"""Render the Nurse mesh orthographically from front and left, to confirm shape and pose.

Foreground, writes PNGs only. Does not save the .blend.
"""
import math
import os
import sys

import bpy
from mathutils import Vector

OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
os.makedirs(OUT_DIR, exist_ok=True)

bpy.ops.wm.open_mainfile(filepath=r"D:\Downloads\Weapons.blend")

nurse = bpy.data.objects["Nurse"]

lo = Vector((1e18,) * 3)
hi = Vector((-1e18,) * 3)
for corner in nurse.bound_box:
    w = nurse.matrix_world @ Vector(corner)
    for i in range(3):
        lo[i] = min(lo[i], w[i])
        hi[i] = max(hi[i], w[i])
centre = (lo + hi) * 0.5
size = hi - lo
radius = max(size) * 0.5

# Lighting: three-point-ish so a front-facing silhouette is readable.
world = bpy.data.worlds.new("W")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.06, 1)
world.node_tree.nodes["Background"].inputs[1].default_value = 1.0

for name, loc, energy in (
    ("key", (2.0, -3.0, 2.5), 900.0),
    ("fill", (-2.5, -1.5, 1.2), 400.0),
    ("rim", (0.0, 3.0, 2.0), 600.0),
):
    light_data = bpy.data.lights.new(name, type="AREA")
    light_data.energy = energy
    light_data.size = 3.0
    light_obj = bpy.data.objects.new(name, light_data)
    light_obj.location = Vector(loc) + centre
    bpy.context.scene.collection.objects.link(light_obj)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 640
scene.render.resolution_y = 900
scene.render.film_transparent = False
scene.eevee.taa_render_samples = 16

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = max(size.z, size.x) * 1.25
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

views = {
    "front": (centre + Vector((0.0, -6.0, 0.0)), (math.radians(90), 0.0, 0.0)),
    "left": (centre + Vector((-6.0, 0.0, 0.0)), (math.radians(90), 0.0, math.radians(-90))),
}

for name, (loc, rot) in views.items():
    cam.location = loc
    cam.rotation_euler = rot
    path = os.path.join(OUT_DIR, f"nurse-before-{name}.png")
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDERED", path)

print("DONE_RENDER")
