"""Prove the 50_Cal's shards are a REMESHER product, not data already broken in Weapons.blend.

If the source mesh already contains loose fragments, no retopo setting can fix them and the weapon needs
hand work or a different tool. If the source is one watertight shape and only the remesh produces
fragments, the problem is the remesher's handling of this geometry.

Read-only. Run:
  blender --background D:\\Downloads\\Weapons.blend --python <this> -- 50_Cal_Sniper_Rifle
"""

import sys
import bpy

argv = sys.argv
names = argv[argv.index("--") + 1:] if "--" in argv else ["50_Cal_Sniper_Rifle", "LMG"]

for name in names:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print(f"{name}: MISSING")
        continue
    me = obj.data

    parent = list(range(len(me.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for edge in me.edges:
        ra, rb = find(edge.vertices[0]), find(edge.vertices[1])
        if ra != rb:
            parent[rb] = ra

    comps = {}
    for v in me.vertices:
        comps.setdefault(find(v.index), []).append(v.index)
    sizes = sorted((len(v) for v in comps.values()), reverse=True)

    print(f"\n=== {name} (SOURCE, from Weapons.blend) ===")
    print(f"  verts   : {len(me.vertices)}")
    print(f"  polys   : {len(me.polygons)}")
    print(f"  islands : {len(sizes)}")
    print(f"  sizes   : {sizes[:12]}{' ...' if len(sizes) > 12 else ''}")
    print(f"  dims    : ({obj.dimensions.x:.4f}, {obj.dimensions.y:.4f}, {obj.dimensions.z:.4f})")

    # A "shard" is a tiny island. If the SOURCE has them, the breakage is pre-existing.
    tiny = [s for s in sizes if s < 50]
    print(f"  tiny islands (<50 verts): {len(tiny)} {tiny[:12]}")
    if len(sizes) == 1:
        print("  VERDICT: single connected component - the source is NOT pre-broken")
    elif len(tiny) == 0:
        print("  VERDICT: multiple parts but all substantial - not pre-broken")
    else:
        print(f"  VERDICT: {len(tiny)} tiny fragment island(s) present IN THE SOURCE")
