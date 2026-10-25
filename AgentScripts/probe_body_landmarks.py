import bpy
col = bpy.data.collections.get("BodyLandmarks")
print("BALLS", len(col.objects), sorted(o.name for o in col.objects))
print("BODY visible", not bpy.data.objects["UMA_Human_Male"].hide_viewport)
print("CLOTH visible", [o.name for o in bpy.data.objects if o.type=="MESH" and not o.hide_viewport and not o.name.startswith("B_")])
print("TEXT", [t.name for t in bpy.data.texts])
