"""Head-framed texture probes for the fitted helmet: lit, albedo-only, flat, and UV checker.

    blender -b clothes-fit/helmet/case-tex-build62.blend --python AgentScripts/helmet/render_helmet_tex.py -- \
        --tag M --out clothes-fit/helmet/tex

WHY. "Dark patches" can be three different things and they need different fixes:
  lit     - the actual material under studio light (what the user sees)
  albedo  - emission of the basecolor only: if a patch is here it is the texture/UV, not lighting
  flat    - untextured grey: if a patch is here it is geometry/normals
  uv      - checker in UV space: reveals seams, stretching and island orientation
"""

import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
out_dir = r"A:\Zombera\clothes-fit\helmet\tex"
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


def simple(name, rgba):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = rgba
    bsdf.inputs["Roughness"].default_value = 0.55
    return mat


def emission_from(image=None, checker=False):
    mat = bpy.data.materials.new("ProbeEmission")
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    for node in list(nodes):
        nodes.remove(node)
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = 1.0
    links.new(emit.outputs["Emission"], out.inputs["Surface"])
    if image is not None:
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = image
        tex.interpolation = "Closest"
        tex.extension = "EXTEND"
        links.new(tex.outputs["Color"], emit.inputs["Color"])
    elif checker:
        tex = nodes.new("ShaderNodeTexChecker")
        tex.inputs["Color1"].default_value = (0.02, 0.02, 0.02, 1.0)
        tex.inputs["Color2"].default_value = (0.85, 0.85, 0.85, 1.0)
        tex.inputs["Scale"].default_value = 40.0
        links.new(tex.outputs["Color"], emit.inputs["Color"])
    else:
        emit.inputs["Color"].default_value = (0.5, 0.5, 0.5, 1.0)
    return mat


# Body: flat pink, no texture. Helmet: keep the fitted material for the lit pass.
body.data.materials.clear()
body.data.materials.append(simple("Body_Pink", (0.83, 0.26, 0.55, 1.0)))
for poly in body.data.polygons:
    poly.material_index = 0
helmet_mat = helmet.data.materials[0] if helmet.data.materials else None
base_image = None
normal_image = None
rough_image = None
if helmet_mat and helmet_mat.use_nodes:
    for node in helmet_mat.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image:
            # Match on the CHANNEL, not the resolution: the 1024 bake and the 2048 re-bake both need
            # these probes, and matching "_1024.png" silently skipped them all on the 2048 set.
            name = node.image.name.lower()
            if "basecolor_" in name:
                base_image = node.image
            elif "normal_" in name:
                normal_image = node.image
            elif "roughness_" in name:
                rough_image = node.image

# Head frame from the rig, as in the geometry renders.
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
right = (right - up * right.dot(up)).normalized()
forward = right.cross(up).normalized()
centre = head_h + up * 0.10

for obj in list(bpy.data.objects):
    if obj.type in {"LIGHT", "CAMERA"}:
        bpy.data.objects.remove(obj, do_unlink=True)

world = scene.world or bpy.data.worlds.new("World")
scene.world = world
world.use_nodes = True
bg = world.node_tree.nodes.get("Background")
bg.inputs[0].default_value = (0.18, 0.19, 0.20, 1.0)
bg.inputs[1].default_value = 0.30

key = bpy.data.objects.new("Key", bpy.data.lights.new("Key", "AREA"))
key.data.energy = 35
key.data.size = 0.7
scene.collection.objects.link(key)
key.location = centre + up * 0.45 + forward * 0.55 + right * 0.45
key.rotation_euler = (centre - key.location).to_track_quat("-Z", "Y").to_euler()

fill = bpy.data.objects.new("Fill", bpy.data.lights.new("Fill", "AREA"))
fill.data.energy = 12
fill.data.size = 0.9
scene.collection.objects.link(fill)
fill.location = centre + up * 0.05 - forward * 0.5 - right * 0.55
fill.rotation_euler = (centre - fill.location).to_track_quat("-Z", "Y").to_euler()

