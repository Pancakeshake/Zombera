"""Where are the inward-facing facets, in world coordinates and body-relative terms?

Read-only. Prints each folded facet's centre and classifies it against the body's landmarks, so a guess
like "it must be the sleeve" can be checked rather than believed.

Run:
  blender --background <blend> --python AgentScripts/probe_fold_locations.py -- White_Shirt_F White_Shirt_M
"""

import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["White_Shirt_F"]


def evaluated(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("%s MISSING" % name)
        continue
    rig = next((m.object for m in obj.modifiers if m.type == "ARMATURE" and m.object), None)
    body = next(o for o in bpy.data.objects
                if o.type == "MESH" and o.parent is rig and o.name.startswith("UMA_Human"))
    bverts, btris = evaluated(body)
    bvh = BVHTree.FromPolygons(bverts, btris, all_triangles=False)
    mw = rig.matrix_world
    bones = rig.data.bones
    l_arm = mw @ bones["LeftArm"].head_local
    l_hand = mw @ bones["LeftHand"].head_local
    r_arm = mw @ bones["RightArm"].head_local
    r_hand = mw @ bones["RightHand"].head_local
    neck = mw @ bones["Neck"].head_local
    zlo = min(p.z for p in bverts)
    zhi = max(p.z for p in bverts)

    verts, tris = evaluated(obj)
    print("=" * 92)
    print("%s on %s" % (name, body.name))
    print("=" * 92)
    folds = []
    for tri in tris:
        corner = [verts[i] for i in tri]
        a, b, c = corner[0], corner[1], corner[2]
        tn = (b - a).cross(c - a)
        if tn.length < 1e-9:
            continue
        centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
        loc, nor, idx, dist = bvh.find_nearest(centre, 1.0)
        if loc is None:
            continue
        if tn.normalized().dot(nor) < 0.0:
            folds.append(centre)
    print("  %d folded facets" % len(folds))
    for i, p in enumerate(folds):
        def axis_dist(a, b):
            ab = b - a
            denom = max(1e-12, ab.dot(ab))
            t = max(0.0, min(1.0, (p - a).dot(ab) / denom))
            return (p - (a + ab * t)).length, t
        dl, tl = axis_dist(l_arm, l_hand)
        dr, tr = axis_dist(r_arm, r_hand)
        frac = (p.z - zlo) / max(1e-6, (zhi - zlo))
        which = "L-arm" if dl < dr else "R-arm"
        d, t = (dl, tl) if dl < dr else (dr, tr)
        side = "LEFT" if p.x > (l_arm.x + r_arm.x) / 2 else "RIGHT"
        region = ("sleeve" if d < 0.12 and 0.1 < t < 1.1 else
                  "chest/shoulder" if frac > 0.62 else "torso")
        print("    %2d  (%+.3f, %+.3f, %+.3f)  z=%.0f%%  %s  ortho-to-%s %.3f  t=%.2f  -> %s"
              % (i, p.x, p.y, p.z, 100 * frac, side, which, d, t, region))
print("PROBE_DONE")
