import bpy
for name in ("Swat Armour", "Swat Armour_M"):
    obj = bpy.data.objects.get(name)
    if obj is not None:
        obj.name = "OLD_" + name.replace(" ", "_")
        obj.hide_render = True
        obj.hide_viewport = True
src = bpy.data.objects.get("Swat Armour_Rebuild")
src.name = "Swat Armour"
src.data.name = "Swat Armour"
print("RENAMED %s verts=%d" % (src.name, len(src.data.vertices)))
bpy.ops.wm.save_mainfile()
