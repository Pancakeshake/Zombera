"""Why would resizing ONE garment affect all of them?  Find out what is actually shared.

Checks, for every garment and its source:
  * does the object share its MESH datablock with anything else (linked duplicate)?
  * is the object's scale/transform its own, or inherited from a shared parent?
  * does it share MATERIALS (which cannot change geometry, but would change size if a texture drove
    a displace/bump, so it is worth ruling out)
  * any modifier that reads another object (armature, displace, shrinkwrap, mirror?)
  * does a shared mesh sit behind male AND female copies

Read-only.

Run:
  blender --background <master.blend> --python AgentScripts/probe_shared_data.py
"""

import bpy
from collections import defaultdict

GARMENTS = ("White_Shirt", "Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack")
SUFFIXES = ("_M", "_F")
COLLECTIONS = ("Clothes Source", "Weighted_Optimised_Clothes_Male",
               "Weighted_Optimised_Clothes_Female")

print("=" * 104)
print("OBJECTS OF INTEREST")
print("=" * 104)
names = []
for base in GARMENTS:
    names.append(base)
    for suffix in SUFFIXES:
        names.append(base + suffix)
names = [n for n in names if bpy.data.objects.get(n)]

rows = []
for name in names:
    obj = bpy.data.objects[name]
    mesh = obj.data
    mods = [(m.type, m.object.name if getattr(m, "object", None) else
             (m.offset_object.name if getattr(m, "offset_object", None) else "-"))
            for m in obj.modifiers]
    deps = [m[1] for m in mods if m[1] != "-"]
    print()
    print("  %-16s mesh=%-22s mesh.users=%-2d verts=%-5d"
          % (name, mesh.name, mesh.users, len(mesh.vertices)))
    print("      object.scale   = %s" % (tuple(round(v, 5) for v in obj.scale),))
    print("      matrix scale   = %s" % (tuple(round(v, 5) for v in obj.matrix_world.to_scale()),))
    print("      delta scale    = %s" % (tuple(round(v, 5) for v in obj.delta_scale),))
    print("      parent         = %s" % (obj.parent.name if obj.parent else "-"))
    print("      parent_inverse scale = %s"
          % (tuple(round(v, 5) for v in obj.matrix_parent_inverse.to_scale()),))
    print("      modifiers      = %s" % (mods,))
    print("      reads objects  = %s" % (deps if deps else "-"))
    print("      materials      = %s"
          % [s.material.name for s in obj.material_slots if s.material])
    print("      collections    = %s" % [c.name for c in obj.users_collection])
    rows.append((name, obj, mesh, deps))

# ------------------------------------------------------------------ shared meshes
print()
print("=" * 104)
print("SHARED MESH DATABLOCKS")
print("=" * 104)
by_mesh = defaultdict(list)
for name, obj, mesh, deps in rows:
    by_mesh[mesh.name].append(name)
shared = {k: v for k, v in by_mesh.items() if len(v) > 1}
if not shared:
    print("  none - every garment owns its own mesh datablock")
for mesh_name, owners in shared.items():
    print("  %-22s shared by %s" % (mesh_name, owners))

print()
print("  mesh.users counts (the datablock's own reference count):")
for name, obj, mesh, deps in rows:
    flag = "  <-- MORE THAN ONE USER" if mesh.users > 1 else ""
    print("    %-16s %-22s users=%d%s" % (name, mesh.name, mesh.users, flag))

# ------------------------------------------------------------------ shared materials
print()
print("=" * 104)
print("SHARED MATERIALS")
print("=" * 104)
by_mat = defaultdict(list)
for name, obj, mesh, deps in rows:
    for slot in obj.material_slots:
        if slot.material:
            by_mat[slot.material.name].append(name)
for mat, owners in sorted(by_mat.items()):
    print("  %-24s %d users: %s" % (mat, len(set(owners)), sorted(set(owners))))

# ------------------------------------------------------------------ inheritance
print()
print("=" * 104)
print("TRANSFORM INHERITANCE - what a scale on one object could possibly reach")
print("=" * 104)
parents = defaultdict(list)
for name, obj, mesh, deps in rows:
    parents[obj.parent.name if obj.parent else "(none)"].append(name)
for parent, children in sorted(parents.items()):
    pobj = bpy.data.objects.get(parent)
    pscale = tuple(round(v, 5) for v in pobj.matrix_world.to_scale()) if pobj else None
    print("  parent %-14s scale=%-22s children=%s" % (parent, pscale, children))

print()
print("  objects whose matrix_world is IDENTICAL to another's (a shared transform is not shareable,")
print("  but identical matrices are what a 'scale one, all move' report usually turns out to be):")
seen = defaultdict(list)
for name, obj, mesh, deps in rows:
    key = tuple(round(v, 6) for row in obj.matrix_world for v in row)
    seen[key].append(name)
for key, group in seen.items():
    if len(group) > 1:
        print("    identical matrix_world: %s" % group)

print()
print("DONE_PROBE_SHARED")
