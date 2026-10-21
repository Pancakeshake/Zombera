"""Count disconnected mesh islands per weapon in Weapons.blend.

Hypothesis to test: Quad Remesher's global remesh destroys the weapons that are built from many small
disconnected parts (sights, bolts, magazines, bow limbs) and preserves the ones that are mostly one
solid chunk. If the island count separates the good results from the broken ones, that is the variable
that matters - not the quad budget.

Read-only. Run:
  blender --background <master.blend> --python <this> -- <object> [<object> ...]
"""

import sys
import bpy

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else []
if not names:
    names = ["Uzi", "LMG", "Revolver", "Pistol", "Shotgun", "M14", "50_Cal_Sniper_Rifle",
             "Crossbow", "RPG"]

print("=" * 88)
print(f"{'object':24s} {'verts':>6s} {'polys':>6s} {'islands':>8s} {'largest%':>9s} "
      f"{'tiny<50v':>8s} {'thin(bbox)':>10s}")
print("=" * 88)

for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print(f"{name:24s} MISSING")
        continue
    me = obj.data

    # Union-find over edges -> connected components of the vertex graph.
    parent = list(range(len(me.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    for edge in me.edges:
        union(edge.vertices[0], edge.vertices[1])

    comps = {}
    for v in me.vertices:
        comps.setdefault(find(v.index), []).append(v.index)
    sizes = sorted((len(v) for v in comps.values()), reverse=True)
    largest_pct = (sizes[0] / len(me.vertices) * 100.0) if sizes else 0.0
    tiny = sum(1 for s in sizes if s < 50)

    # "Thinness": smallest bbox span of the object, relative to its longest. A bow limb or a sling is
    # thin; a receiver is not.
    dims = sorted(obj.dimensions)
    thin = dims[0] / dims[2] if dims[2] > 0 else 0.0

    print(f"{name:24s} {len(me.vertices):6d} {len(me.polygons):6d} {len(comps):8d} "
          f"{largest_pct:8.1f}% {tiny:8d} {thin:10.4f}")