rim = bpy.data.objects.new("Rim", bpy.data.lights.new("Rim", "AREA"))
rim.data.energy = 20
rim.data.size = 0.5
scene.collection.objects.link(rim)
rim.location = centre + up * 0.35 - forward * 0.45 + right * 0.2
rim.rotation_euler = (centre - rim.location).to_track_quat("-Z", "Y").to_euler()

cam_data = bpy.data.cameras.new("HelmetCam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = 0.52
cam = bpy.data.objects.new("HelmetCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 1200
scene.render.resolution_y = 1200
scene.render.resolution_percentage = 100
scene.render.image_settings.file_format = "PNG"
scene.render.film_transparent = False
scene.render.image_settings.color_mode = "RGBA"
scene.view_settings.view_transform = "AgX"
scene.view_settings.look = "None"
scene.eevee.taa_render_samples = 48

views = {
    "front": forward,
    "side": right,
    "three_quarter": (forward + right).normalized(),
    "back": -forward,
}


def place_camera(direction):
    cam.location = centre + direction * 2.0 + up * 0.02
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()


def shot(mode, view, mat):
    if mat is not None:
        helmet.data.materials.clear()
        helmet.data.materials.append(mat)
        for poly in helmet.data.polygons:
            poly.material_index = 0
    place_camera(views[view])
    scene.render.filepath = os.path.join(out_dir, "%s-%s-%s.png" % (tag, mode, view))
    bpy.ops.render.render(write_still=True)
    print("TEXRENDER %s" % scene.render.filepath)


lit_views = ("front", "side", "three_quarter", "back")
for view in lit_views:
    shot("lit", view, helmet_mat)

# Isolate the two maps that can create dark patches without changing the albedo: the normal map
# (hard island edges become shading breaks) and the roughness map (gloss variation reads as patches).
if helmet_mat and helmet_mat.use_nodes:
    bsdf = next((n for n in helmet_mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is not None:
        for label, socket_name, replacement in (("no-normal", "Normal", None),
                                                ("no-rough", "Roughness", 0.55)):
            sock = bsdf.inputs.get(socket_name)
            if sock is None:
                continue
            saved_from = sock.links[0].from_socket if sock.is_linked else None
            saved_default = sock.default_value
            if saved_from is not None:
                helmet_mat.node_tree.links.remove(sock.links[0])
            if replacement is not None:
                sock.default_value = replacement
            for view in ("front", "three_quarter"):
                shot("lit-%s" % label, view, helmet_mat)
            if saved_from is not None:
                helmet_mat.node_tree.links.new(saved_from, sock)
            sock.default_value = saved_default

if base_image is not None:
    albedo = emission_from(image=base_image)
    for view in ("front", "side", "three_quarter"):
        shot("albedo", view, albedo)
if normal_image is not None:
    normal_emit = emission_from(image=normal_image)
    for view in ("front", "three_quarter"):
        shot("normal", view, normal_emit)
if rough_image is not None:
    rough_emit = emission_from(image=rough_image)
    for view in ("front", "three_quarter"):
        shot("rough", view, rough_emit)
checker = emission_from(checker=True)
for view in ("front", "side"):
    shot("uv", view, checker)
flat = simple("ProbeFlat", (0.55, 0.55, 0.55, 1.0))
for view in ("front", "three_quarter"):
    shot("flat", view, flat)

# Helmet-only silhouette matte. The body is hidden and the film is transparent, so the PNG's ALPHA is
# exactly the helmet's coverage - which is what a before/after comparison must mask on. Masking on the
# textured render (or on a threshold that also catches the pink body) lets the texture decide which
# pixels it is judged on, and hides the change inside a 40% body-contaminated mask.
body.hide_render = True
scene.render.film_transparent = True
matte = emission_from()
for view in ("front", "side", "three_quarter", "back"):
    shot("matte", view, matte)
body.hide_render = False
scene.render.film_transparent = False
