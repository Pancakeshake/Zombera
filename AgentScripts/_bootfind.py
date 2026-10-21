import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {"objects": [], "materials": [], "collections": sorted(c.name for c in bpy.data.collections)}
K = ("boot","shoe","foot","leg","sock")
for o in bpy.data.objects:
    if o.type != "MESH": continue
    if any(k in o.name.lower() for k in K) or len(o.vertex_groups) > 20:
        out["objects"].append({"name": o.name, "verts": len(o.data.vertices),
                               "parent": o.parent.name if o.parent else None,
                               "groups": len(o.vertex_groups),
                               "mats": [s.material.name if s.material else None for s in o.material_slots]})
for m in bpy.data.materials:
    nm = m.name.lower()
    if any(k in nm for k in K):
        out["materials"].append(m.name)
out["all_material_count"] = len(bpy.data.materials)
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("BOOT_OK")
