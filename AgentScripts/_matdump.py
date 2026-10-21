import bpy, json, sys
p = sys.argv[sys.argv.index("--")+1]
bpy.ops.wm.open_mainfile(filepath=p)
out = {}
for mat in bpy.data.materials:
    imgs = []
    if mat.use_nodes:
        for n in mat.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                imgs.append({"node": n.name, "image": n.image.name,
                             "size": list(n.image.size), "packed": bool(n.image.packed_file)})
    base = None
    if mat.use_nodes:
        pr = next((n for n in mat.node_tree.nodes if n.type=="BSDF_PRINCIPLED"), None)
        if pr:
            s = pr.inputs.get("Base Color")
            if s and not s.is_linked:
                base = [round(c,3) for c in s.default_value]
            rough = pr.inputs.get("Roughness")
            met = pr.inputs.get("Metallic")
    out[mat.name] = {"images": imgs, "base_color": base, "users": mat.users}
open(r"A:\Zombera\artifacts\uma-quad-body\all-materials.json","w").write(json.dumps(out, indent=1))
print("MAT_OK")
