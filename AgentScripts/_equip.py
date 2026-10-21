import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
EQUIP = ("Shirt_Shell","Pants_Shell")
STASH = ("Shirt_Fix","Shirt_Real","Camo_pants_Retopo","T-shirt")
for n in EQUIP:
    o = bpy.data.objects.get(n)
    if o:
        o.hide_set(False); o.hide_viewport = False; o.hide_render = False
for n in STASH:
    o = bpy.data.objects.get(n)
    if o:
        o.hide_set(True); o.hide_viewport = True; o.hide_render = True
r = {"equipped": [], "stashed": [], "objects": len(bpy.data.objects)}
for n in EQUIP:
    o = bpy.data.objects.get(n)
    if o:
        r["equipped"].append({"name": o.name, "verts": len(o.data.vertices),
                              "mats": [m.name if m else None for m in o.data.materials],
                              "parent": o.parent.name if o.parent else None,
                              "mods": [(m.type, m.object.name if getattr(m,"object",None) else None) for m in o.modifiers],
                              "visible": (not o.hide_viewport) and (not o.hide_get())})
for n in STASH:
    r["stashed"].append(n if bpy.data.objects.get(n) else n + " (absent)")
json.dump(r, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
bpy.ops.wm.save_as_mainfile(filepath=p, compress=True)
print("EQUIP_OK")
