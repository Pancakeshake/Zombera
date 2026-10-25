"""Workbench renders of the hand-placed glove pair, for a by-eye check of position and handedness.

  blender -b clothes-fit\build75.blend --python AgentScripts\render_glove_check.py -- --outdir clothes-fit\gloves\check

Workbench, not EEVEE: it needs no lights and shows silhouette + shading, which is what a placement defect
looks like. Only the male body and the two gloves are left renderable.
"""
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
outdir = args[args.index("--outdir") + 1] if "--outdir" in args else "clothes-fit/gloves/check"
os.makedirs(bpy.path.abspath(outdir), exist_ok=True)

GLOVES = ("Swat Gloves", "Swat Gloves.001")
BODY = "UMA_Human_Male"


def hide_everything_except(keep):
    for ob in bpy.data.objects:
        ob.hide_render = ob.name not in keep
    for ob in bpy.data.objects:
        if ob.name in keep:
            ob.hide_set(False)
            ob.hide_viewport = False


def bbox(name):
    ob = bpy.data.objects[name]
    pts = [ob.matrix_world @ v.co for v in ob.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


keep = [BODY]
for g in GLOVES:
    if bpy.data.objects.get(g) is not None:
        keep.append(g)
hide_everything_except(keep)

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.render.resolution_x = 900
scene.render.resolution_y = 700
scene.render.film_transparent = False
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "OBJECT"
scene.display.shading.show_object_outline = True
scene.display.shading.show_specular_highlight = False
scene.world.color = (0.18, 0.18, 0.18)

# distinct colours so the two halves cannot be confused for one another
bpy.data.objects[BODY].color = (0.62, 0.58, 0.55, 1.0)
for i, g in enumerate(GLOVES):
    ob = bpy.data.objects.get(g)
    if ob is not None:
        ob.color = [(0.85, 0.25, 0.20, 1.0), (0.20, 0.55, 0.90, 1.0)][i]

cam_data = bpy.data.cameras.new("GloveCheckCam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("GloveCheckCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam


def shoot(name, loc, rot, scale):
    cam.location = loc
    cam.rotation_euler = rot
    cam_data.ortho_scale = scale
    scene.render.filepath = bpy.path.abspath(os.path.join(outdir, name))
    bpy.ops.render.render(write_still=True)
    print("RENDER|%s|%s" % (name, scene.render.filepath))


def island_boxes(name):
    """World bbox per connected shell. Needed because after a join the OBJECT holds both gloves, so its
    own bbox spans the body width and framing on its centre aims the camera at the chest."""
    import bmesh
    ob = bpy.data.objects[name]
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
            comp.append(cur)
            for e in cur.link_edges:
                nxt = e.other_vert(cur)
                if nxt.index not in seen:
                    seen.add(nxt.index)
                    stack.append(nxt)
        comps.append([v.index for v in comp])
    bm.free()
    mw = ob.matrix_world
    mesh_verts = ob.data.vertices
    boxes = []
    for comp in sorted(comps, key=len, reverse=True)[:2]:
        pts = [mw @ mesh_verts[i].co for i in comp]
        boxes.append((Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts))),
                      Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))))
    boxes.sort(key=lambda b: (b[0] + b[1]).x)
    return boxes


boxes = island_boxes(GLOVES[0])
(lo_l, hi_l), (lo_r, hi_r) = boxes if len(boxes) == 2 else (boxes[0], boxes[0])
cl = (lo_l + hi_l) * 0.5
cr = (lo_r + hi_r) * 0.5
both = (min(lo_l.x, lo_r.x), max(hi_l.x, hi_r.x))

# front: the character faces -Y, so the camera sits at -Y looking +Y
shoot("both-front.png", ((both[0] + both[1]) * 0.5, -1.4, 1.17), (1.5708, 0.0, 0.0), 1.55)
shoot("left-front.png", (cl.x, -0.6, cl.z), (1.5708, 0.0, 0.0), 0.40)
shoot("left-top.png", (cl.x, cl.y, cl.z + 0.8), (0.0, 0.0, 0.0), 0.40)
shoot("right-front.png", (cr.x, -0.6, cr.z), (1.5708, 0.0, 0.0), 0.40)
shoot("right-top.png", (cr.x, cr.y, cr.z + 0.8), (0.0, 0.0, 0.0), 0.40)
print("RENDER_END")
