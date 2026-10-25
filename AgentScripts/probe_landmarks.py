import bpy
col = bpy.data.collections.get("Landmarks")
print("COLLECTION", col.name if col else None, "objects", len(col.objects) if col else 0)
print("S", sorted(o.name for o in col.objects if o.name.startswith("S_")))
print("B", sorted(o.name for o in col.objects if o.name.startswith("B_")))
o = col.objects[0]
print("SAMPLE", o.name, o.type, o.empty_display_type, o.show_in_front, o.get("pair"))
print("TEXT", [t.name for t in bpy.data.texts])
