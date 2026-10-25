r"""A workspace blend: both UMA characters, their rigs, and the retopo'd + UV'd glove source BEFORE placement.

  blender -b clothes-fit\build74.blend --python AgentScripts\make_glove_workspace.py -- \
      --out clothes-fit\gloves\glove-workspace.blend

The glove object is the one the fit reads (`Clothes Source / Swat Gloves`), given an identity transform and parked
beside the characters so it is not buried in them. Every kept object gets its world matrix restored after the
purge - deleting objects re-evaluates the parent chain and moved the glove 174 mm in an earlier scene.
"""
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


OUT = bpy.path.abspath(opt("--out", "clothes-fit/gloves/glove-workspace.blend"))
GLOVE = "Swat Gloves"
BODIES = ("UMA_Human_Male", "UMA_Human_Female")
PARK = Vector((3.0, 0.0, 0.36))


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
for name in (GLOVE,) + BODIES:
    if bpy.data.objects.get(name) is None:
        raise SystemExit("no %r in %s" % (name, bpy.data.filepath))
for ob in bpy.data.objects:
    ob.hide_set(False)
    ob.hide_viewport = False
bpy.context.view_layer.update()

# everything reachable from the bodies and the glove, plus their parent chains - ANCESTORS ONLY. Walking the
# children as well dragged in every fitted garment in the build, because `Hips` is the parent of all of them.
keep = {GLOVE}
for name in BODIES:
    keep.add(name)
    parent = bpy.data.objects[name].parent
    while parent is not None:
        keep.add(parent.name)
        parent = parent.parent
glove_parent = bpy.data.objects[GLOVE].parent
while glove_parent is not None:
    keep.add(glove_parent.name)
    glove_parent = glove_parent.parent

saved = {name: bpy.data.objects[name].matrix_world.copy() for name in keep if bpy.data.objects.get(name)}
for ob in list(bpy.data.objects):
    if ob.name not in keep:
        bpy.data.objects.remove(ob, do_unlink=True)
bpy.context.view_layer.update()
for name, matrix in saved.items():
    ob = bpy.data.objects.get(name)
    if ob is not None:
        ob.matrix_world = matrix
bpy.context.view_layer.update()
for name in saved:
    ob = bpy.data.objects.get(name)
    if ob is not None:
        drift = (ob.matrix_world.translation - saved[name].translation).length
        if drift > 1e-6:
            print("WS|drift|%s|%.6f" % (name, drift))

# the glove: identity transform, parked beside the characters
glove = bpy.data.objects[GLOVE]
world = glove.matrix_world.copy()
glove.parent = None
glove.data.transform(world)
glove.matrix_world = Matrix.Translation(PARK)
bpy.context.view_layer.update()
glove.modifiers.clear()
bpy.context.view_layer.update()

pts = [glove.matrix_world @ v.co for v in glove.data.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
print("WS|glove|verts=%d faces=%d|uv=%s|bbox=(%.3f,%.3f,%.3f)..(%.3f,%.3f,%.3f)"
      % (len(glove.data.vertices), len(glove.data.polygons), [u.name for u in glove.data.uv_layers],
         lo.x, lo.y, lo.z, hi.x, hi.y, hi.z))

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "OBJECT"
scene.display.shading.show_object_outline = True
scene.world.color = (0.15, 0.15, 0.16)
bpy.data.objects["UMA_Human_Male"].color = (0.62, 0.58, 0.55, 1.0)
bpy.data.objects["UMA_Human_Female"].color = (0.72, 0.55, 0.55, 1.0)
glove.color = (0.10, 0.10, 0.12, 1.0)

cam_data = bpy.data.cameras.new("Cam_Chars")
cam_data.type = "ORTHO"
cam_data.ortho_scale = 4.4
cam = bpy.data.objects.new("Cam_Chars", cam_data)
scene.collection.objects.link(cam)
cam.location = (1.4, -6.0, 1.0)
cam.rotation_euler = (1.5708, 0.0, 0.0)
scene.camera = cam

glove_data = bpy.data.cameras.new("Cam_Glove")
glove_data.type = "ORTHO"
glove_data.ortho_scale = 1.2
glove_cam = bpy.data.objects.new("Cam_Glove", glove_data)
scene.collection.objects.link(glove_cam)
glove_cam.location = (PARK.x, PARK.y - 1.5, PARK.z)
glove_cam.rotation_euler = (1.5708, 0.0, 0.0)

scene.render.resolution_x = 1400
scene.render.resolution_y = 900
scene.render.filepath = OUT.replace(".blend", "-preview.png")
bpy.ops.render.render(write_still=True)

os.makedirs(os.path.dirname(OUT) or ".", exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
print("WS|saved|%s" % OUT)
print("WS|objects|%s" % ", ".join(sorted(o.name for o in bpy.data.objects)))
print("WS_END")
