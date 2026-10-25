import bpy
for name in ("Swat Gloves_M", "Swat Gloves_F"):
    o = bpy.data.objects.get(name)
    if o is None:
        continue
    print("OBJ %s verts=%d uvs=%s mats=%s" % (o.name, len(o.data.vertices), [l.name for l in o.data.uv_layers], [m.name if m else None for m in o.data.materials]), flush=True)
    for m in o.data.materials:
        if m is None or not m.use_nodes:
            continue
        print("  MAT %s nodes=%s" % (m.name, [(n.type, n.name) for n in m.node_tree.nodes]), flush=True)
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE":
                img = n.image
                print("    TEX %-40s image=%s size=%s colorspace=%s"
                      % (n.name, img.name if img else None,
                         tuple(img.size) if img else None,
                         img.colorspace_settings.name if img else None), flush=True)
