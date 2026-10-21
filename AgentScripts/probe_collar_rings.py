"""Measure the collar ring on FINAL garment geometry, and compare it with what placement intended.

The collar-scale lever logs the ring shrinking at placement, but the render barely changes. The suspicion is
that the stages after placement put it back: `conform` projects boundary vertices at full strength
(`--conform-boundary 1.0`), so a 16-vertex ring is pulled onto the nearest body surface wherever placement left
it. This measures the ring in the OUTPUT, which is the only number that can settle it.

Read-only. Works on a gallery scene (objects named wear_<col>_<M|F>) or on a real garment object.

Run:
  blender --background <gallery.blend> --python AgentScripts/probe_collar_rings.py -- gallery
  blender --background <build.blend> --python AgentScripts/probe_collar_rings.py -- garment White_Shirt_M
"""

import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else ["gallery"]
mode = args[0]


def rings_of(verts, tris):
    use = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    adjacency = {}
    for (i, j), count in use.items():
        if count != 1:
            continue
        adjacency.setdefault(i, set()).add(j)
        adjacency.setdefault(j, set()).add(i)
    seen = set()
    out = []
    for start in adjacency:
        if start in seen:
            continue
        stack = [start]
        seen.add(start)
        comp = []
        while stack:
            v = stack.pop()
            comp.append(v)
            for nb in adjacency[v]:
                if nb not in seen:
                    seen.add(nb)
                    stack.append(nb)
        pts = [verts[i] for i in comp]
        centre = sum(pts, Vector((0.0, 0.0, 0.0))) / len(pts)
        radius = sum((p - centre).length for p in pts) / len(pts)
        out.append((centre.z, len(comp), radius, centre))
    out.sort(reverse=True)
    return out


def measure(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    mw = obj.matrix_world
    verts = [mw @ v.co for v in me.vertices]
    tris = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return verts, tris


targets = []
if mode == "gallery":
    coll = bpy.data.collections.get("FittingGallery")
    if coll is None:
        raise SystemExit("no FittingGallery collection in this file")
    targets = sorted([o for o in coll.objects if o.name.startswith("wear_")], key=lambda o: o.name)
else:
    targets = [bpy.data.objects[n] for n in args[1:] if bpy.data.objects.get(n)]

print("%-18s %-6s %-8s %-8s %s" % ("object", "verts", "rings", "collar_r", "all rings (z, count, radius)"))
for obj in targets:
    verts, tris = measure(obj)
    rings = rings_of(verts, tris)
    if not rings:
        print("%-18s %-6d %-8d %s" % (obj.name, len(verts), len(rings), "NO BOUNDARY RINGS"))
        continue
    collar = rings[0]
    detail = "  ".join("z%.3f n%d r%.3f" % (z, n, r) for z, n, r, _c in rings)
    print("%-18s %-6d %-8d %-8.4f %s" % (obj.name, len(verts), len(rings), collar[2], detail))
print("PROBE_DONE")
