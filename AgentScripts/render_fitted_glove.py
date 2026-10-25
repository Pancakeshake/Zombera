r"""Renders of a FITTED garment on the body, framed per shell, for a by-eye check.

  blender -b clothes-fit\build76\steps\04-fit\fitted.blend --python AgentScripts\render_fitted_glove.py -- \
      --object "Swat Gloves_M" --body UMA_Human_Male --outdir clothes-fit\build76\steps\04-fit\fit-shots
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
BODY = opt("--body", "UMA_Human_Male")
OUT = bpy.path.abspath(opt("--outdir", "clothes-fit/build76/steps/04-fit/fit-shots"))
os.makedirs(OUT, exist_ok=True)


def reopen():
    def walk(lc):
        lc.exclude = False
        lc.hide_viewport = False
        for kid in lc.children:
            walk(kid)
    walk(bpy.context.view_layer.layer_collection)
    bpy.context.view_layer.update()


reopen()
ob = bpy.data.objects[NAME]
ob.hide_set(False)
ob.hide_viewport = False
for o in bpy.data.objects:
    o.hide_render = o.name not in (NAME, BODY)
bpy.context.view_layer.update()

dg = bpy.context.evaluated_depsgraph_get()
ev = ob.evaluated_get(dg)
me = ev.to_mesh()
mw = ev.matrix_world
pts = [mw @ v.co for v in me.vertices]
polys = [tuple(p.vertices) for p in me.polygons]
ev.to_mesh_clear()

# shells, so each hand is framed on its own glove
bm = bmesh.new()
bm.from_mesh(ob.data)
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
comps.sort(key=len, reverse=True)

boxes = []
for comp in comps[:2]:
    cp = [pts[i] for i in comp]
    lo = Vector((min(p.x for p in cp), min(p.y for p in cp), min(p.z for p in cp)))
    hi = Vector((max(p.x for p in cp), max(p.y for p in cp), max(p.z for p in cp)))
    boxes.append((lo, hi))
boxes.sort(key=lambda b: (b[0] + b[1]).x)
print("FIT|shells=%d|sizes=%s" % (len(comps), ["%.3f x %.3f x %.3f" % tuple(b[1] - b[0]) for b in boxes]))

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = 1000
scene.render.resolution_y = 800
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "OBJECT"
scene.display.shading.show_object_outline = True
scene.display.shading.show_specular_highlight = False
scene.world.color = (0.16, 0.16, 0.16)

bpy.data.objects[BODY].color = (0.62, 0.58, 0.55, 1.0)
ob.color = (0.10, 0.10, 0.12, 1.0)

cam_data = bpy.data.cameras.new("FitCam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("FitCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam


def shoot(name, loc, rot, scale):
    cam.location = loc
    cam.rotation_euler = rot
    cam_data.ortho_scale = scale
    scene.render.filepath = os.path.join(OUT, name)
    bpy.ops.render.render(write_still=True)
    print("FIT|%s" % scene.render.filepath)


for k, (lo, hi) in enumerate(boxes):
    # One box is a single glove, which is what a hand-sculpted comparison hands us; indexing [1] there raised
    # IndexError after the FIT| line and wrote no images at all.
    tag = ("left", "right")[k] if len(boxes) == 2 else ("solo" if len(boxes) == 1 else "shell%d" % k)
    c = (lo + hi) * 0.5
    span = max((hi - lo).x, (hi - lo).y, (hi - lo).z) * 1.9
    shoot("%s-front.png" % tag, (c.x, c.y - 0.7, c.z), (1.5708, 0.0, 0.0), span)
    shoot("%s-top.png" % tag, (c.x, c.y, c.z + 0.7), (0.0, 0.0, 0.0), span)
    shoot("%s-back.png" % tag, (c.x, c.y + 0.7, c.z), (1.5708, 0.0, 3.1416), span)

all_lo = Vector((min(b[0].x for b in boxes), min(b[0].y for b in boxes), min(b[0].z for b in boxes)))
all_hi = Vector((max(b[1].x for b in boxes), max(b[1].y for b in boxes), max(b[1].z for b in boxes)))
c = (all_lo + all_hi) * 0.5
shoot("both-front.png", (c.x, c.y - 1.2, c.z), (1.5708, 0.0, 0.0), max((all_hi - all_lo).x, 0.6) * 1.3)
print("FIT_END")
