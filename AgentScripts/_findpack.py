import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
rows = []
for o in bpy.data.objects:
    if o.type != "MESH": continue
    nm = o.name.lower()
    if any(k in nm for k in ("pack","bag","strap")) or o.parent is None:
        if o.hide_viewport:
            o.hide_viewport = False; bpy.context.view_layer.update()
        pts = [o.matrix_world @ v.co for v in o.data.vertices]
        rows.append({"name": o.name, "verts": len(o.data.vertices),
                     "parent": o.parent.name if o.parent else None,
                     "parent_type": o.parent_type,
                     "groups": len(o.vertex_groups),
                     "mats": [s.material.name if s.material else None for s in o.material_slots],
                     "mods": [m.type for m in o.modifiers],
                     "bbox": [[round(min(q[i] for q in pts),4) for i in range(3)],
                              [round(max(q[i] for q in pts),4) for i in range(3)]]})
json.dump(rows, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("FIND_OK")
