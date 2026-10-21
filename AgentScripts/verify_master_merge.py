"""Verify a merged master: retopo meshes present, materials wired, and whether textures are packed.

Read-only.

Run:
  blender --background <master.blend> --python <this>
"""

import os
import sys

import bpy

RETOPOS = ["Uzi_Retopo", "Crossbow_Retopo", "Revolver_Retopo", "Pistol_Retopo",
           "M14_Retopo", "Shotgun_Retopo", "RPG_Retopo"]

print("=" * 92)
print("MERGED RETOPO MESHES")
print("=" * 92)
missing = []
for name in RETOPOS:
    o = bpy.data.objects.get(name)
    if o is None:
        missing.append(name)
        print(f"  {name:22s} MISSING")
        continue
    orig = bpy.data.objects.get(name.replace("_Retopo", ""))
    tris = sum(max(0, len(p.vertices) - 2) for p in o.data.polygons)
    colls = ",".join(sorted(c.name for c in o.users_collection))
    mats = [s.material.name for s in o.material_slots if s.material]
    # Every retopo must be a DIFFERENT datablock from its original, or the pair is really one object.
    same = orig is not None and orig.data is o.data
    print(f"  {name:22s} polys={len(o.data.polygons):5d} tris={tris:6d} "
          f"uv={[l.name for l in o.data.uv_layers]} [{colls}]")
    print(f"    material: {mats}")
    print(f"    distinct mesh datablock from original: {not same}"
          f"   (original {orig.name if orig else 'ABSENT'}"
          f" tris={sum(max(0, len(p.vertices)-2) for p in orig.data.polygons) if orig else '-'})")

print()
print("=" * 92)
print("TEXTURES USED BY THE MERGED RETOPOS")
print("=" * 92)
seen = {}
for name in RETOPOS:
    o = bpy.data.objects.get(name)
    if o is None:
        continue
    for slot in o.material_slots:
        m = slot.material
        if m is None or not m.use_nodes:
            continue
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                seen.setdefault(n.image.name, {"packed": n.image.packed_file is not None,
                                               "path": n.image.filepath,
                                               "size": tuple(n.image.size),
                                               "users": set()})
                seen[n.image.name]["users"].add(name)

packed_n = sum(1 for v in seen.values() if v["packed"])
print(f"  {len(seen)} distinct image(s) referenced; {packed_n} packed, {len(seen)-packed_n} external")
for img, v in sorted(seen.items()):
    tag = "PACKED  " if v["packed"] else "EXTERNAL"
    exists = os.path.exists(bpy.path.abspath(v["path"])) if v["path"] else False
    print(f"  {tag} {img:34s} {v['size'][0]}x{v['size'][1]} exists={exists}")
    print(f"           {v['path']}")
    print(f"           used by: {sorted(v['users'])}")

print()
print("=" * 92)
print("TOTALS")
print("=" * 92)
print(f"  objects    : {len(bpy.data.objects)}")
print(f"  meshes     : {len([o for o in bpy.data.objects if o.type == 'MESH'])}")
print(f"  armatures  : {len([o for o in bpy.data.objects if o.type == 'ARMATURE'])}")
print(f"  collections: {sorted(c.name for c in bpy.data.collections)}")
if missing:
    print(f"  MISSING RETOPOS: {missing}")
    sys.exit(1)
print("  all 7 ranged retopos present")
