"""Preview: baked FBX + atlas + 1.8 m figure, same EEVEE setup as pass-through."""
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import pass_through  # noqa: E402

argv = sys.argv[sys.argv.index("--") + 1:]
fbx, texdir, out = argv[0], argv[1], argv[2]
size = int(argv[3]) if len(argv) > 3 else 512
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=fbx)
meshes = [o for o in bpy.data.objects if o.type == 'MESH']
# one material with the baked maps
mat = bpy.data.materials.new("preview_baked")
mat.use_nodes = True
nt = mat.node_tree
p = next(n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED')
uv = nt.nodes.new('ShaderNodeUVMap')
uv.uv_map = 'UVMap'
for key, cs in (("BaseColor", 'sRGB'), ("Normal", 'Non-Color'),
                ("MetallicSmoothness", 'Non-Color')):
    import glob
    hits = glob.glob(os.path.join(texdir, "T_*_%s.png" % key))
    if not hits:
        continue
    img = bpy.data.images.load(hits[0], check_existing=False)
    img.colorspace_settings.name = cs
    n = nt.nodes.new('ShaderNodeTexImage')
    n.image = img
    nt.links.new(uv.outputs["UV"], n.inputs["Vector"])
    if key == "BaseColor":
        nt.links.new(n.outputs["Color"], p.inputs["Base Color"])
    elif key == "Normal":
        nm = nt.nodes.new('ShaderNodeNormalMap')
        nt.links.new(n.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], p.inputs["Normal"])
for ob in meshes:
    ob.data.materials.clear()
    ob.data.materials.append(mat)
# join for a single framed prop
bpy.ops.object.select_all(action='DESELECT')
for ob in meshes:
    ob.select_set(True)
bpy.context.view_layer.objects.active = meshes[0]
if len(meshes) > 1:
    bpy.ops.object.join()
ob = bpy.context.active_object
pts = [ob.matrix_world @ Vector(c) for c in ob.bound_box]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
pass_through.render_preview(ob, (lo, hi), out, size)
