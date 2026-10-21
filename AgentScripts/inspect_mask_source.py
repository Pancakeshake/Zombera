"""Report the data needed to build region masks for a rigged retopo mesh.

Read-only. Prints vertex groups ranked by influence mass, the mesh's world bounds, and the UV bounds, so
a mask-baking script can derive hair / skin / clothing regions from the skeleton rather than from
hand-painted guesses.

Run:
  blender --background <rigged.blend> --python <this>
"""

import bpy

for obj in [o for o in bpy.data.objects if o.type == "MESH"]:
    me = obj.data
    print("=" * 88)
    print(f"MESH {obj.name!r}")
    print("=" * 88)
    print(f"  verts={len(me.vertices)} polys={len(me.polygons)} "
          f"uv={[l.name for l in me.uv_layers]} groups={len(obj.vertex_groups)}")
    print(f"  dims={tuple(round(v, 4) for v in obj.dimensions)}")

    # Rank groups by total weight mass - the ones that actually deform something.
    mass = {}
    for v in me.vertices:
        for g in v.groups:
            name = obj.vertex_groups[g.group].name if g.group < len(obj.vertex_groups) else "?"
            mass[name] = mass.get(name, 0.0) + g.weight
    print(f"  -- {len(mass)} groups with weight, ranked --")
    for name, m in sorted(mass.items(), key=lambda kv: -kv[1]):
        print(f"     {name:28s} mass={m:9.2f}")

    # Which vertices are FULLY weighted to one group (useful for clean region cuts).
    sole = {}
    for v in me.vertices:
        gs = [(obj.vertex_groups[g.group].name, g.weight) for g in v.groups if g.weight > 0]
        if len(gs) == 1:
            sole[gs[0][0]] = sole.get(gs[0][0], 0) + 1
    print(f"  -- vertices bound to exactly one group: {sum(sole.values())}/{len(me.vertices)} --")
    for name, n in sorted(sole.items(), key=lambda kv: -kv[1])[:20]:
        print(f"     {name:28s} {n:5d} verts")

    if me.uv_layers:
        uv = me.uv_layers.active.data
        us = [d.uv[0] for d in uv]
        vs = [d.uv[1] for d in uv]
        print(f"  UV bounds u[{min(us):.4f},{max(us):.4f}] v[{min(vs):.4f},{max(vs):.4f}]")
    print()

print("=" * 88)
print("ARMATURES")
print("=" * 88)
for o in [o for o in bpy.data.objects if o.type == "ARMATURE"]:
    print(f"  {o.name}: {len(o.data.bones)} bones")
    for b in o.data.bones:
        print(f"     {b.name:28s} head_z={b.head_local.z:8.4f} tail_z={b.tail_local.z:8.4f}")
