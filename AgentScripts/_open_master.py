import bpy
# Cosmetic setup only: switch the 3D viewports to Material Preview so the camo texture is
# actually visible, and select the character. Wrapped so a failure cannot stop the file opening.
try:
    for scr in bpy.data.screens:
        for area in scr.areas:
            if area.type == "VIEW_3D":
                for space in area.spaces:
                    if space.type == "VIEW_3D":
                        space.shading.type = "MATERIAL"
                        space.overlay.show_overlays = True
    print("VIEWPORT set to Material Preview on %d screen(s)" % len(bpy.data.screens))
except Exception as exc:
    print("viewport setup skipped: %s" % exc)

for n in ("Shirt_Shell", "Pants_Shell", "UMA_Human_Male"):
    o = bpy.data.objects.get(n)
    if o:
        o.hide_set(False)
        o.hide_viewport = False
print("READY")
