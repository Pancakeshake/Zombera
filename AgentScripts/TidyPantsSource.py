import bpy
src = bpy.data.objects["Camo_Pants"]
for name in ("Camo_Pants_WORK",):
    ob = bpy.data.objects.get(name)
    if ob is not None:
        ob.data = src.data.copy()          # carry the marked seams onto the working object too
        ob.data.name = "Camo_Pants_WORK"
print("Camo_Pants seams      :", sum(1 for e in bpy.data.objects["Camo_Pants"].data.edges if e.use_seam))
w = bpy.data.objects.get("Camo_Pants_WORK")
if w is not None:
    print("Camo_Pants_WORK seams :", sum(1 for e in w.data.edges if e.use_seam))
bpy.ops.wm.save_mainfile()
print("SAVED", bpy.data.filepath)
