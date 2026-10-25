"""Is the garment's visible surface facing outward? Measured along body rays, not by adjacency.

`fix_winding` (EquipClothesOnUmaBody.py) calls `bmesh.ops.recalc_face_normals`, which resolves orientation
from each island's own topology and never consults the body. The file itself records that this operator
"flips the whole garment inside out" on an open shell (the trousers note). For the Swat Armour it flipped
1197 of 1699 male faces and 296 of 1867 female faces from ONE authored source, so at most one of the two is
right.

This decides it without trusting any of that: for a body point, cast a ray OUTWARD. The first garment
surface that ray meets is the surface a camera sees from outside. Its winding normal must point along the
ray (outward). If it points back at the body, that face is back-facing and, in a backface-culled material,
renders as a hole - the body showing through.

Run:
  blender --background <build.blend> --python AgentScripts/probe_garment_facing.py -- --garments "Swat Armour_M,Swat Armour_F"
"""

import argparse
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser()
_p.add_argument("--garments", required=True)
_p.add_argument("--reach", type=float, default=0.30)
opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])


class _Body:
    def __init__(self, verts, tris, bvh):
        self.verts, self.tris, self.bvh = verts, tris, bvh

    def signed(self, p, radius=1.0):
        hit = self.bvh.find_nearest(p, radius)
        if hit[0] is None:
            return None
        return (p - hit[0]).dot(hit[1]), hit[0], hit[1]


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(ply.vertices) for ply in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


def body_of(garment_pts):
    centre = sum(garment_pts, Vector()) / len(garment_pts)
    best = None
    for cand in bpy.data.objects:
        if cand.type != "MESH" or not cand.name.startswith("UMA_Human"):
            continue
        verts, tris = evaluated(cand)
        if not verts:
            continue
        d = (sum(verts, Vector()) / len(verts) - centre).length
        if best is None or d < best[0]:
            best = (d, cand, verts, tris)
    if best is None:
        return None, None
    return best[1], _Body(best[2], best[3], BVHTree.FromPolygons(best[2], best[3], all_triangles=False))


def face_normal(verts, poly):
    a = verts[poly[0]]
    b = verts[poly[1]]
    c = verts[poly[2]]
    n = (b - a).cross(c - a)
    return n.normalized() if n.length > 1e-12 else None


print("=" * 96)
print("VISIBLE-SURFACE FACING  (first garment surface hit by an outward body ray)")
print("=" * 96)
for name in [n.strip() for n in opts.garments.split(",") if n.strip()]:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("  %s: MISSING" % name)
        continue
    verts, tris = evaluated(obj)
    gbvh = BVHTree.FromPolygons(verts, tris, all_triangles=False)
    body, surface = body_of(verts)
    if surface is None:
        print("  %s: no body" % name)
        continue
    zmin = min(p.z for p in verts)
    zmax = max(p.z for p in verts)
    hits = back = 0
    for p in surface.verts:
        if not (zmin <= p.z <= zmax):
            continue
        s = surface.signed(p, 0.30)
        if s is None:
            continue
        nor = s[2]
        # FROM OUTSIDE, INWARD. Casting outward from a body point hits the garment's INNER wall first
        # whenever the garment has thickness, and that wall is correctly wound to face the body - so an
        # outward cast reports a healthy two-walled shell as ~100% back-facing. Coming from outside, the
        # first surface met is the one a camera sees, which is the only one that can be "inside out".
        loc, g_nor, index, dist = gbvh.ray_cast(p + nor * 0.500, -nor, 0.500)
        if loc is None or index is None:
            continue
        fn = face_normal(verts, tris[index])
        if fn is None:
            continue
        hits += 1
        if fn.dot(nor) < 0.0:
            back += 1
    pct = 100.0 * back / max(1, hits)
    print("  %-18s on %-18s  %5d surfaces seen, %5d back-facing = %5.1f%%"
          % (name, body.name, hits, back, pct))
    if pct > 50.0:
        print("      => THE PANEL IS INSIDE OUT: a controller-culled render shows the body through it.")
    elif pct > 10.0:
        print("      => mixed islands: part of the garment is inside out.")
    else:
        print("      => outer surface faces outward; winding is not the visible fault here.")
print()
print("FACING_DONE")
