"""Render the FULL-BODY sheet framing with the helmet's material varied, to locate "dark patches".

    blender -b clothes-fit/build62/steps/04-fit/fitted.blend \
        --python AgentScripts/helmet/probe_sheet_material.py -- --out clothes-fit/helmet/sheet-probe

WHY A SEPARATE SCRIPT. `render_helmet_tex.py` frames the head, so the helmet fills ~600 px and the texture
is sampled at mip 0-1. The patches were reported on the pipeline's full-body sheet, where the helmet is
~100 px and the sampler is several mips down - a completely different signal path. Comparing materials at
the wrong scale cannot see a filtering problem, so this reproduces the sheet's own camera and lighting
(Cycles CPU, 48 samples, ortho on the body bounds, three suns, same world) and only swaps the helmet's
material:

    lit        as shipped
    albedo     basecolour as emission - no lighting, no normal map
    flat       untextured grey - no texture at all
    no-normal  shipped material with the normal map disconnected

If `albedo` shows the patches, they are painted into the texture. If only `lit` and `no-normal` show them,
the normal map is responsible. If `flat` shows them, it is geometry.
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--out", required=True)
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--helmet", default="Swat Helmet_M")
p.add_argument("--view", default="front")
p.add_argument("--res", type=int, default=900)
p.add_argument("--pad", type=float, default=1.18)
p.add_argument("--normal-strengths", dest="normal_strengths", default="0.5,0.25,0.0",
               help="comma list of Normal Map strengths to also render; each is rendered as "
                    "'<view>-n<value>.png' from the shipped material")
opts = p.parse_args(args)
os.makedirs(opts.out, exist_ok=True)

VIEWS = {"front": Vector((0.0, -1.0, 0.0)),
         "three_quarter": Vector((-0.75, -0.75, 0.18))}

body = bpy.data.objects[opts.body]
helmet = bpy.data.objects[opts.helmet]
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.name not in (body.name, helmet.name) and not obj.hide_render:
        obj.hide_render = True

deps = bpy.context.evaluated_depsgraph_get()
ev = body.evaluated_get(deps)
me = ev.to_mesh()
pts = [body.matrix_world @ v.co for v in me.vertices]
ev.to_mesh_clear()
xs = [q.x for q in pts]
ys = [q.y for q in pts]
zs = [q.z for q in pts]
centre = Vector(((min(xs) + max(xs)) / 2, (min(ys) + max(ys)) / 2, (min(zs) + max(zs)) / 2))

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.device = "CPU"
scene.cycles.samples = 48
scene.cycles.use_denoising = True
scene.render.resolution_x = opts.res
scene.render.resolution_y = opts.res
scene.render.film_transparent = False

world = bpy.data.worlds.get("sheet_world") or bpy.data.worlds.new("sheet_world")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.37, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.9
scene.world = world
for name, rot, energy in (("sheet_key", (0.85, 0.12, -0.55), 3.2),
                          ("sheet_fill", (1.30, -0.85, 2.30), 1.5),
                          ("sheet_rim", (1.35, 0.20, 3.30), 1.2)):
    if bpy.data.objects.get(name) is None:
        ld = bpy.data.lights.new(name, type="SUN")
        ld.energy = energy
        ld.angle = 0.25
        ob = bpy.data.objects.new(name, ld)
        ob.rotation_euler = rot
        scene.collection.objects.link(ob)

cam_data = bpy.data.cameras.new("sheet_cam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("sheet_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

d = VIEWS[opts.view].normalized()
right = d.cross(Vector((0.0, 0.0, 1.0))).normalized()
up = right.cross(d).normalized()
corners = [Vector((x, y, z)) for x in (min(xs), max(xs))
           for y in (min(ys), max(ys)) for z in (min(zs), max(zs))]
half_w = max(abs((c - centre).dot(right)) for c in corners)
half_h = max(abs((c - centre).dot(up)) for c in corners)
cam_data.ortho_scale = 2.0 * max(half_w, half_h) * opts.pad
cam.location = centre + d * 6.0
cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()

shipped = helmet.data.materials[0]


def emission(image):
    mat = bpy.data.materials.new("ProbeEmission")
    mat.use_nodes = True
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    for node in list(nodes):
        nodes.remove(node)
    out = nodes.new("ShaderNodeOutputMaterial")
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Strength"].default_value = 1.0
    links.new(emit.outputs["Emission"], out.inputs["Surface"])
    if image is not None:
        tex = nodes.new("ShaderNodeTexImage")
        tex.image = image
        tex.interpolation = "Linear"      # the shipped material is linear-sampled; keep the mips honest
        tex.extension = "EXTEND"
        links.new(tex.outputs["Color"], emit.inputs["Color"])
    else:
        emit.inputs["Color"].default_value = (0.45, 0.45, 0.45, 1.0)
    return mat


base = None
for node in shipped.node_tree.nodes:
    if node.type == "TEX_IMAGE" and node.image and "basecolor" in node.image.name.lower():
        base = node.image

bsdf = next(n for n in shipped.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
normal_link = bsdf.inputs["Normal"].links[0] if bsdf.inputs["Normal"].is_linked else None
# Hold the SOURCE SOCKET, not the link: removing the link frees it and dereferencing it afterwards raises
# `ReferenceError: StructRNA of type NodeLink has been removed`, which killed the run before the flat pass.
normal_src = normal_link.from_socket if normal_link is not None else None

passes = [("lit", shipped), ("albedo", emission(base))]
for label, mat in passes:
    helmet.data.materials.clear()
    helmet.data.materials.append(mat)
    for poly in helmet.data.polygons:
        poly.material_index = 0
    scene.render.filepath = os.path.join(opts.out, "%s-%s.png" % (opts.view, label))
    bpy.ops.render.render(write_still=True)
    print("PROBE %s" % scene.render.filepath)

# no-normal: same material, normal link removed
helmet.data.materials.clear()
helmet.data.materials.append(shipped)
for poly in helmet.data.polygons:
    poly.material_index = 0
if normal_link is not None:
    shipped.node_tree.links.remove(normal_link)
    scene.render.filepath = os.path.join(opts.out, "%s-no-normal.png" % opts.view)
    bpy.ops.render.render(write_still=True)
    print("PROBE %s" % scene.render.filepath)
    shipped.node_tree.links.new(normal_src, bsdf.inputs["Normal"])

flat = bpy.data.materials.new("ProbeFlat")
flat.use_nodes = True
fb = flat.node_tree.nodes["Principled BSDF"]
fb.inputs["Base Color"].default_value = (0.45, 0.45, 0.45, 1.0)
fb.inputs["Roughness"].default_value = 0.55
helmet.data.materials.clear()
helmet.data.materials.append(flat)
for poly in helmet.data.polygons:
    poly.material_index = 0
scene.render.filepath = os.path.join(opts.out, "%s-flat.png" % opts.view)
bpy.ops.render.render(write_still=True)
print("PROBE %s" % scene.render.filepath)

# NORMAL STRENGTH SWEEP. The `no-normal` pass above showed most of the patchiness disappears when the
# normal map is disconnected, so the useful question stops being "is the atlas wrong" and becomes "how much
# of this normal map do we want". Strength is the knob the material actually exposes.
nm = None
for node in shipped.node_tree.nodes:
    if node.type == "NORMAL_MAP":
        nm = node
        break
if nm is not None:
    saved = nm.inputs["Strength"].default_value
    helmet.data.materials.clear()
    helmet.data.materials.append(shipped)
    for poly in helmet.data.polygons:
        poly.material_index = 0
    for value in [float(v) for v in opts.normal_strengths.split(",") if v.strip()]:
        nm.inputs["Strength"].default_value = value
        scene.render.filepath = os.path.join(opts.out, "%s-n%.2f.png" % (opts.view, value))
        bpy.ops.render.render(write_still=True)
        print("PROBE %s strength=%.2f" % (scene.render.filepath, value))
    nm.inputs["Strength"].default_value = saved
print("DONE_PROBE")
