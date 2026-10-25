"""Render an OUTFIT on a body: a named set of garments together, full body, lit, from four angles.

`render_glove_textured.py` frames ONE garment's own bounds, which is right for judging a hand and useless for
answering "does the outfit read as one thing". This is the outfit view: the camera frames the BODY, and the
garment list decides what is worn, so a set can be judged with pieces from different builds attached (the
police uniform with the finished SWAT gloves and boots, for instance).

    blender -b <fitted.blend> --python AgentScripts/render_outfit_display.py -- \
        --body UMA_Human_Male --objects "Police_Shirt_M,Police_Pants_M,Police_Hat_M,Swat_Gloves_M,Swat Boots_M" \
        --outdir clothes-fit/build218/disp-M

Anything not named is hidden from the render; the body is always kept. A name that does not exist is REPORTED
rather than skipped silently - a display missing a piece looks exactly like a display where the fit failed.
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


BODY = opt("--body", "UMA_Human_Male")
OBJECTS = [n.strip() for n in opt("--objects", "").split(",") if n.strip()]
OUT = opt("--outdir", "clothes-fit/outfit")
RES = int(opt("--res", "900"))
os.makedirs(OUT, exist_ok=True)


def reopen():
    """Un-exclude every layer collection, or `evaluated_get` hands back an undeformed mesh."""
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()

keep = {BODY, "Hips", "Hips_Female"}
missing = []
for name in OBJECTS:
    if bpy.data.objects.get(name) is None:
        missing.append(name)
    keep.add(name)
print("DISP|missing=%s" % (", ".join(missing) or "none"))
print("DISP|worn=%s" % ", ".join(OBJECTS))

for ob in bpy.data.objects:
    if ob.type in ("MESH", "ARMATURE"):
        ob.hide_render = ob.name not in keep
        ob.hide_set(ob.name not in keep)
bpy.context.view_layer.update()

# `--save <path>` writes the DIPLAY STATE as a blend instead of rendering: it is the same visibility rule, and a
# deliverable that opens showing the outfit is worth more than a folder of pictures. The save happens BEFORE the
# camera/light setup so the file is not polluted with a render rig.
SAVE = opt("--save", "")
if SAVE:
    bpy.ops.wm.save_as_mainfile(filepath=SAVE)
    print("DISP|saved=%s" % SAVE)
    print("DISP_END")
    raise SystemExit(0)

# Frame the BODY, not the clothes: the outfit has to be read at human proportions.
body = bpy.data.objects[BODY]
depsgraph = bpy.context.evaluated_depsgraph_get()
mesh = body.evaluated_get(depsgraph).to_mesh()
matrix = body.evaluated_get(depsgraph).matrix_world
pts = [matrix @ v.co for v in mesh.vertices]
body.evaluated_get(depsgraph).to_mesh_clear()
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
height = hi.z - lo.z
print("DISP|height=%.3f|centre=(%.3f, %.3f, %.3f)" % (height, centre.x, centre.y, centre.z))

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x, scene.render.resolution_y = RES, int(RES * 1.35)
scene.render.film_transparent = False
scene.view_settings.view_transform = "Standard"
world = bpy.data.worlds.new("DispWorld")
scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.11, 0.11, 0.12, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 1.0

for name, rot, watts in (("key", (math.radians(58), 0.0, math.radians(28)), 3.2),
                         ("fill", (math.radians(70), 0.0, math.radians(-140)), 1.1),
                         ("rim", (math.radians(105), 0.0, math.radians(190)), 1.8)):
    data = bpy.data.lights.new(name, type="SUN")
    data.energy = watts
    lamp = bpy.data.objects.new(name, data)
    lamp.rotation_euler = rot
    scene.collection.objects.link(lamp)

cam_data = bpy.data.cameras.new("DispCam")
# ORTHOGRAPHIC, like the glove renderer: a perspective camera at this framing crops the head and the boots, and
# an outfit has to be judged with both ends in frame. `ortho_scale` is the HORIZONTAL span, so it is derived from
# the taller of (body height vs the frame's own aspect).
cam_data.type = "ORTHO"
cam_data.ortho_scale = height * 1.12
cam = bpy.data.objects.new("DispCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

distance = height * 3.0
views = (("front", (0.0, -1.0, 0.0)),
         ("34", (-0.72, -0.72, 0.0)),
         ("side", (-1.0, 0.0, 0.0)),
         ("back", (0.0, 1.0, 0.0)))
for tag, direction in views:
    d = Vector(direction).normalized()
    cam.location = centre + d * distance
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(OUT, "%s.png" % tag)
    bpy.ops.render.render(write_still=True)
    print("DISP|%s" % scene.render.filepath)

print("DISP_END")
