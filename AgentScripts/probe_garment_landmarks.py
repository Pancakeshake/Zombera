import bpy
g = bpy.data.collections.get("GarmentLandmarks")
b = bpy.data.collections.get("BodyLandmarks")
print("S", len(g.objects), sorted(o.name for o in g.objects))
print("B", len(b.objects))
print("SHIRT visible", not bpy.data.objects["Swat Armour_M"].hide_viewport)
