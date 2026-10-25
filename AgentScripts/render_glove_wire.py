"""Wireframe close-ups of a retopo'd glove, so the edge flow can be judged instead of assumed.

  blender -b clothes-fit\gloves\dev\retopo.blend --python AgentScripts\render_glove_wire.py -- \
      --object "Swat Gloves_M" --outdir clothes-fit\gloves\dev\wire

A Wireframe MODIFIER rather than the viewport overlay: Workbench's `show_wire` is a viewport overlay and does not
appear in a rendered image, so the topology would silently not be in the picture.
"""
import os
import sys

import bmesh
import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat Gloves_M")
OUTDIR = bpy.path.abspath(opt("--outdir", "clothes-fit/gloves/dev/wire"))
os.makedirs(OUTDIR, exist_ok=True)

bpy.context.view_layer.update()
ob = bpy.data.objects[NAME]

solid = bpy.data.materials.new("WireBack")
solid.diffuse_color = (0.55, 0.55, 0.58, 1.0)
ink = bpy.data.materials.new("WireInk")
ink.diffuse_color = (0.02, 0.02, 0.02, 1.0)
ob.data.materials.clear()
ob.data.materials.append(solid)
ob.data.materials.append(ink)

wf = ob.modifiers.new("wire", "WIREFRAME")
wf.thickness = 0.035            # object scale is 0.01, so 0.035 local = 0.35 mm world
wf.use_replace = False
wf.use_boundary = True
wf.material_offset = 1


def island_boxes(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.verts.ensure_lookup_table()
    seen, comps = set(), []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, comp = [v], []
        seen.add(v.index)
        while stack:
            cur = stack.pop()
            comp.append(cur.index)
            for e in cur.link_edges:
                nxt = e.other_vert(cur)
                if nxt.index not in seen:
                    seen.add(nxt.index)
                    stack.append(nxt)
        comps.append(comp)
    bm.free()
    mv = obj.data.vertices
    out = []
    for comp in sorted(comps, key=len, reverse=True)[:2]:
        pts = [obj.matrix_world @ mv[i].co for i in comp]
        out.append((Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts))),
                    Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))))
    out.sort(key=lambda b: (b[0] + b[1]).x)
    return out


for o in bpy.data.objects:
    o.hide_render = o.name != NAME

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = 1000
scene.render.resolution_y = 800
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_object_outline = False
scene.world.color = (0.16, 0.16, 0.16)

cam_data = bpy.data.cameras.new("WireCam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("WireCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

boxes = island_boxes(ob)
box = boxes[0]          # the left-hand glove (smaller x of the two)
centre = (box[0] + box[1]) * 0.5


def shoot(name, loc, rot, scale):
    cam.location = loc
    cam.rotation_euler = rot
    cam_data.ortho_scale = scale
    scene.render.filepath = os.path.join(OUTDIR, name)
    bpy.ops.render.render(write_still=True)
    print("WIRE|%s|%s" % (name, scene.render.filepath))


shoot("wire-front.png", (centre.x, -0.6, centre.z), (1.5708, 0.0, 0.0), 0.30)
shoot("wire-top.png", (centre.x, centre.y, centre.z + 0.6), (0.0, 0.0, 0.0), 0.30)
shoot("wire-side.png", (centre.x + 0.6, centre.y, centre.z), (1.5708, 0.0, 1.5708), 0.30)

all_pts = [ob.matrix_world @ v.co for v in ob.data.vertices]
lo = Vector((min(p.x for p in all_pts), min(p.y for p in all_pts), min(p.z for p in all_pts)))
hi = Vector((max(p.x for p in all_pts), max(p.y for p in all_pts), max(p.z for p in all_pts)))
pair = (lo + hi) * 0.5
span = max(hi.x - lo.x, hi.y - lo.y, hi.z - lo.z)
print("WIRE|pair_bbox|min=(%.3f,%.3f,%.3f) max=(%.3f,%.3f,%.3f) span=%.3f"
      % (lo.x, lo.y, lo.z, hi.x, hi.y, hi.z, span))
shoot("wire-pair-front.png", (pair.x, -1.0, pair.z), (1.5708, 0.0, 0.0), span * 1.25)
shoot("wire-pair-back.png", (pair.x, 1.0, pair.z), (1.5708, 0.0, 3.1416), span * 1.25)
print("WIRE_END")
