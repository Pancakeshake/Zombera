r"""Mark every body finger tip and the nearest point of the glove to it, then render the pairs.

  blender -b clothes-fit\build76\steps\04-fit\fitted.blend --python AgentScripts\render_finger_markers.py -- \
      --glove "Swat Gloves_M" --body UMA_Human_Male --outdir clothes-fit/build76/steps/04-fit/finger-markers

NO GUESSING. The body's five fingers are known from the rig (`HandFinger01..05`), so each gets its own colour and
a marker at its tip. The glove gets the SAME colour on the glove vertex nearest that tip. If a finger is covered,
its two markers sit on top of each other; if the glove's finger tube is short, its marker stops short and the gap
is the number in the table. Nothing here has to decide which glove tube is the thumb.
"""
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
OUT = bpy.path.abspath(opt("--outdir", "clothes-fit/build76/steps/04-fit/finger-markers"))
os.makedirs(OUT, exist_ok=True)

PALETTE = {
    1: (0.95, 0.10, 0.10, 1.0),
    2: (0.98, 0.55, 0.05, 1.0),
    3: (0.98, 0.92, 0.10, 1.0),
    4: (0.15, 0.85, 0.25, 1.0),
    5: (0.20, 0.45, 0.98, 1.0),
}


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
gmw = ev.matrix_world
gpts = [gmw @ v.co for v in me.vertices]
gpolys = [tuple(p.vertices) for p in me.polygons]
ev.to_mesh_clear()

rig = next((m.object for m in gob.modifiers if m.type == "ARMATURE" and m.object), None)
if rig is None:
    raise SystemExit("glove has no armature modifier")

print("MARK|side|finger|tip|nearest glove point|gap m")
for side, prefix in (("left", "Left"), ("right", "Right")):
    for idx in range(1, 6):
        tipb = ["%sHandFinger%02d_%02d" % (prefix, idx, j) for j in (1, 2, 3)]
        pbs = [rig.pose.bones.get(b) for b in tipb]
        if any(pb is None for pb in pbs):
            continue
        tip = rig.matrix_world @ pbs[-1].tail
        # nearest glove vertex, restricted to that side of the body
        sidepts = [(p, i) for i, p in enumerate(gpts) if (p.x > 0) == (side == "left")]
        near_p, near_i = min(sidepts, key=lambda pi: (pi[0] - tip).length)
        print("MARK|%s|%02d|(%.3f,%.3f,%.3f)|(%.3f,%.3f,%.3f)|%.4f"
              % (side, idx, tip.x, tip.y, tip.z, near_p.x, near_p.y, near_p.z, (near_p - tip).length))

# ------------------------------------------------------------------ render
for ob in bpy.data.objects:
    ob.hide_render = ob.name not in (GLOVE, BODY)
scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = 1000
scene.render.resolution_y = 800
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "OBJECT"
scene.display.shading.show_object_outline = True
scene.display.shading.show_specular_highlight = False
scene.world.color = (0.14, 0.14, 0.14)
bpy.data.objects[BODY].color = (0.60, 0.58, 0.55, 1.0)
gob.color = (0.09, 0.09, 0.11, 1.0)

markers = []


def add_marker(loc, colour, radius):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=radius, location=loc)
    ob = bpy.context.active_object
    ob.color = colour
    ob.hide_render = False
    markers.append(ob)
    return ob


for side, prefix in (("left", "Left"), ("right", "Right")):
    for idx in range(1, 6):
        tipb = ["%sHandFinger%02d_%02d" % (prefix, idx, j) for j in (1, 2, 3)]
        pbs = [rig.pose.bones.get(b) for b in tipb]
        if any(pb is None for pb in pbs):
            continue
        tip = rig.matrix_world @ pbs[-1].tail
        sidepts = [p for p in gpts if (p.x > 0) == (side == "left")]
        near_p = min(sidepts, key=lambda p: (p - tip).length)
        colour = PALETTE[idx]
        add_marker(tip, colour, 0.0055)                       # body finger tip
        add_marker(near_p, colour, 0.011)                     # where the glove reaches for it

cam_data = bpy.data.cameras.new("MarkCam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("MarkCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
lo = Vector((min(p.x for p in gpts), min(p.y for p in gpts), min(p.z for p in gpts)))
hi = Vector((max(p.x for p in gpts), max(p.y for p in gpts), max(p.z for p in gpts)))
c = (lo + hi) * 0.5
span = max((hi - lo).x, (hi - lo).y, 0.45)

for name, loc, rot in (("markers-back.png", (c.x, c.y + 0.9, c.z), (1.5708, 0.0, 3.1416)),
                       ("markers-front.png", (c.x, c.y - 0.9, c.z), (1.5708, 0.0, 0.0)),
                       ("markers-top.png", (c.x, c.y, c.z + 0.9), (0.0, 0.0, 0.0))):
    cam.location = loc
    cam.rotation_euler = rot
    cam_data.ortho_scale = span * 1.15
    scene.render.filepath = os.path.join(OUT, name)
    bpy.ops.render.render(write_still=True)
    print("MARK|%s" % scene.render.filepath)

# close-ups, one per hand, so the coloured markers are legible
for side, sx in (("left", 1.0), ("right", -1.0)):
    hp = [p for p in gpts if (p.x > 0) == (side == "left")]
    hc = sum(hp, Vector()) / len(hp)
    for tag, loc, rot in (("back", (hc.x, hc.y + 0.6, hc.z), (1.5708, 0.0, 3.1416)),
                          ("top", (hc.x, hc.y, hc.z + 0.6), (0.0, 0.0, 0.0))):
        cam.location = loc
        cam.rotation_euler = rot
        cam_data.ortho_scale = 0.30
        name = "markers-%s-%s.png" % (side, tag)
        scene.render.filepath = os.path.join(OUT, name)
        bpy.ops.render.render(write_still=True)
        print("MARK|%s" % scene.render.filepath)
print("MARK_END")
