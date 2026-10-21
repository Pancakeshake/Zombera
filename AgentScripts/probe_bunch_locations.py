"""Locate the garment's worst bunching, in world coordinates, so the region can be named.

Run:
  blender --background <blend> --python AgentScripts/probe_bunch_locations.py -- White_Shirt_F
"""

import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
names = args or ["White_Shirt_F"]

CELL = 0.02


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
    from mathutils.bvhtree import BVHTree
    bvh = BVHTree.FromPolygons(bverts, btris, all_triangles=False)

    verts, _ = evaluated(obj)
    cells = {}
    for i, p in enumerate(verts):
        loc, nor, idx, dist = bvh.find_nearest(p, 1.0)
        if loc is None:
            continue
        key = (int(round(loc.x / CELL)), int(round(loc.y / CELL)), int(round(loc.z / CELL)))
        cells.setdefault(key, []).append(i)

    ranked = sorted(cells.items(), key=lambda kv: -len(kv[1]))
    print("=" * 90)
    print("%s on %s - worst bunched cells" % (name, body.name))
    print("=" * 90)
    print("  occupied cells %d, vertices %d, average %.2f per cell"
          % (len(cells), len(verts), len(verts) / max(1, len(cells))))
    body_lo = min(p.z for p in bverts)
    for key, idxs in ranked[:10]:
        centre = (key[0] * CELL, key[1] * CELL, key[2] * CELL)
        # classify the region against the body's own landmarks, so the position is readable
        frac = (centre[2] - body_lo) / max(1e-6, (max(p.z for p in bverts) - body_lo))
        print("    %2d verts at (%+.3f, %+.3f, %+.3f)   z = %.0f%% of body height"
              % (len(idxs), centre[0], centre[1], centre[2], 100.0 * frac))
print("PROBE_DONE")
