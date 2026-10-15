"""Inspect what Quad Remesher can and cannot preserve, in the LIVE session.

Reports:
  * the Nurse's UV layers, materials and image textures (what we would be trying to keep)
  * every property on scene.qremesher, so the real option set comes from the addon rather than a guess
  * whether the addon's remesh operator is registered and what its poll requires

Read-only.
"""
import bpy

obj = bpy.data.objects.get("Nurse")
print("TARGET=%r" % (obj.name if obj else None))
if obj:
    print("VERTS=%d POLYS=%d" % (len(obj.data.vertices), len(obj.data.polygons)))
    print("UV_LAYERS=%s" % [uv.name for uv in obj.data.uv_layers])
    for uv in obj.data.uv_layers:
        print("   UV %r loops=%d active_render=%s" % (uv.name, len(uv.data), uv.active_render))
    print("MATERIAL_SLOTS=%d" % len(obj.data.materials))
    for i, mat in enumerate(obj.data.materials):
        print("   SLOT %d %r" % (i, mat.name if mat else None))
        if mat and mat.use_nodes:
            for node in mat.node_tree.nodes:
                if node.type == "TEX_IMAGE":
                    img = node.image
                    print("      TEX_IMAGE node=%r image=%r size=%s packed=%s filepath=%r"
                          % (node.name, img.name if img else None,
                             tuple(img.size) if img else None,
                             bool(img.packed_file) if img else None,
                             img.filepath if img else None))
    print("VERTEX_COLORS=%s" % [c.name for c in obj.data.color_attributes])

# The addon's real option set.
scn = bpy.context.scene
props = scn.qremesher
print("\nQREMESHER PROPERTIES:")
for p in props.bl_rna.properties:
    if p.identifier == "rna_type":
        continue
    try:
        val = getattr(props, p.identifier)
    except Exception as exc:  # noqa: BLE001
        val = "<%s>" % type(exc).__name__
    if hasattr(val, "__len__") and not isinstance(val, str):
        try:
            val = "%s (len %d)" % (type(val).__name__, len(val))
        except Exception:
            pass
    print("   %-34s %-10s = %r" % (p.identifier, p.type, val))

# Registered quad remesher operators.
print("\nQR OPERATORS:")
for name in dir(bpy.ops.qremesher):
    if name.startswith("_"):
        continue
    op = getattr(bpy.ops.qremesher, name)
    doc = (op.__doc__ or "").strip().split("\n")[0]
    print("   qremesher.%-24s %s" % (name, doc))

print("\nDONE_QR_INSPECT")
