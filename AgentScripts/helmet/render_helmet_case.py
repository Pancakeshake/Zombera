"""Fast head-framed workbench renders of the helmet case (no master scene, no UMA materials).

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/render_helmet_case.py -- \
        --tag M --out clothes-fit/helmet/views

The camera is built from the BODY's own head frame (eye line + head-up), not world axes: the male rig
sits rotated ~90 deg about the vertical relative to the female, so a world-axis camera would photograph
his ear in the "front" view. Workbench is deliberate: a flat material split makes a 2 mm intersection
visible, while a Principled render hides it in shading. Four views: front, side, three-quarter, back.
"""

import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
out_dir = r"A:\Zombera\clothes-fit\helmet\views"
i = 0
while i < len(args):
    if args[i] == "--tag":
        tag = args[i + 1]
        i += 2
    elif args[i] == "--out":
        out_dir = args[i + 1]
        i += 2
    else:
        i += 1

BODY = "UMA_Human_Male" if tag == "M" else "UMA_Human_Female"
HELMET = "Swat Helmet_%s" % tag
RIG = "Hips" if tag == "M" else "Hips_Female"
os.makedirs(out_dir, exist_ok=True)

body = bpy.data.objects[BODY]
helmet = bpy.data.objects[HELMET]
rig = bpy.data.objects[RIG]
scene = bpy.context.scene


def paint(mesh_obj, rgba, name):
    mesh = mesh_obj.data
    mesh.materials.clear()
    material = bpy.data.materials.new(name)
    material.diffuse_color = rgba
    material.use_nodes = False
    mesh.materials.append(material)
    for poly in mesh.polygons:
        poly.material_index = 0


paint(body, (0.86, 0.24, 0.56, 1.0), "Body_Pink")
paint(helmet, (0.035, 0.04, 0.05, 1.0), "Helmet_Dark")

# Rest pose and the body's own head frame.
for pose_bone in rig.pose.bones:
    pose_bone.matrix_basis.identity()
bpy.context.view_layer.update()
mw = rig.matrix_world
bones = rig.data.bones
head_h = mw @ bones["Head"].head_local
head_t = mw @ bones["Head"].tail_local
eye_l = mw @ bones["LeftEye"].head_local
eye_r = mw @ bones["RightEye"].head_local
up = (head_t - head_h).normalized()
right = (eye_l - eye_r).normalized()
forward = up.cross(right).normalized()
if forward.y > 0.0:
    forward = -forward
centre = head_h + up * 0.10

for obj in list(bpy.data.objects):
    if obj.type in {"LIGHT", "CAMERA"}:
        bpy.data.objects.remove(obj, do_unlink=True)

cam_data = bpy.data.cameras.new("CaseCam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = 0.58
cam = bpy.data.objects.new("CaseCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = 900
scene.render.resolution_y = 900
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.display.render_aa = "16"
shading = scene.display.shading
shading.light = "STUDIO"
shading.color_type = "MATERIAL"
shading.show_shadows = True
shading.shadow_intensity = 0.35
shading.show_cavity = True
shading.cavity_type = "BOTH"
shading.curvature_ridge_factor = 1.5
shading.curvature_valley_factor = 1.0
shading.background_type = "VIEWPORT"
shading.background_color = (0.16, 0.17, 0.18)

views = {
    "front": forward,
    "side": right,
    "three_quarter": (forward + right).normalized(),
    "back": -forward,
}
for name, direction in views.items():
    cam.location = centre + direction * 2.0 + up * 0.02
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(out_dir, "%s-%s.png" % (tag, name))
    bpy.ops.render.render(write_still=True)
    print("RENDER %s" % scene.render.filepath)
