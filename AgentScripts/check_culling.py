import bpy
for name in ("White_Shirt_baked", "Camo_Pants_baked", "Camo_Hat_baked", "Camo_boots_baked", "Backpack_baked"):
    m = bpy.data.materials.get(name)
    if m is None:
        print("MAT %-22s MISSING" % name)
        continue
    print("MAT %-22s use_backface_culling=%s  users=%d" % (name, m.use_backface_culling, m.users))