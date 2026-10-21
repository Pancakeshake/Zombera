"""Render the current state of the Clothes Source garments against the UMA body in the master.

Purpose: SEE the mismatch before writing a fitter. Numbers say "parked at origin"; only a render says
whether a garment is 2x too big, inside-out, or merely in the wrong place.

Isolated: everything except the target body and the named garments is hidden from the render, because
this master has 11 zombies standing at the origin.

Run:
  blender --background <master.blend> --python AgentScripts/render_clothes_state.py -- \
      --body UMA_Human_Male --out A:\Zombera\artifacts\clothes-fit [--offset-x 0]
"""

import argparse
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="render_clothes_state")
p.add_argument("--body", default="UMA_Human_Male")
p.add_argument("--out", required=True)
p.add_argument("--garments",
               default="Backpack,Camo_boots,Camo_Hat,Camo_Pants,White_Shirt")
p.add_argument("--res", type=int, default=700)
p.add_argument("--solo", action="store_true", help="also render each garment alone")
opts = p.parse_args(args)

OUT = os.path.abspath(opts.out)
os.makedirs(OUT, exist_ok=True)
garments = [g for g in opts.garments.split(",") if g]

scene = bpy.context.scene


def evaluated_points(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    data = ev.to_mesh()
    mw = obj.matrix_world
    pts = [mw @ v.co for v in data.vertices]
    ev.to_mesh_clear()
    return pts


def bounds_of(points):
    return ([min(p[i] for p in points) for i in range(3)],
            [max(p[i] for p in points) for i in range(3)])


# ------------------------------------------------------------------ lighting + world

available = [i.identifier for i in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
engine = next((c for c in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES", "BLENDER_WORKBENCH")
               if c in available), scene.render.engine)
scene.render.engine = engine
scene.render.film_transparent = False
print("ENGINE %s" % engine)

world = bpy.data.worlds.get("studio") or bpy.data.worlds.new("studio")
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
scene.world = world

for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0),
                               ("fill", (1.2, -0.9, -2.4), 1.6)):
    light_data = bpy.data.lights.new(name, type="SUN")
    light_data.energy = energy
    light = bpy.data.objects.new(name, light_data)
    light.rotation_euler = rotation
    scene.collection.objects.link(light)

cam_data = bpy.data.cameras.new("cam")
cam_data.lens = 55
cam = bpy.data.objects.new("cam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam


def shoot(stem, points, width, height, views=(("front", Vector((0.0, -1.0, 0.05))),
                                             ("side", Vector((-1.0, 0.0, 0.05))),
                                             ("three_quarter", Vector((-0.85, -0.85, 0.22))))):
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    low, high = bounds_of(points)
    centre = Vector([(low[i] + high[i]) / 2 for i in range(3)])
    reach = max(high[i] - low[i] for i in range(3))
    for view, direction in views:
        cam.location = centre + direction.normalized() * reach * 1.85
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        path = os.path.join(OUT, "%s-%s.png" % (stem, view))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        print("RENDERED %s" % path)


# ------------------------------------------------------------------ isolation

body = bpy.data.objects.get(opts.body)
if body is None:
    raise SystemExit("body %r not found" % opts.body)

keep = {body.name} | set(garments)
hidden = []
for obj in bpy.data.objects:
    if obj.type in ("MESH", "ARMATURE") and obj.name not in keep and not obj.hide_render:
        obj.hide_render = True
        hidden.append(obj)
print("HID %d objects, kept %s" % (len(hidden), sorted(keep)))

body_points = evaluated_points(body)
garment_points = {}
for g in garments:
    o = bpy.data.objects.get(g)
    if o is None:
        print("MISSING GARMENT %s" % g)
        continue
    pts = evaluated_points(o)
    garment_points[g] = pts
    low, high = bounds_of(pts)
    print("GARMENT %-12s world x %+.3f..%+.3f  y %+.3f..%+.3f  z %+.3f..%+.3f  size=(%.3f, %.3f, %.3f)"
          % (g, low[0], high[0], low[1], high[1], low[2], high[2],
             high[0] - low[0], high[1] - low[1], high[2] - low[2]))

all_points = list(body_points)
for pts in garment_points.values():
    all_points.extend(pts)

# ---------------------------------------------------------------- overview: body + parked clothes
shoot("parked-overview", all_points, opts.res, int(opts.res * 1.25))

# ---------------------------------------------------------------- each garment alone, solo
if opts.solo:
    for g, pts in garment_points.items():
        others = [o for o in bpy.data.objects
                  if o.type == "MESH" and o.name != g and not o.hide_render]
        for o in others:
            o.hide_render = True
        shoot("solo-%s" % g, pts, 520, 520,
              views=(("front", Vector((0.0, -1.0, 0.05))),
                     ("right", Vector((1.0, 0.0, 0.05)))))
        for o in others:
            o.hide_render = False
        print("SOLO DONE %s" % g)

# ---------------------------------------------------------------- body alone (for reference)
for o in bpy.data.objects:
    if o.type == "MESH" and o.name != body.name and not o.hide_render:
        o.hide_render = True
shoot("body-only", body_points, 520, 700,
      views=(("front", Vector((0.0, -1.0, 0.05))),
             ("side", Vector((-1.0, 0.0, 0.05)))))
print("DONE_RENDER_CLOTHES_STATE")
