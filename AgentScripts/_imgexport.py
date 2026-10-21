import bpy, os, sys, json
blend = sys.argv[sys.argv.index("--")+1]
out = sys.argv[sys.argv.index("--")+2]
bpy.ops.wm.open_mainfile(filepath=blend)
os.makedirs(out, exist_ok=True)
info = {}
mat = bpy.data.materials.get("Material_0.003")
pr = next((n for n in mat.node_tree.nodes if n.type=="BSDF_PRINCIPLED"), None)
for s in pr.inputs:
    if s.is_linked:
        n = s.links[0].from_node
        info.setdefault("linked_inputs", {})[s.name] = {
            "node": n.name, "type": n.type,
            "image": n.image.name if n.type=="TEX_IMAGE" and n.image else None}
info["images"] = []
for img in bpy.data.images:
    if img.size[0] == 0:
        continue
    p = os.path.join(out, img.name.replace(".", "_") + ".png")
    img.filepath_raw = p
    img.file_format = "PNG"
    try:
        img.save()
        info["images"].append({"name": img.name, "size": list(img.size)})
    except Exception as e:
        info["images"].append({"name": img.name, "error": str(e)})
open(os.path.join(out, "images.json"), "w").write(json.dumps(info, indent=1))
print("IMG_OK")
