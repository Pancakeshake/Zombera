"""Render a textured mesh with its real material, to verify projected UVs actually landed.

Unlike the topology renders, this one does NOT swap in a grey material: the whole point is to see
whether the textures line up. A flat single-colour result means the UVs collapsed to one point or the
images are empty - both of which look "fine" in a wireframe and only show up here.

Saves a small texture-usage report alongside, because a texture can be present and still be sampled
from a single texel.

Usage: blender -b --factory-startup --python qr_render_textured.py -- <file.blend> <object> <outdir>
"""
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
    raise SystemExit("object %r not found" % OBJ_NAME)

print("TARGET %r verts=%d polys=%d" % (obj.name, len(obj.data.vertices), len(obj.data.polygons)))
print("UV %s" % [uv.name for uv in obj.data.uv_layers])
print("MATERIALS %s" % [m.name if m else None for m in obj.data.materials])

# How much of the UV space is actually used. A tiny span means every loop sits on one texel and the
# render will be a flat colour even though "it has UVs".
if obj.data.uv_layers:
    uv = obj.data.uv_layers[0]
    us = [d.uv[0] for d in uv.data]
    vs = [d.uv[1] for d in uv.data]
    print("UV_SPAN u=[%.4f..%.4f] v=[%.4f..%.4f] area=%.4f"
          % (min(us), max(us), min(vs), max(vs), (max(us) - min(us)) * (max(vs) - min(vs))))
    # Unique-ish UV count at 1/1000 resolution, as a proxy for real texture usage.
    buckets = {(round(u, 3), round(v, 3)) for u, v in zip(us, vs)}
    print("UV_UNIQUE_BUCKETS %d (of %d loops)" % (len(buckets), len(us)))

for o in bpy.data.objects:
    if o.type == "MESH":
        o.hide_render = (o is not obj)
obj.hide_viewport = False

pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
size = hi - lo
radius = max(size) * 0.5

world = bpy.data.worlds.new("W")
bpy.context.scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.08, 0.08, 0.09, 1)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.6

for name, offset, energy in (("key", (1.8, -2.4, 2.0), 900.0),
                             ("fill", (-2.4, -1.4, 0.6), 350.0),
                             ("rim", (0.4, 2.6, 1.6), 600.0)):
    ld = bpy.data.lights.new(name, type="AREA")
    ld.energy = energy
    ld.size = 2.5
    o = bpy.data.objects.new(name, ld)
    o.location = centre + Vector(offset)
    bpy.context.scene.collection.objects.link(o)

scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE"
scene.render.resolution_x = 700
scene.render.resolution_y = 950
scene.render.film_transparent = False

cam_data = bpy.data.cameras.new("cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = radius * 2.4
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

VIEWS = {
    "front": Vector((0.0, -1.0, 0.0)),
    "threequarter": Vector((-0.68, -0.72, 0.14)).normalized(),
}
for view_name, direction in VIEWS.items():
    cam.location = centre + direction * (radius * 3.5)
    look = (cam.location - centre).normalized()
    cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()
    scene.render.filepath = os.path.join(OUT_DIR, "textured-%s.png" % view_name)
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % scene.render.filepath, flush=True)

# Head close-up, where texture alignment errors are most visible.
head = Vector((centre.x, centre.y, lo.z + size.z * 0.86))
cam_data.ortho_scale = radius * 0.5
cam.location = head + Vector((-0.42, -0.88, 0.1)).normalized() * (radius * 2.0)
look = (cam.location - head).normalized()
cam.rotation_euler = look.to_track_quat("Z", "Y").to_euler()
scene.render.filepath = os.path.join(OUT_DIR, "textured-head.png")
bpy.ops.render.render(write_still=True)
print("RENDERED %s" % scene.render.filepath, flush=True)

print("DONE_TEXTURED", flush=True)
