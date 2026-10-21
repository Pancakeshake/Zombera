import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
out = sys.argv[sys.argv.index("--")+2]
bpy.ops.wm.open_mainfile(filepath=p)
meshes = []
for o in bpy.data.objects:
    if o.type != "MESH": continue
    names = {g.name for g in o.vertex_groups}
    if len(names) > 20 or "shirt" in o.name.lower():
        meshes.append({"name": o.name, "verts": len(o.data.vertices), "groups": len(names),
                       "parent": o.parent.name if o.parent else None,
                       "mods": [m.type for m in o.modifiers],
                       "mats": [s.material.name if s.material else None for s in o.material_slots],
                       "LeftArmAdjust": "LeftArmAdjust" in names,
                       "LeftHand": "LeftHand" in names})
json.dump({"meshes": meshes, "total": len(bpy.data.objects),
           "collections": sorted(c.name for c in bpy.data.collections)},
          open(out,"w"), indent=1)
print("OK")
