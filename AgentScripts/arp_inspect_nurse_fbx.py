"""Inspect the project's standalone Nurse_Zombie.fbx and render it, to compare against the merged
'Nurse' object in Weapons.blend.

Foreground, writes PNG only.
"""
import math
import os

import bpy
from mathutils import Vector

SRC = r"A:\Zombera\Assets\01_Game\04_Zombies\Assets\Nurse\Nurse_Zombie.fbx"
OUT_DIR = r"A:\Zombera\artifacts\arp-rig"
os.makedirs(OUT_DIR, exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=SRC)

meshes = [o for o in bpy.data.objects if o.type == "MESH"]
arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
print("IMPORTED mesh=%d armature=%d" % (len(meshes), len(arms)))

lo = Vector((1e18,) * 3)
hi = Vector((-1e18,) * 3)
for obj in meshes:
    print("  MESH %r verts=%d vgroups=%d mods=%s"
          % (obj.name, len(obj.data.vertices), len(obj.vertex_groups),
             [m.type for m in obj.modifiers]))
    print("       parent=%r loc=%s scale=%s"
          % (obj.parent.name if obj.parent else None,
             tuple(round(v, 4) for v in obj.location),
             tuple(round(v, 4) for v in obj.scale)))
    for corner in obj.bound_box:
        w = obj.matrix_world @ Vector(corner)
        for i in range(3):
            lo[i] = min(lo[i], w[i])
            hi[i] = max(hi[i], w[i])

for arm in arms:
    print("  ARMATURE %r bones=%d" % (arm.name, len(arm.data.bones)))
    for bone in list(arm.data.bones)[:12]:
        print("      %r" % bone.name)

size = hi - lo
print("BOUNDS min=%s max=%s" % (tuple(round(v, 4) for v in lo), tuple(round(v, 4) for v in hi)))
print("SIZE X=%.4f Y=%.4f Z=%.4f  height=%.4f" % (size.x, size.y, size.z, size.z))
print("X_CENTRE %.4f" % ((lo.x + hi.x) * 0.5))

# Arm-span probe: widest X extent in the upper 25% of the body.
verts = []
for obj in meshes:
    verts.extend(obj.matrix_world @ v.co for v in obj.data.vertices)
if verts:
    ztop = hi.z
    zbot = lo.z
    span = ztop - zbot
    upper = [v for v in verts if v.z > zbot + span * 0.62]
    if upper:
        xs = [v.x for v in upper]
        print("UPPER_ASPAN %.4f at z>%.3f" % (max(xs) - min(xs), zbot + span * 0.62))

# Render front + left.
world = bpy.data.worlds.new("W")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.06, 1)

centre = (lo + hi) * 0.5
for name, loc, energy in (("key", (2.0, -3.0, 2.5), 900.0),
                          ("fill", (-2.5, -1.5, 1.2), 400.0),
                          ("rim", (0.0, 3.0, 2.0), 600.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy
    ld.size = 3.0
    lo_ = bpy.data.objects.new(name, ld)
    lo_.location = Vector(loc) + centre
    bpy.context.scene.collection.objects.link(lo_)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 640
scene.render.resolution_y = 900

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = max(size.z, size.x) * 1.25
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

for name, (loc, rot) in {
    "front": (centre + Vector((0.0, -6.0, 0.0)), (math.radians(90), 0.0, 0.0)),
    "left": (centre + Vector((-6.0, 0.0, 0.0)), (math.radians(90), 0.0, math.radians(-90))),
}.items():
    cam.location = loc
    cam.rotation_euler = rot
    scene.render.filepath = os.path.join(OUT_DIR, f"nurse-zombie-fbx-{name}.png")
    bpy.ops.render.render(write_still=True)
    print("RENDERED", scene.render.filepath)

print("DONE_FBX_INSPECT")
