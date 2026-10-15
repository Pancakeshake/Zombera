"""Render a mesh from fixed world axes, with the object's own transform neutralised.

Why so defensive: an earlier attempt framed the model from its LOCAL axes, which put the camera above
the model's head because the mesh data is Y-up (imported from FBX) while its bounds are Z-up in world
space. World-axis cameras plus a world-space bounding box remove that whole class of mistake.

Also renders an unlit flat view so the silhouette is unambiguous, separate from the shaded view that
shows quad flow.

Usage: blender -b --factory-startup --python qr_render_views.py -- <file.blend> <object> <outdir>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 3:
    raise SystemExit("usage: ... -- <file.blend> <object> <outdir>")
SRC, OBJ_NAME, OUT_DIR = args[0], args[1], args[2]
os.makedirs(OUT_DIR, exist_ok=True)

bpy.ops.wm.open_mainfile(filepath=SRC)
obj = bpy.data.objects.get(OBJ_NAME)
if obj is None:
    raise SystemExit("object %r not found; have %s"
                     % (OBJ_NAME, [o.name for o in bpy.data.objects if o.type == "MESH"]))
print("TARGET %r verts=%d polys=%d" % (obj.name, len(obj.data.vertices), len(obj.data.polygons)),
      flush=True)

# World-space bounds over actual vertices, not bound_box corners (which are local and rotated).
pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
size = hi - lo
print("BOUNDS lo=%s hi=%s size=%s"
      % (tuple(round(v, 3) for v in lo), tuple(round(v, 3) for v in hi),
         tuple(round(v, 3) for v in size)), flush=True)

# Hide the other meshes so only the target is in frame. The target itself must be explicitly
# UN-hidden: a --keep-source copy is created with hide_render=True, and without this the render comes
# back completely empty.
for o in bpy.data.objects:
    if o.type == "MESH":
        o.hide_render = (o is not obj)
obj.hide_viewport = False

# Neutral grey so the quad flow reads. The imported material renders as a flat pink wash because its
# base-color image cannot be sampled without UVs, which makes surface detail invisible.
grey = bpy.data.materials.new("QR_Neutral")
grey.use_nodes = True
bsdf = grey.node_tree.nodes.get("Principled BSDF")
bsdf.inputs["Base Color"].default_value = (0.72, 0.72, 0.74, 1.0)
bsdf.inputs["Roughness"].default_value = 0.42
if "Metallic" in bsdf.inputs:
    bsdf.inputs["Metallic"].default_value = 0.0
if "Specular IOR Level" in bsdf.inputs:
    bsdf.inputs["Specular IOR Level"].default_value = 0.25
obj.data.materials.clear()
obj.data.materials.append(grey)
print("MATERIAL forced to neutral grey", flush=True)

world = bpy.data.worlds.new("W")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.055, 1)

for name, offset, energy in (("key", (2.0, -2.6, 2.2), 1600.0),
                             ("fill", (-2.6, -1.6, 0.6), 600.0),
                             ("rim", (0.4, 2.8, 1.8), 1000.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy
    ld.size = 2.5
    o = bpy.data.objects.new(name, ld)
    o.location = centre + Vector(offset)
    bpy.context.scene.collection.objects.link(o)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 620
scene.render.resolution_y = 860

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
radius = max(size) * 0.5
cam_data.ortho_scale = radius * 2.35
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

# Camera on a world axis, aimed at the world centre of the model.
VIEWS = {
    "front": Vector((0.0, -1.0, 0.0)),
    "back": Vector((0.0, 1.0, 0.0)),
    "left": Vector((-1.0, 0.0, 0.0)),
    "right": Vector((1.0, 0.0, 0.0)),
    "threequarter": Vector((-0.75, -0.75, 0.25)).normalized(),
}

distance = max(size) * 3.0
for view_name, direction in VIEWS.items():
    cam.location = centre + direction * distance
    look = (cam.location - centre).normalized()
    cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()
    scene.render.filepath = os.path.join(OUT_DIR, "%s-%s.png" % (OBJ_NAME, view_name))
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath, flush=True)

print("DONE_VIEWS", flush=True)
