"""Render every boundary loop of a mesh as a numbered, coloured tube, so a person can decide which are real holes.

Each loop gets its own colour from PALETTE (numbered in the order printed: largest first). The mesh renders flat
grey in Workbench so the tubes stand out; views are orthographic. Prints one LOOP line per loop (number, colour,
vertex count, span, centre) for the legend.

blender -b <padded.blend> --python render_boundary_loops.py -- --object Police_Helmet_source --out <dir>
Reads only; never saves.
"""
import sys
import math
import argparse
import os
import bpy
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
p = argparse.ArgumentParser()
p.add_argument("--object", required=True)
p.add_argument("--out", required=True)
p.add_argument("--views", default="front,back,left,top,bottom")
p.add_argument("--res", type=int, default=700)
opts = p.parse_args(argv)

PALETTE = [("red", (1.0, 0.1, 0.1)), ("green", (0.1, 0.85, 0.1)), ("blue", (0.15, 0.35, 1.0)),
           ("yellow", (1.0, 0.9, 0.0)), ("magenta", (1.0, 0.1, 0.9)), ("cyan", (0.0, 0.9, 0.9)),
           ("orange", (1.0, 0.5, 0.0)), ("purple", (0.5, 0.1, 0.9)), ("lime", (0.6, 1.0, 0.2)),
           ("pink", (1.0, 0.6, 0.7)), ("brown", (0.55, 0.3, 0.1)), ("white", (1.0, 1.0, 1.0))]
DIRS = {"front": Vector((0, -1, 0)), "back": Vector((0, 1, 0)), "left": Vector((-1, 0, 0)),
        "right": Vector((1, 0, 0)), "top": Vector((0, 0, 1)), "bottom": Vector((0, 0, -1))}

obj = bpy.data.objects[opts.object]
for o in bpy.data.objects:
    o.hide_render = o is not obj and o.type in {"MESH", "CURVE", "FONT"}
obj.hide_render = False
mw = obj.matrix_world
pts = [mw @ v.co for v in obj.data.vertices]

uses = {}
for poly in obj.data.polygons:
    for key in poly.edge_keys:
        uses[key] = uses.get(key, 0) + 1
adjacent = {}
for (a, b), count in uses.items():
    if count == 1:
        adjacent.setdefault(a, []).append(b)
        adjacent.setdefault(b, []).append(a)
seen, loops = set(), []
for start in adjacent:
    if start in seen:
        continue
    loop, current = [start], start
    seen.add(start)
    while True:
        nxt = [n for n in adjacent[current] if n not in seen]
        if not nxt:
            break
        current = nxt[0]
        seen.add(current)
        loop.append(current)
    loops.append(loop)
loops.sort(key=lambda lp: -max((pts[a] - pts[b]).length for a in lp for b in lp))

lo = Vector((min(q.x for q in pts), min(q.y for q in pts), min(q.z for q in pts)))
hi = Vector((max(q.x for q in pts), max(q.y for q in pts), max(q.z for q in pts)))
centre = (lo + hi) / 2.0
size = max(hi - lo)
print("MESH %s %d verts %d faces, %d boundary loops, size %.3f m"
      % (obj.name, len(pts), len(obj.data.polygons), len(loops), size))

radius = size * 0.006
for n, loop in enumerate(loops, 1):
    name, rgb = PALETTE[(n - 1) % len(PALETTE)]
    rim = [pts[i] for i in loop]
    c = sum(rim, Vector()) / len(rim)
    span = max((a - b).length for a in rim for b in rim)
    print("LOOP %2d %-8s %3d verts span %6.1f mm  centre (%+.3f, %+.3f, %+.3f)"
          % (n, name, len(loop), span * 1000.0, c.x, c.y, c.z))
    curve = bpy.data.curves.new("loop%d" % n, "CURVE")
    curve.dimensions = "3D"
    curve.bevel_depth = radius
    spline = curve.splines.new("POLY")
    spline.points.add(len(rim) - 1)
    for k, q in enumerate(rim):
        spline.points[k].co = (q.x, q.y, q.z, 1.0)
    spline.use_cyclic_u = len(rim) > 2
    mat = bpy.data.materials.new("loopmat%d" % n)
    mat.diffuse_color = (*rgb, 1.0)
    curve.materials.append(mat)
    tube = bpy.data.objects.new("LOOP_%d" % n, curve)
    bpy.context.scene.collection.objects.link(tube)

grey = bpy.data.materials.new("probe_grey")
grey.diffuse_color = (0.55, 0.55, 0.55, 1.0)
obj.data.materials.clear()
obj.data.materials.append(grey)

scene = bpy.context.scene
scene.render.engine = "BLENDER_WORKBENCH"
scene.display.shading.light = "STUDIO"
scene.display.shading.color_type = "MATERIAL"
scene.display.shading.show_backface_culling = False
scene.display.shading.show_xray = False
scene.render.resolution_x = scene.render.resolution_y = opts.res
cam_data = bpy.data.cameras.new("probe_cam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = size * 1.25
cam = bpy.data.objects.new("probe_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam
os.makedirs(opts.out, exist_ok=True)
for view in opts.views.split(","):
    d = DIRS[view]
    cam.location = centre + d * size * 3.0
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(opts.out, view + ".png")
    bpy.ops.render.render(write_still=True)
    print("RENDERED", scene.render.filepath)
print("DONE_LOOPS")
