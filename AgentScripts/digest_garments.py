"""Quick vertex-count digest of every garment, so two .blend files can be compared.

Run on each file, then diff the lines. Read-only.
"""

import bpy

NAMES = []
for base in ("White_Shirt", "Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack"):
    NAMES.append(base)
    NAMES.extend([base + "_M", base + "_F"])

print("DIGEST %s" % bpy.data.filepath)
for name in NAMES:
    obj = bpy.data.objects.get(name)
    if obj is None:
        print("  %-16s MISSING" % name)
        continue
    mx = max((abs(v) for v in obj.matrix_world.to_scale()), default=0)
    print("  %-16s verts=%-6d polys=%-6d objscale=%.5f matscale=%.5f"
          % (name, len(obj.data.vertices), len(obj.data.polygons),
             max(obj.scale), mx))
print("DIGEST_DONE")
