import bpy
for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    if obj.type == "MESH" and ("Armour" in obj.name or "armour" in obj.name):
        print("OBJ %-28s verts=%4d  users_collection=%s" % (obj.name, len(obj.data.vertices), [c.name for c in obj.users_collection]))
