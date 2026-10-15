import bpy
for name in ("Nurse", "Nurse_source"):
    o = bpy.data.objects.get(name)
    if not o:
        print("%s MISSING" % name); continue
    print("=== %s verts=%d polys=%d ===" % (name, len(o.data.vertices), len(o.data.polygons)))
    print("   uv=%s" % [uv.name for uv in o.data.uv_layers])
    print("   mats=%s" % [m.name if m else None for m in o.data.materials])
    for m in o.data.materials:
        if m and m.use_nodes:
            for n in m.node_tree.nodes:
                if n.type == "TEX_IMAGE" and n.image:
                    img = n.image
                    print("   TEX %-18s image=%-16s size=%s packed=%s cs=%s"
                          % (n.name, img.name, tuple(img.size), bool(img.packed_file),
                             img.colorspace_settings.name))
            print("   LINKS:", [(l.from_node.name + "." + l.from_socket.name,
                                 l.to_node.name + "." + l.to_socket.name)
                                for l in m.node_tree.links])
s = bpy.data.objects.get("Nurse_source")
if s and s.data.uv_layers:
    uv = s.data.uv_layers[0]
    us = [d.uv[0] for d in uv.data]; vs = [d.uv[1] for d in uv.data]
    print("SOURCE UV range u=[%.3f..%.3f] v=[%.3f..%.3f] loops=%d"
          % (min(us), max(us), min(vs), max(vs), len(uv.data)))
