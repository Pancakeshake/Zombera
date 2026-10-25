"""Dump everything that decides the helmet's appearance: objects, UV layout size, material, images.

    blender -b <blend> --python AgentScripts/helmet/inspect_helmet_state.py

Written after `apply_baked_texture.py` reported success on two different bakes and BOTH results rendered
with the original 1024 texture set. The report it printed ("APPLIED ... uv 'UVMap_baked' material
'Swat Helmet_baked'") was true and useless: the UV layer can be created and filled while the material it
names is the pre-existing local one. Print the images, their sizes and the UV area, or "applied" proves
nothing.
"""

import sys

import bpy

for obj in sorted(bpy.data.objects, key=lambda o: o.name):
    if not obj.name.startswith("Swat Helmet"):
        continue
    mesh = obj.data
    uvs = [(uv.name, len(uv.data)) for uv in mesh.uv_layers]
    area = 0.0
    if mesh.uv_layers.active is not None:
        uv = mesh.uv_layers.active
        for poly in mesh.polygons:
            pts = [uv.data[li].uv for li in poly.loop_indices]
            a = 0.0
            for i in range(len(pts)):
                x0, y0 = pts[i]
                x1, y1 = pts[(i + 1) % len(pts)]
                a += x0 * y1 - x1 * y0
            area += abs(a) * 0.5
    slots = []
    for slot in obj.material_slots:
        mat = slot.material
        if mat is None:
            slots.append(None)
            continue
        imgs = []
        if mat.use_nodes:
            for node in mat.node_tree.nodes:
                if node.type == "TEX_IMAGE" and node.image:
                    imgs.append((node.image.name, tuple(node.image.size)))
        slots.append((mat.name, imgs))
    print("STATE %-18s parent=%-12s verts %4d uv=%s uv_area=%.4f mat=%s"
          % (obj.name, obj.parent.name if obj.parent else "-", len(mesh.vertices), uvs, area, slots))

print("--- materials named 'Swat Helmet*' in file ---")
for mat in sorted(bpy.data.materials, key=lambda m: m.name):
    if not mat.name.startswith("Swat Helmet"):
        continue
    imgs = [(n.image.name, tuple(n.image.size)) for n in mat.node_tree.nodes
            if getattr(n, "image", None)] if mat.use_nodes else []
    print("MAT %-28s users=%d imgs=%s" % (mat.name, mat.users, imgs))
print("--- images named 'Swat Helmet*' ---")
for img in sorted(bpy.data.images, key=lambda i: i.name):
    if img.name.startswith("Swat Helmet"):
        print("IMG %-34s size=%s packed=%s path=%r"
              % (img.name, tuple(img.size), bool(img.packed_file), img.filepath))
print("DONE_STATE")
