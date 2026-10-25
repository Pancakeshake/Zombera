import bpy
print("OBJECTS", [(o.name, o.type, len(o.data.images) if o.type == "MESH" else None) for o in bpy.data.objects], flush=True)
for img in bpy.data.images:
    print("IMG %-46s size=%s users=%d fake=%s packed=%s" % (img.name, tuple(img.size), img.users, img.use_fake_user, img.packed_file is not None), flush=True)
