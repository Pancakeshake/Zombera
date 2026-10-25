"""TWO BUILDS OF THE SAME GLOVE, IN ONE FRAME, in different colours.

Why this exists: the per-build renders are of one shell each, and a reflection can move every vertex while the
silhouette stays familiar - so two images that look alike prove nothing. Drawing the current build in one colour and
the previous build in another, over the same body and camera, shows WHERE they differ.

The previous build's object is APPENDED and then re-found by identity, not by name: a file that already holds
`Fire_Mans_Gloves_M` makes Blender call the incoming copy `.001`, so a lookup by name would hand back the current
object and the comparison would be of an object against itself.

    blender -b clothes-fit\\build156\\steps\\04-fit\\fitted.blend --python AgentScripts\\compare_glove_builds.py -- \
        --previous clothes-fit\\build147\\steps\\04-fit\\fitted.blend --object Fire_Mans_Gloves_M \
        --body UMA_Human_Male --out clothes-fit\\build156\\compare
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
tail = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default=""):
    return tail[tail.index(name) + 1] if name in tail else default


NAME = opt("--object", "Fire_Mans_Gloves_M")
PREV = opt("--previous", "")
BODY = opt("--body", "UMA_Human_Male")
OUT = bpy.path.abspath(opt("--out", "clothes-fit/compare"))
if not PREV:
    raise SystemExit("--previous <blend> is required")
os.makedirs(OUT, exist_ok=True)

current = bpy.data.objects.get(NAME)
if current is None:
    raise SystemExit("no object %r in this file" % NAME)

existing = {ob.name for ob in bpy.data.objects}
bpy.ops.wm.append(filepath=os.path.join(os.path.abspath(PREV), "Object", NAME),
                  directory=os.path.join(os.path.abspath(PREV), "Object") + os.sep, filename=NAME)
bpy.context.view_layer.update()
added = [ob for ob in bpy.data.objects if ob.name not in existing and ob.type == "MESH"]
if not added:
    raise SystemExit("append produced no mesh")
previous = added[0]
print("COMPARE current=%s previous=%s" % (current.name, previous.name))

for ob in bpy.data.objects:
    if ob.type == "MESH" and ob.name not in (BODY, current.name, previous.name):
        ob.hide_render = True
for ob in (current, previous):
    ob.hide_render = False
    ob.hide_viewport = False

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = 1000
scene.render.resolution_y = 800
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "OBJECT"
scene.display.shading.show_object_outline = True
scene.display.shading.show_specular_highlight = False
scene.world.color = (0.16, 0.16, 0.16)
bpy.data.objects[BODY].color = (0.62, 0.58, 0.55, 1.0)
current.color = (0.85, 0.15, 0.10, 1.0)      # red  = this build
previous.color = (0.12, 0.35, 0.90, 1.0)     # blue = the build compared against

dg = bpy.context.evaluated_depsgraph_get()
pts = []
for ob in (current, previous):
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    pts.extend([ev.matrix_world @ v.co for v in me.vertices])
    ev.to_mesh_clear()

# LEFT hand only: the shell whose centroid is at negative X.
left = [p for p in pts if p.x < 0.0] or pts
lo = Vector((min(p.x for p in left), min(p.y for p in left), min(p.z for p in left)))
hi = Vector((max(p.x for p in left), max(p.y for p in left), max(p.z for p in left)))
c = (lo + hi) * 0.5
span = max((hi - lo).x, (hi - lo).y, (hi - lo).z) * 1.8

cam_data = bpy.data.cameras.new("CmpCam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = span
cam = bpy.data.objects.new("CmpCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam


def shoot(name, loc, rot):
    cam.location = loc
    cam.rotation_euler = rot
    scene.render.filepath = os.path.join(OUT, name)
    bpy.ops.render.render(write_still=True)
    print("COMPARE_IMAGE %s" % scene.render.filepath)


shoot("left-front.png", (c.x, c.y - 0.7, c.z), (1.5708, 0.0, 0.0))
shoot("left-top.png", (c.x, c.y, c.z + 0.7), (0.0, 0.0, 0.0))
shoot("left-side.png", (c.x - 0.7, c.y, c.z), (1.5708, 0.0, -1.5708))
print("COMPARE_DONE")
