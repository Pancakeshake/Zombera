r"""Which way is each glove rolled, and where is the hand's thumb?

  blender -b clothes-fit\build76\steps\04-fit\fitted.blend --python AgentScripts\probe_glove_roll.py -- \
      --glove "Swat Gloves_M" --body UMA_Human_Male

`place_gloves` aligns the glove's cuff->fingertip axis with the arm using `rotation_difference`, which is the
MINIMAL rotation between two vectors - it leaves the roll about that axis arbitrary. This measures that roll:
the glove's thumb lobe (the vertex farthest from the shell's own long axis) against the hand's thumb.
"""
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


GLOVE = opt("--glove", "Swat Gloves_M")
BODY = opt("--body", "UMA_Human_Male")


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

# split the fitted pair into two shells by x sign (they are already placed, one per side)
left = [p for p in gpts if p.x > 0]
right = [p for p in gpts if p.x <= 0]

groups = {g.index: g.name for g in bob.vertex_groups}
finger_pts = {}
for v in bob.data.vertices:
    for g in v.groups:
        name = groups.get(g.group, "")
        if g.weight > 0.4 and "HandFinger" in name:
            finger_pts.setdefault(name[:name.rfind("_")], []).append(bob.matrix_world @ v.co)


def centroid(pts):
    return sum(pts, Vector()) / max(1, len(pts))


def long_axis(pts):
    c = centroid(pts)
    best, bestd = None, -1.0
    for p in pts[::7]:
        d = (p - c).length
        if d > bestd:
            best, bestd = p, d
    return c, (best - c).normalized()


for side, pts in (("Left", left), ("Right", right)):
    c, axis = long_axis(pts)
    # thumb lobe: farthest from the shell's OWN long axis, after removing the axial component
    best, bestr = None, -1.0
    for p in pts[::3]:
        rel = p - c
        radial = rel - axis * rel.dot(axis)
        if radial.length > bestr:
            best, bestr = radial, radial.length
    thumb_dir = best.normalized()
    print("ROLL|%s|glove_axis=(%.3f,%.3f,%.3f)|thumb_lobe_r=%.3f dir=(%.3f,%.3f,%.3f)"
          % (side, axis.x, axis.y, axis.z, bestr, thumb_dir.x, thumb_dir.y, thumb_dir.z))

    hand_thumb = None
    for name in sorted(finger_pts):
        if not name.startswith(side + "HandFinger"):
            continue
        fc = centroid(finger_pts[name])
        rel = fc - c
        radial = rel - axis * rel.dot(axis)
        print("ROLL|%s|%s|centroid=(%.3f,%.3f,%.3f)|radial_length=%.3f"
              % (side, name[len(side) + 4:], fc.x, fc.y, fc.z, radial.length))
        if hand_thumb is None or radial.length > hand_thumb[1]:
            hand_thumb = (radial.normalized(), radial.length)
    if hand_thumb is not None:
        ang = thumb_dir.angle(hand_thumb[0])
        print("ROLL|%s|glove_thumb_vs_hand_thumb_angle=%.1f deg" % (side, ang * 57.2958))
print("ROLL_END")
