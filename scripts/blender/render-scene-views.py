"""Render everything in a .blend from several angles, framed on the union of all meshes.

WHY A SEPARATE SCRIPT. `render-retopo-compare.py` renders exactly ONE object per file on purpose - it
isolates the subject so a `--keep-source` copy cannot pollute the frame. That is right for comparing a
retopo against its source and wrong for looking at a multi-object asset like a car that has been split into
a body and four wheels, where hiding everything but one piece shows a car with no wheels.

Framing is on the UNION of every mesh's world bounds, so the camera fits the whole asset regardless of how
many objects it has been split into or where their individual pivots sit.

Usage:
    blender -b --factory-startup --python render-scene-views.py -- ^
        --blend <file.blend> --out <dir> [--views front,side,threequarter,back,top] [--res 760]
"""
import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


BLEND = opt("--blend")
OUT = opt("--out", "artifacts/scene-views")
VIEWS = [v.strip() for v in opt("--views", "front,side,threequarter,back").split(",") if v.strip()]
RES = int(opt("--res", "760"))
LABEL = opt("--label", "")
ONLY = opt("--only", "")

if not BLEND:
    raise SystemExit("usage: ... -- --blend <file.blend> --out <dir>")

os.makedirs(OUT, exist_ok=True)
bpy.ops.wm.open_mainfile(filepath=BLEND)

# `--only` isolates named objects, for the question "what is actually IN this piece". A car split into a body
# and four wheels is five objects that look like one car; rendering the whole set cannot answer whether a
# given piece is complete.
if ONLY:
    keep = {n.strip() for n in ONLY.split(",") if n.strip()}
    missing = keep - {o.name for o in bpy.data.objects}
    if missing:
        raise SystemExit("--only names not present: %s" % sorted(missing))
    for o in bpy.data.objects:
        if o.type == "MESH" and o.name not in keep:
            o.hide_render = True

meshes = [o for o in bpy.data.objects if o.type == "MESH" and not o.hide_render]
if not meshes:
    raise SystemExit("no visible mesh in %s" % BLEND)

pts = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (lo + hi) * 0.5
size = hi - lo
radius = max(size) * 0.5
print("VIEWS blend=%s meshes=%d tris=%d size=(%.4f, %.4f, %.4f)"
      % (os.path.basename(BLEND), len(meshes),
         sum(sum(len(p.vertices) - 2 for p in o.data.polygons) for o in meshes),
         size.x, size.y, size.z))

scene = bpy.context.scene
engines = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
scene.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in engines else "BLENDER_EEVEE"
scene.render.resolution_x = RES
scene.render.resolution_y = RES
scene.render.film_transparent = False

# A neutral, bright world. The point of these renders is to judge SHAPE and TEXTURE, so the lighting is
# deliberately flat and uninteresting - a dramatic setup would hide the faceting it is meant to reveal.
world = bpy.data.worlds.new("view_world")
world.use_nodes = True
bg = world.node_tree.nodes["Background"]
bg.inputs[0].default_value = (0.42, 0.45, 0.50, 1.0)
bg.inputs[1].default_value = 1.6
scene.world = world

for name, rot in (("key", (math.radians(52), 0.0, math.radians(40))),
                  ("fill", (math.radians(66), 0.0, math.radians(-125)))):
    ld = bpy.data.lights.new(name, type="SUN")
    ld.energy = 3.0 if name == "key" else 1.4
    lo_ = bpy.data.objects.new(name, ld)
    lo_.rotation_euler = rot
    scene.collection.objects.link(lo_)

cam_data = bpy.data.cameras.new("view_cam")
cam_data.lens_unit = "FOV"
cam_data.angle = math.radians(38.0)
cam_data.clip_start = max(radius * 0.005, 0.0005)
cam_data.clip_end = radius * 40.0
cam = bpy.data.objects.new("view_cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

# Direction the camera sits in, per view. "threequarter" is the one that reads a car best, so it is the
# default in the caller's list rather than an afterthought.
DIRS = {
    "front": Vector((1.0, 0.0, 0.12)),
    "back": Vector((-1.0, 0.0, 0.12)),
    "side": Vector((0.0, -1.0, 0.12)),
    "side2": Vector((0.0, 1.0, 0.12)),
    "threequarter": Vector((0.85, -0.75, 0.42)),
    "threequarter2": Vector((-0.85, 0.75, 0.42)),
    "top": Vector((0.0, 0.0, 1.0)),
}

for view in VIEWS:
    if view not in DIRS:
        print("VIEWS skipping unknown view %r" % view)
        continue
    d = DIRS[view].normalized()
    # Distance from the FOV so the asset fills the frame with a little margin, rather than a fixed multiple
    # of its size - which leaves a long thin car tiny in a square frame.
    half_angle = cam_data.angle * 0.5
    dist = (radius * 1.18) / math.tan(half_angle)
    cam.location = centre + d * dist
    cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
    stem = "%s%s" % (LABEL, view)
    path = os.path.join(OUT, "%s.png" % stem)
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("VIEWS wrote %s" % path)

print("DONE_VIEWS")
