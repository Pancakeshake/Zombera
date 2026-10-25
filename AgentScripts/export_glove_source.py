r"""Extract the retopo'd + UV'd glove SOURCE, before any placement, into its own blend.

  blender -b clothes-fit\build74.blend --python AgentScripts\export_glove_source.py -- \
      --out clothes-fit\gloves\glove-source-unplaced.blend

The object is `Clothes Source / Swat Gloves`, which is the mesh the fit reads. It is written with an identity
transform and the transform baked into the vertices, so what you see is the mesh space the pipeline starts from.
"""
import os
import sys

import bmesh
import bpy
from mathutils import Matrix

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat Gloves")
OUT = bpy.path.abspath(opt("--out", "clothes-fit/gloves/glove-source-unplaced.blend"))


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
ob = bpy.data.objects.get(NAME)
if ob is None:
    raise SystemExit("no %r in %s" % (NAME, bpy.data.filepath))
ob.hide_set(False)
ob.hide_viewport = False
bpy.context.view_layer.update()

world = ob.matrix_world.copy()
keep = {ob.name}
parent = ob.parent
while parent is not None:
    keep.add(parent.name)
    parent = parent.parent

for other in list(bpy.data.objects):
    if other.name not in keep:
        bpy.data.objects.remove(other, do_unlink=True)
bpy.context.view_layer.update()

ob.parent = None
ob.data.transform(world)
ob.matrix_world = Matrix.Identity(4)
ob.modifiers.clear()
if ob.animation_data:
    ob.animation_data_clear()
bpy.context.view_layer.update()

bm = bmesh.new()
bm.from_mesh(ob.data)
quads = sum(1 for f in bm.faces if len(f.verts) == 4)
tris = sum(1 for f in bm.faces if len(f.verts) == 3)
boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
bm.free()
pts = [ob.matrix_world @ v.co for v in ob.data.vertices]
size = (max(p.x for p in pts) - min(p.x for p in pts),
        max(p.y for p in pts) - min(p.y for p in pts),
        max(p.z for p in pts) - min(p.z for p in pts))
print("SRC|%s|verts=%d faces=%d quads=%d tris=%d boundary=%d|uv=%s|materials=%s|size=%.3f x %.3f x %.3f"
      % (ob.name, len(ob.data.vertices), len(ob.data.polygons), quads, tris, boundary,
         [uv.name for uv in ob.data.uv_layers], [m.name if m else None for m in ob.data.materials],
         size[0], size[1], size[2]))

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.world.color = (0.15, 0.15, 0.16)
scene.render.resolution_x = 1200
scene.render.resolution_y = 900
cam_data = bpy.data.cameras.new("Cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = max(size) * 1.25
cam = bpy.data.objects.new("Cam", cam_data)
scene.collection.objects.link(cam)
cam.location = (0.0, -1.0, 0.0)
cam.rotation_euler = (1.5708, 0.0, 0.0)
scene.camera = cam
scene.render.filepath = OUT.replace(".blend", "-preview.png")
bpy.ops.render.render(write_still=True)

os.makedirs(os.path.dirname(OUT) or ".", exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("SRC|saved|%s" % OUT)
print("SRC_END")
