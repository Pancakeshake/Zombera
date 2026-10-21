import bpy
obj = bpy.data.objects["Shirt_B"]
targets = ["sleeve_L_ring", "sleeve_R_ring"]
# clear everything, then leave both sleeve rings selected so Edit mode opens with them already picked
for v in obj.data.vertices:
    v.select = False
for e in obj.data.edges:
    e.select = False
for p in obj.data.polygons:
    p.select = False
picked = {}
for name in targets:
    vg = obj.vertex_groups.get(name)
    if vg is None:
        print("  missing group", name); continue
    idx = [v.index for v in obj.data.vertices if any(g.group == vg.index for g in v.groups)]
    for i in idx:
        obj.data.vertices[i].select = True
    picked[name] = len(idx)
    print("  selected %-18s %d verts" % (name, len(idx)))
for e in obj.data.edges:
    e.select = all(obj.data.vertices[i].select for i in e.vertices)
print("selected total:", sum(1 for v in obj.data.vertices if v.select))
bpy.context.view_layer.objects.active = obj
for o in bpy.context.selected_objects:
    o.select_set(False)
obj.select_set(True)
bpy.ops.wm.save_mainfile()
print("SAVED with sleeve rings preselected")
