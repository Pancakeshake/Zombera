import bpy
seen = set()
for ob in bpy.data.objects:
    if ob.type != "MESH" or "Pants" not in ob.name:
        continue
    for slot in ob.material_slots:
        m = slot.material
        if m is None or m.name in seen:
            continue
        seen.add(m.name)
        print("MATERIAL", m.name, "use_nodes", m.use_nodes)
        if not m.use_nodes or m.node_tree is None:
            continue
        for n in m.node_tree.nodes:
            print("   node", n.type, n.name, getattr(n, "image", None) and n.image.name or "")
        for l in m.node_tree.links:
            print("   link", l.from_node.name, l.from_socket.name, "->", l.to_node.name, l.to_socket.name)
print("PROBE_DONE")
