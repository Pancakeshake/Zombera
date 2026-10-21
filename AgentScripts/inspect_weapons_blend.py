"""Inventory Weapons.blend: collections, their objects, poly counts, UV layers.

Read-only. Run:
  blender --background D:\Downloads\Weapons.blend --python <this>
"""

import bpy

print("=" * 84)
print("COLLECTIONS IN WEAPONS.BLEND")
print("=" * 84)
for coll in bpy.data.collections:
    objs = list(coll.objects)
    meshes = [o for o in objs if o.type == "MESH"]
    tris = 0
    for o in meshes:
        tris += sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
    print(f"  {coll.name:26s} objects={len(objs):3d} meshes={len(meshes):3d} tris={tris:7d}")

print()
print("=" * 84)
print("EVERY MESH OBJECT (name, polys, tris, UV layers, materials, parent)")
print("=" * 84)
# Which collections each object belongs to
obj_colls = {}
for coll in bpy.data.collections:
    for o in coll.objects:
        obj_colls.setdefault(o.name, []).append(coll.name)

rows = []
for o in bpy.data.objects:
    if o.type != "MESH":
        continue
    polys = len(o.data.polygons)
    quads = sum(1 for p in o.data.polygons if len(p.vertices) == 4)
    tris = sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
    uvs = [lay.name for lay in o.data.uv_layers]
    mats = [s.material.name for s in o.material_slots if s.material]
    colls = ",".join(sorted(obj_colls.get(o.name, [])))
    rows.append((tris, o.name, len(o.data.vertices), polys, quads, uvs, mats, colls,
                 o.parent.name if o.parent else "-"))

rows.sort(reverse=True)
print(f"{'object':30s} {'verts':>6s} {'polys':>6s} {'quads':>6s} {'tris':>6s} "
      f"{'uv':>16s}  collections")
for tris, name, verts, polys, quads, uvs, mats, colls, parent in rows:
    uvs_s = ",".join(uvs) if uvs else "-"
    print(f"{name:30s} {verts:6d} {polys:6d} {quads:6d} {tris:6d} {uvs_s:>16s}  {colls}")

print()
print("=" * 84)
print("ARMATURES")
print("=" * 84)
for o in bpy.data.objects:
    if o.type == "ARMATURE":
        print(f"  {o.name:30s} bones={len(o.data.bones):3d} "
              f"scale={tuple(round(v, 4) for v in o.scale)}")
