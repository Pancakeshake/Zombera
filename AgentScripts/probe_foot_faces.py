"""Sample the body's foot FACES, not just their vertices, against the boot surface.

`enclose_foot` tests foot VERTICES. The body's foot is a coarse mesh (3-4 cm faces), so a face can
bulge through a concave part of the boot while every vertex of it is still inside - which is exactly
what a small pink triangle at the boot's arch looks like. This probe reports those faces.

  blender --background <fitted.blend> --python AgentScripts/probe_foot_faces.py -- \
      --body UMA_Human_Male --boots "Swat Boots_M" --tag M

Read-only.
"""

import argparse
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\scripts\blender")
import EquipClothesOnUmaBody as eq  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--boots", default="Swat Boots_M")
p.add_argument("--tag", default="M")
p.add_argument("--z-max", type=float, default=0.16)
opts = p.parse_args(args)


def world(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


body = bpy.data.objects[opts.body]
boots = bpy.data.objects[opts.boots]
bpts, bpolys = world(boots)
bbvh = BVHTree.FromPolygons(bpts, bpolys, all_triangles=False)
pts, polys = world(body)

rows = []
for poly in polys:
    qs = [pts[i] for i in poly]
    if max(q.z for q in qs) > opts.z_max:
        continue
    samples = [sum(qs, Vector()) / len(qs)]
    for a in range(len(qs)):
        samples.append((qs[a] + qs[(a + 1) % len(qs)]) * 0.5)
    worst = None
    for s in samples:
        loc, nor, _i, _d = bbvh.find_nearest(s, 0.5)
        if loc is None:
            continue
        sd = (s - loc).dot(nor)
        if worst is None or sd > worst[0]:
            worst = (sd, s)
    if worst is not None:
        rows.append((worst[0], worst[1], len(qs)))

rows.sort(reverse=True)
outside = [r for r in rows if r[0] > 0.002]
print("FOOTFACES %s  foot_faces=%d  face_samples_outside_2mm=%d" % (opts.tag, len(rows), len(outside)))
for sd, s, n in outside[:12]:
    print("  outside %+.4f  at (%+.4f, %+.4f, %+.4f)  n=%d" % (sd, s.x, s.y, s.z, n))
