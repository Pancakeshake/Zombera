"""Line up the hand-cut crotch with the rim refined at ten different spacings, as wireframe.

The user cut the crotch open on pants_09 and asked for vertices on the skin where the hole is. Measured on that
edit: 67 boundary edges with a median of 14.5 mm but a MAXIMUM of 107.5 mm - one long span with nothing along it.

This builds the same cut ten times, refining the rim to a different target length each time, and renders the result
as wireframe because the point is where the vertices are, not how the cloth shades.

Run:
  blender --background clothes-fit/inseam-lineup.blend --python AgentScripts/BuildRimGallery.py -- `
      --render clothes-fit/shots/rim-lineup.png [--output out.blend]
"""

import argparse
import math
import os
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
_sep = argv.index("--") if "--" in argv else len(argv)
_p = argparse.ArgumentParser(prog="BuildRimGallery")
_p.add_argument("--source", default="pants_09")
_p.add_argument("--body", default="body_09")
_p.add_argument("--output", default=None)
_p.add_argument("--render", default=None)
_p.add_argument("--spacing", type=float, default=0.46)
_p.add_argument("--z-min", type=float, default=0.55)
_p.add_argument("--z-max", type=float, default=1.00)
_opts = _p.parse_args(argv[_sep + 1:] if _sep < len(argv) else [])

# target rim-edge length per column; the first is the untouched cut
VARIANTS = [
    ("cut", 0.0),
    ("40mm", 0.040),
    ("30mm", 0.030),
    ("20mm", 0.020),
    ("15mm", 0.015),
    ("12mm", 0.012),
    ("10mm", 0.010),
    ("8mm", 0.008),
    ("6mm", 0.006),
    ("4mm", 0.004),
]

src = bpy.data.objects.get(_opts.source)
if src is None:
    raise SystemExit("%s missing" % _opts.source)
if src.mode == "EDIT":
    bpy.context.view_layer.objects.active = src
    bpy.ops.object.mode_set(mode="OBJECT")

pts = [src.matrix_world @ v.co for v in src.data.vertices]
crotch = Vector((sum(p.x for p in pts) / len(pts), sum(p.y for p in pts) / len(pts), 0.842))

gallery = bpy.data.collections.new("RimGallery")
bpy.context.scene.collection.children.link(gallery)

wire_mat = bpy.data.materials.new("rim-wire")
wire_mat.use_nodes = True
nt = wire_mat.node_tree
for n in list(nt.nodes):
    nt.nodes.remove(n)
emit = nt.nodes.new("ShaderNodeEmission")
emit.inputs[0].default_value = (1.0, 0.88, 0.35, 1.0)
emit.inputs[1].default_value = 5.0
out = nt.nodes.new("ShaderNodeOutputMaterial")
nt.links.new(emit.outputs[0], out.inputs[0])

summary = []
for col, (label, target) in enumerate(VARIANTS):
    mesh = src.data.copy()
    obj = bpy.data.objects.new("rim_%02d" % (col + 1), mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.matrix_world = src.matrix_world.copy()

    if target > 0.0:
        bm = bmesh.new()
        bm.from_mesh(mesh)

        def rim_edges():
            return [e for e in bm.edges
                    if len(e.link_faces) == 1
                    and _opts.z_min <= (e.verts[0].co.z + e.verts[1].co.z) * 0.5 <= _opts.z_max]

        start = len(rim_edges())
        rounds = 0
        while rounds < 8:
            long_edges = [e for e in rim_edges() if e.calc_length() > target]
            if not long_edges:
                break
            bmesh.ops.subdivide_edges(bm, edges=long_edges, cuts=1, use_grid_fill=False)
            bm.verts.ensure_lookup_table()
            bm.edges.ensure_lookup_table()
            bm.faces.ensure_lookup_table()
            rounds += 1
        after = sorted(e.calc_length() for e in rim_edges())
        bm.normal_update()
        bm.to_mesh(mesh)
        bm.free()
        mesh.update()
        summary.append((label, start, len(after), after[len(after) // 2], after[-1]))
    else:
        summary.append((label, 0, 0, 0.0, 0.0))

    # wireframe so the vertices are the subject
    mod = obj.modifiers.new("wire", type="WIREFRAME")
    mod.thickness = 0.0018
    mesh.materials.clear()
    mesh.materials.append(wire_mat)

    slot_x = col * _opts.spacing
    obj.location = Vector((slot_x - crotch.x, obj.location.y, obj.location.z + (crotch.z - crotch.z)))
    obj.location.x += 0.0
    gallery.objects.link(obj)

    curve = bpy.data.curves.new(type="FONT", name="label-" + label)
    curve.body = label
    curve.size = 0.055
    curve.align_x = "CENTER"
    lab = bpy.data.objects.new("label-" + label, curve)
    lab.location = (slot_x, crotch.y - 0.30, crotch.z + 0.30)
    lab.rotation_euler = (math.radians(90), 0, 0)
    lab.data.materials.append(wire_mat)
    gallery.objects.link(lab)

print("%-6s %10s %10s %10s %10s" % ("target", "rim before", "rim after", "median", "max"))
for label, before, after, median, worst in summary:
    print("%-6s %10d %10d %10.4f %10.4f" % (label, before, after, median, worst))

for ob in bpy.data.objects:
    if ob.name in gallery.objects:
        continue
    if ob.type in {"MESH", "CURVE", "FONT"}:
        ob.hide_render = True

sc = bpy.context.scene
cam_data = bpy.data.cameras.new("rim-cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = len(VARIANTS) * _opts.spacing * 1.02
cam = bpy.data.objects.new("rim-cam", cam_data)
sc.collection.objects.link(cam)
cam.location = ((len(VARIANTS) - 1) * _opts.spacing * 0.5, crotch.y - 2.0, crotch.z)
cam.rotation_euler = (math.radians(90), 0.0, 0.0)
sc.camera = cam

key = bpy.data.lights.new("k", type="SUN")
key.energy = 4.0
kob = bpy.data.objects.new("k", key)
sc.collection.objects.link(kob)
kob.rotation_euler = (math.radians(60), 0, math.radians(-30))

sc.render.engine = "CYCLES"
sc.cycles.device = "CPU"
sc.cycles.samples = 16
sc.cycles.use_denoising = False
sc.render.resolution_x = 3400
sc.render.resolution_y = 780
sc.render.image_settings.file_format = "PNG"

if _opts.render:
    sc.render.filepath = _opts.render
    bpy.ops.render.render(write_still=True)
    print("RENDERED %s" % _opts.render)
if _opts.output:
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(_opts.output))
    print("SAVED %s" % _opts.output)
print("PROBE_DONE")
