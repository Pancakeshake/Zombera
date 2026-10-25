import bpy
print("FILE %s" % bpy.data.filepath)
coll = bpy.data.collections.get("Clothes Source")
print("CLOTHES_SOURCE %s" % ("missing" if coll is None else "%d objects" % len(coll.objects)))
if coll:
    for ob in sorted(coll.objects, key=lambda o: o.name):
        print("   %-28s %-8s verts=%s" % (ob.name, ob.type, len(ob.data.vertices) if ob.type == "MESH" else "-"))
print("GLOVE_ANYWHERE %s" % [o.name for o in bpy.data.objects if "love" in o.name or "Glove" in o.name])