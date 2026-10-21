import bpy, sys, json
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {"materials": {}, "meshes": {}}
for mn in ("Camo_pants_baked","Shirt_White"):
    m = bpy.data.materials.get(mn)
    if not m: continue
    r = {"use_nodes": m.use_nodes, "nodes": []}
    if m.use_nodes:
        for n in m.node_tree.nodes:
            e = {"name": n.name, "type": n.type}
            if n.type == "TEX_IMAGE":
                e["image"] = n.image.name if n.image else None
                e["size"] = list(n.image.size) if n.image else None
                e["inputs"] = {s.name: (s.links[0].from_node.name if s.is_linked else None)
                               for s in n.inputs if s.name in ("Vector","Color","Fac")}
            if n.type in ("UVMAP","TEX_COORD"):
                e["uv_map"] = getattr(n, "uv_map", None)
            r["nodes"].append(e)
    out["materials"][mn] = r
for objn in ("Camo_pants_Retopo","Pants_Shell","Shirt_Shell","Shirt_Fix"):
    o = bpy.data.objects.get(objn)
    if o:
        out["meshes"][objn] = {"uv_layers": [uv.name for uv in o.data.uv_layers],
                               "verts": len(o.data.vertices),
                               "mats": [s.material.name if s.material else None for s in o.material_slots]}
json.dump(out, open(sys.argv[sys.argv.index("--")+2],"w"), indent=1)
print("MAT_OK")
