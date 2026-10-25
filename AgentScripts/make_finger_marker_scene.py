r"""Build a scene with the fitted glove, the body, and TWO sets of fingertip markers per hand.

  blender -b clothes-fit\build76\steps\04-fit\fitted.blend --python AgentScripts\make_finger_marker_scene.py -- \
      --out clothes-fit\gloves\finger-markers.blend

Set A (BODY)   small spheres (r=5 mm) exactly on each fingertip bone tail.
Set B (GLOVE)  larger spheres (r=9 mm) on the end of the glove's own finger, i.e. the glove vertex belonging to
               that finger that is farthest along the finger's direction. Same colour per finger, so a pair that
               lines up is a finger that is covered.

Everything is named `MARK_<SET>_<L|R><finger>` so the outliner reads as a table, and the legend is written into
the file as a Text datablock.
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
OUT = bpy.path.abspath(opt("--out", "clothes-fit/gloves/finger-markers.blend"))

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
rig = next((m.object for m in gob.modifiers if m.type == "ARMATURE" and m.object), None)
if rig is None:
    raise SystemExit("glove has no armature modifier")

for o in (gob, bob, rig):
    o.hide_set(False)
    o.hide_viewport = False
bpy.context.view_layer.update()

dg = bpy.context.evaluated_depsgraph_get()
ev = gob.evaluated_get(dg)
me = ev.to_mesh()
gpts = [ev.matrix_world @ v.co for v in me.vertices]
ev.to_mesh_clear()
lo_edges = [(e.vertices[0], e.vertices[1]) for e in gob.data.edges]

# ---------------------------------------------------------------- tips FIRST
# Read every bone position BEFORE the scene is cleaned. `Hips` is parented to a `Position` empty, and deleting
# that empty re-computes `rig.matrix_world`, which silently moves every bone (measured: a fingertip at z 1.095
# came out at z 2.146 after the cleanup).
tips = {"BODY": {"L": [], "R": []}, "GLOVE": {"L": [], "R": []}}
for side, prefix, tag in (("left", "Left", "L"), ("right", "Right", "R")):
    shell = [p for p in gpts if (p.x > 0) == (tag == "L")]
    for idx in range(1, 6):
        chain = ["%sHandFinger%02d_%02d" % (prefix, idx, j) for j in (1, 2, 3)]
        pbs = [rig.pose.bones.get(b) for b in chain]
        if any(pb is None for pb in pbs):
            continue
        world = [rig.matrix_world @ pb.head for pb in pbs] + [rig.matrix_world @ pbs[-1].tail]
        tip = world[-1]
        tips["BODY"][tag].append((idx, tip))
        # The glove's point for this finger: the glove vertex nearest that fingertip. A tube-segmentation attempt
        # was measured first and rejected - cutting the shell at 58 % left ONE island per hand (the fingers are
        # joined through the palm), and "farthest along the finger axis" collapsed three fingers onto one vertex.
        shell = [p for p in gpts if (p.x > 0) == (tag == "L")]
        tips["GLOVE"][tag].append((idx, min(shell, key=lambda p: (p - tip).length)))

# ---------------------------------------------------------------- clean the scene down
# KEEP THE WHOLE PARENT CHAIN, AND PUT THE WORLD MATRICES BACK AFTERWARDS. Two separate failures were measured
# here: deleting `Position` moved everything (the rig re-evaluated without it), and even with the chain kept the
# GLOVE alone shifted +0.174 m in Y - its centroid went from y=0.0305 in fitted.blend to y=0.2049 in the saved
# scene while the body did not move at all. So the matrices are captured up front and re-applied after the purge.
saved_world = {ob.name: ob.matrix_world.copy() for ob in (gob, bob)}
keep = {gob.name, bob.name, rig.name}
for ob in (gob, bob, rig):
    parent = ob.parent
    while parent is not None:
        keep.add(parent.name)
        parent = parent.parent
for ob in list(bpy.data.objects):
    if ob.name not in keep:
        bpy.data.objects.remove(ob, do_unlink=True)
bpy.context.view_layer.update()
for name, matrix in saved_world.items():
    bpy.data.objects[name].matrix_world = matrix
bpy.context.view_layer.update()
for name in saved_world:
    now = bpy.data.objects[name]
    drift = (now.matrix_world.translation - saved_world[name].translation).length
    print("SCENE|restored|%s|drift=%.6f m" % (name, drift))

for set_name, per_side in tips.items():
    for tag, entries in per_side.items():
        for idx, point in entries:
            bpy.ops.mesh.primitive_uv_sphere_add(
                radius=0.005 if set_name == "BODY" else 0.009, location=point,
                segments=16, ring_count=8)
            m = bpy.context.active_object
            m.name = "MARK_%s_%s%02d" % (set_name, tag, idx)
            m.color = PALETTE[idx]
            for k in range(len(m.data.polygons)):
                pass
            print("SCENE|%s|(%.3f,%.3f,%.3f)" % (m.name, point.x, point.y, point.z))

# ---------------------------------------------------------------- viewport + camera
scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "OBJECT"
scene.display.shading.show_object_outline = True
scene.display.shading.show_specular_highlight = False
scene.world.color = (0.13, 0.13, 0.14)
bob.color = (0.60, 0.58, 0.55, 1.0)
gob.color = (0.09, 0.09, 0.11, 1.0)

lo = Vector((min(p.x for p in gpts), min(p.y for p in gpts), min(p.z for p in gpts)))
hi = Vector((max(p.x for p in gpts), max(p.y for p in gpts), max(p.z for p in gpts)))
c = (lo + hi) * 0.5


def make_cam(name, loc, rot, scale):
    data = bpy.data.cameras.new(name)
    data.type = "ORTHO"
    data.ortho_scale = scale
    cam = bpy.data.objects.new(name, data)
    scene.collection.objects.link(cam)
    cam.location = loc
    cam.rotation_euler = rot
    return cam


# three cameras, so the scene opens on the pair and can be switched to a hand without moving anything
both = make_cam("Cam_Both", (c.x, c.y - 1.0, c.z), (1.5708, 0.0, 0.0), (hi - lo).x * 1.10)
left_pts = [p for p in gpts if p.x > 0]
right_pts = [p for p in gpts if p.x <= 0]
for name, pts in (("Cam_Left", left_pts), ("Cam_Right", right_pts)):
    hc = sum(pts, Vector()) / len(pts)
    make_cam(name, (hc.x, hc.y - 0.6, hc.z), (1.5708, 0.0, 0.0), 0.30)
scene.camera = both
scene.render.resolution_x = 1400
scene.render.resolution_y = 900

legend = bpy.data.texts.new("MARKER_LEGEND")
legend.write(
    "Two marker sets per hand, same colour = same finger index.\n\n"
    "  MARK_BODY_<L|R>nn   r=5 mm  on the fingertip BONE TAIL (the hand's real tip)\n"
    "  MARK_GLOVE_<L|R>nn  r=9 mm  the glove's own end for that finger\n\n"
    "colours:  01 red   02 orange   03 yellow   04 green   05 blue\n\n"
    "A pair that coincides = that finger is covered by the glove.\n"
    "A separated pair = the glove's finger ends short by that distance.\n")

os.makedirs(os.path.dirname(OUT) or ".", exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("SCENE|saved|%s" % OUT)
print("SCENE|objects|%s" % ", ".join(sorted(o.name for o in bpy.data.objects)))
print("SCENE_END")
