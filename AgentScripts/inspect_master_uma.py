"""Inventory a master .blend: collections, object counts, and whether weapon retopos already exist.

Read-only - opens and reports, never saves.

Run:
  blender --background <master.blend> --python <this> [-- --weapons]
"""

import sys
import bpy

argv = sys.argv
show_weapons = "--weapons" in argv

print("=" * 88)
print("COLLECTIONS")
print("=" * 88)
for coll in sorted(bpy.data.collections, key=lambda c: c.name):
    objs = list(coll.objects)
    meshes = [o for o in objs if o.type == "MESH"]
    arms = [o for o in objs if o.type == "ARMATURE"]
    tris = sum(sum(max(0, len(p.vertices) - 2) for p in o.data.polygons) for o in meshes)
    print(f"  {coll.name:26s} objs={len(objs):3d} mesh={len(meshes):3d} arm={len(arms):2d} tris={tris:8d}")

print()
print("=" * 88)
print("ALL MESH OBJECTS (sorted by name)")
print("=" * 88)
meshes = sorted([o for o in bpy.data.objects if o.type == "MESH"], key=lambda o: o.name.lower())
print(f"  total mesh objects: {len(meshes)}")
for o in meshes:
    tris = sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
    colls = ",".join(sorted(c.name for c in o.users_collection))
    uv = len(o.data.uv_layers)
    mats = len([s for s in o.material_slots if s.material])
    print(f"  {o.name:34s} verts={len(o.data.vertices):6d} polys={len(o.data.polygons):6d} "
          f"tris={tris:7d} uv={uv} mats={mats:2d}  [{colls}]")

print()
print("=" * 88)
print("ARMATURES")
print("=" * 88)
for o in sorted([o for o in bpy.data.objects if o.type == "ARMATURE"], key=lambda o: o.name.lower()):
    colls = ",".join(sorted(c.name for c in o.users_collection))
    print(f"  {o.name:34s} bones={len(o.data.bones):3d}  [{colls}]")

if show_weapons:
    print()
    print("=" * 88)
    print("WEAPON-LIKE OBJECTS (anything matching a ranged/melee name)")
    print("=" * 88)
    keys = ("uzi", "lmg", "revolver", "pistol", "shotgun", "m14", "50_cal", "sniper",
            "crossbow", "bow", "rpg", "axe", "pan", "katana", "cue", "sledge", "knife",
            "weapon", "gun", "rifle")
    hits = [o for o in bpy.data.objects if o.type == "MESH"
            and any(k in o.name.lower() for k in keys)]
    if not hits:
        print("  (none)")
    for o in sorted(hits, key=lambda x: x.name.lower()):
        tris = sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
        colls = ",".join(sorted(c.name for c in o.users_collection))
        print(f"  {o.name:34s} polys={len(o.data.polygons):6d} tris={tris:7d}  [{colls}]")

print()
print("=" * 88)
print("IMAGES: %d total, %d packed" % (len(bpy.data.images),
                                       sum(1 for i in bpy.data.images if i.packed_file)))
print("=" * 88)
