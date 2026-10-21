"""Identify the ranged weapons in Weapons.blend by dimensions and world position.

The blend's object names and the Unity folder names disagree (the blend's `Pistol` has no Unity
counterpart, while Unity has a `Glock` the blend does not name). Dimensions settle it: three
different pistols would have three different bounding boxes, and two names for the same mesh share one.

Read-only. Run:
  blender --background D:\\Downloads\\Weapons.blend --python <this>
"""

import bpy

TARGETS = ["Uzi", "LMG", "Revolver", "Pistol", "Shotgun", "M14", "50_Cal_Sniper_Rifle",
           "Crossbow", "RPG"]

print("=" * 92)
print("RANGED WEAPONS: transform + dimensions + material/image identity")
print("=" * 92)

for name in TARGETS:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print(f"  {name:24s} MISSING")
        continue
    loc, rot, scale = obj.matrix_world.decompose()
    dims = obj.dimensions
    mats = [s.material for s in obj.material_slots if s.material]
    imgs = []
    for m in mats:
        if m.use_nodes:
            for n in m.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image:
                    imgs.append(f"{n.image.name}({n.image.size[0]}x{n.image.size[1]})")
    print(f"\n  {name}")
    print(f"    mindim/order : {sorted(round(d, 4) for d in dims)}")
    print(f"    dimensions   : ({dims.x:.4f}, {dims.y:.4f}, {dims.z:.4f})")
    print(f"    world loc    : ({loc.x:.4f}, {loc.y:.4f}, {loc.z:.4f})")
    print(f"    scale        : ({scale.x:.4f}, {scale.y:.4f}, {scale.z:.4f})")
    print(f"    polys/tris   : {len(obj.data.polygons)} / "
          f"{sum(max(0, len(p.vertices) - 2) for p in obj.data.polygons)}")
    print(f"    materials    : {[m.name for m in mats]}")
    print(f"    images       : {len(imgs)} -> {imgs[:6]}")

print()
print("=" * 92)
print("SHAPE SIGNATURE - a coarse fingerprint that catches 'two names, one mesh'")
print("=" * 92)
# Rounded sorted dimensions make a stable key: identical meshes share it, different ones do not.
groups = {}
for name in TARGETS:
    obj = bpy.data.objects.get(name)
    if obj is None:
        continue
    dims = tuple(sorted(round(d, 2) for d in obj.dimensions))
    groups.setdefault(dims, []).append((name, len(obj.data.polygons)))

for dims, members in sorted(groups.items(), key=lambda kv: -len(kv[1])):
    names = ", ".join(f"{n}[{p}p]" for n, p in members)
    flag = "  <-- same bounding box" if len(members) > 1 else ""
    print(f"  {str(dims):34s} {names}{flag}")
