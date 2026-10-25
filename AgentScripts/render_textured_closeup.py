r"""Material render (EEVEE) of the fitted glove, framed on each hand, so the TEXTURE is visible.

  blender -b clothes-fit\build76\steps\04-fit\fitted.blend --python AgentScripts\render_textured_closeup.py -- \
      --outdir clothes-fit/build76/steps/06-render/hands-reauthored
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


GLOVE = opt("--glove", "Swat Gloves_M")
BODY = opt("--body", "UMA_Human_Male")
OUT = bpy.path.abspath(opt("--outdir", "clothes-fit/build76/steps/06-render/hands-reauthored"))
os.makedirs(OUT, exist_ok=True)


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
gob = bpy.data.objects[GLOVE]
bob = bpy.data.objects[BODY]
for o in (gob, bob):
    o.hide_set(False)
    o.hide_viewport = False
bpy.context.view_layer.update()

dg = bpy.context.evaluated_depsgraph_get()
ev = gob.evaluated_get(dg)
me = ev.to_mesh()
mw = ev.matrix_world
pts = [mw @ v.co for v in me.vertices]
ev.to_mesh_clear()

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 1000
scene.render.resolution_y = 800
scene.view_settings.view_transform = "Standard"
scene.render.film_transparent = False

world = bpy.data.worlds.new("closeup_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.10, 0.10, 0.12, 1.0)
scene.world = world
for energy, rot in ((4.0, (56.0, 0.0, 34.0)), (2.0, (74.0, 0.0, -116.0)), (2.4, (110.0, 0.0, 196.0))):
    data = bpy.data.lights.new("sun", "SUN")
    data.energy = energy
    light = bpy.data.objects.new("sun", data)
    light.rotation_euler = tuple(math.radians(v) for v in rot)
    scene.collection.objects.link(light)

for o in bpy.data.objects:
    if o.type == "MESH":
        o.hide_render = o.name not in (GLOVE, BODY)

cam_data = bpy.data.cameras.new("Cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = 0.32
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

for tag, sign in (("left", 1.0), ("right", -1.0)):
    hp = [p for p in pts if (p.x > 0) == (tag == "left")]
    c = sum(hp, Vector()) / len(hp)
    for view, loc, rot in (("palm", (c.x, c.y - 0.7, c.z), (1.5708, 0.0, 0.0)),
                           ("back", (c.x, c.y + 0.7, c.z), (1.5708, 0.0, 3.1416))):
        cam.location = loc
        cam.rotation_euler = rot
        scene.render.filepath = os.path.join(OUT, "textured-%s-%s.png" % (tag, view))
        bpy.ops.render.render(write_still=True)
        print("TEX|%s" % scene.render.filepath)
print("TEX_END")
