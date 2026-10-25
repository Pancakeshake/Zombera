r"""Per-finger poke: how much of each hand finger is OUTSIDE the fitted glove.

  blender -b clothes-fit\build76\steps\04-fit\fitted.blend --python AgentScripts\probe_finger_poke.py -- \
      --glove "Swat Gloves_M" --body UMA_Human_Male

If the pair is on the wrong hands, the thumb and index of one side read far worse than the other's - the glove's
thumb tube is on the wrong side of the hand, so that digit has no cloth over it at all.
"""
import sys

import bpy
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


GLOVE = opt("--glove", "Swat Gloves_M")
BODY = opt("--body", "UMA_Human_Male")
REACH = float(opt("--reach", "0.06"))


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


def mesh_world(obj):
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


gpts, gpolys = mesh_world(gob)
bpts, _ = mesh_world(bob)
bvh = BVHTree.FromPolygons(gpts, gpolys)
print("FP|glove=%s verts=%d | body=%s verts=%d" % (GLOVE, len(gpts), BODY, len(bpts)))

groups = {g.index: g.name for g in bob.vertex_groups}
for side in ("Left", "Right"):
    total = outside = 0
    per_finger = {}
    for v in bob.data.vertices:
        names = [groups[g.group] for g in v.groups if g.weight > 0.3 and g.group in groups]
        fingers = [n for n in names if n.startswith(side + "HandFinger")]
        if not fingers:
            continue
        p = bob.matrix_world @ v.co
        loc, nor, _i, dist = bvh.find_nearest(p, REACH)
        if loc is None:
            continue
        signed = (p - loc).dot(nor)
        bad = signed > 0.002
        total += 1
        outside += 1 if bad else 0
        key = sorted(fingers)[0][len(side) + 4:][:8]        # "Finger01"
        slot = per_finger.setdefault(key, [0, 0])
        slot[0] += 1
        slot[1] += 1 if bad else 0
    print("FP|%s|total=%d outside=%d (%.0f%%)" % (side, total, outside, 100.0 * outside / max(1, total)))
    for key in sorted(per_finger):
        n, bad = per_finger[key]
        print("FP|%s|%s|near=%d outside=%d (%.0f%%)" % (side, key, n, bad, 100.0 * bad / max(1, n)))
print("FP_END")
