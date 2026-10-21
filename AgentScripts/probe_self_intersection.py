"""Measure self-intersection of raw meshes - the source garment vs the fitted copies.

A crumple IS self-intersecting geometry. This measures it directly with a BVH self-overlap, so "the
source is malformed" stops being an impression and becomes a number, and so a repair can be scored.

Read-only.

Run:
  blender --background <blend> --python AgentScripts/probe_self_intersection.py -- White_Shirt White_Shirt_M White_Shirt_F
"""

import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["White_Shirt"]


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


print("=" * 86)
print("SELF-INTERSECTION")
print("=" * 86)
for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("  %-18s MISSING" % name)
        continue
    verts, tris = evaluated(obj)
    bvh = BVHTree.FromPolygons(verts, tris, all_triangles=False)
    pairs = bvh.overlap(bvh)
    hits = 0
    locations = []
    for a, b in pairs:
        if a >= b:
            continue
        if set(tris[a]) & set(tris[b]):
            continue
        hits += 1
        if len(locations) < 40:
            corner = [verts[i] for i in tris[a]]
            centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
            locations.append(centre)
    print()
    print("  %-18s %d verts %d faces -> %d self-intersecting face pairs"
          % (name, len(verts), len(tris), hits))
    if locations:
        zs = sorted(p.z for p in locations)
        xs = sorted(p.x for p in locations)
        ys = sorted(p.y for p in locations)
        print("       worst cluster spans x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f"
              % (xs[0], xs[-1], ys[0], ys[-1], zs[0], zs[-1]))
print()
print("PROBE_DONE")
