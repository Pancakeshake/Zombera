"""Pre-flight for the quad remesh: how is the material wired, and will the remesher even run?

Read-only. Prints the material's node graph (so we know what a re-projected UV has to serve) and
checks whether the Quad Remesher licence is usable, since a licence failure aborts mid-operation.
"""
import bpy

obj = bpy.data.objects.get("Nurse")
mat = obj.data.materials[0] if obj else None

print("MATERIAL=%r use_nodes=%s" % (mat.name if mat else None, mat.use_nodes if mat else None))
if mat and mat.use_nodes:
    print("NODES:")
    for node in mat.node_tree.nodes:
        extra = ""
        if node.type == "TEX_IMAGE" and node.image:
            extra = " image=%r colorspace=%s" % (node.image.name, node.image.colorspace_settings.name)
        if node.type == "BSDF_PRINCIPLED":
            extra = " base=%s" % [l.name for l in node.inputs if l.is_linked]
        print("   %-22s type=%-16s%s" % (node.name, node.type, extra))
    print("LINKS:")
    for link in mat.node_tree.links:
        print("   %s.%s  ->  %s.%s"
              % (link.from_node.name, link.from_socket.name,
                 link.to_node.name, link.to_socket.name))

# Licence / initialisation state.
scn = bpy.context.scene
props = scn.qremesher
print("\nLICENCE / INIT:")
for attr in ("license_type", "license_status", "is_licensed", "version", "latest_ver"):
    if hasattr(props, attr):
        try:
            print("   %s = %r" % (attr, getattr(props, attr)))
        except Exception as exc:  # noqa: BLE001
            print("   %s <%s>" % (attr, type(exc).__name__))

# The operator's own description often states constraints.
op = bpy.ops.qremesher.remesh
print("\nREMESH DOC:")
print((op.__doc__ or "").strip()[:600])

print("\nSCENE:")
print("   objects=%d  selected=%s" % (len(bpy.data.objects),
                                      [o.name for o in bpy.context.selected_objects]))
print("   filepath=%r  is_dirty=%s" % (bpy.data.filepath, bpy.data.is_dirty))

print("\nDONE_PREFLIGHT")
