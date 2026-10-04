"""Is there an authored texture for the shirt anywhere in the blend?

The pipeline fell back to a generated 64x64 flat-colour placeholder. That is only correct if there is
genuinely no texture to use, so check the source file rather than assume.
"""

import bpy

WORK = r"A:\Zombera\artifacts\uma-export\uma_work.blend"
MESH_NAME = "Shirt_Fix"

bpy.ops.wm.open_mainfile(filepath=WORK)

print("images in the file: %d" % len(bpy.data.images))
for image in bpy.data.images:
    print("  '%s' size=%s source=%s filepath='%s' packed=%s"
          % (image.name, tuple(image.size), image.source, image.filepath, image.packed_file is not None))

print()
print("materials in the file: %d" % len(bpy.data.materials))
for material in bpy.data.materials:
    print("  '%s' use_nodes=%s" % (material.name, material.use_nodes))
    if not material.use_nodes:
        continue
    for node in material.node_tree.nodes:
        if node.type != "TEX_IMAGE":
            continue
        linked = "UNLINKED"
        for output in node.outputs:
            if output.is_linked:
                linked = output.links[0].to_node.type
        print("      TEX_IMAGE image=%s -> %s"
              % (node.image.name if node.image else "NONE", linked))

shirt = bpy.data.objects.get(MESH_NAME)
print()
if shirt is None:
    print("no %s in the file" % MESH_NAME)
else:
    print("%s: uv layers=%s  material slots=%d"
          % (MESH_NAME, [l.name for l in shirt.data.uv_layers], len(shirt.data.materials)))
    for slot in shirt.data.materials:
        print("  slot material: %s" % (slot.name if slot else "EMPTY"))

# The shirt's material is called Shirt_White, which is a strong hint about the INTENDED colour and makes the
# generated brick-red placeholder look like a wrong default rather than a neutral one. Read what it actually is.
print()
white = bpy.data.materials.get("Shirt_White")
if white is None or not white.use_nodes:
    print("Shirt_White has no node tree")
else:
    for node in white.node_tree.nodes:
        print("  node %s (%s)" % (node.name, node.type))
        if node.type == "BSDF_PRINCIPLED":
            for key in ("Base Color", "Metallic", "Roughness"):
                socket = node.inputs.get(key)
                if socket is not None:
                    value = socket.default_value
                    try:
                        print("      %-12s = %s" % (key, tuple(round(v, 4) for v in value)))
                    except TypeError:
                        print("      %-12s = %.4f" % (key, value))

print("DONE")
