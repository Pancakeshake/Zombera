"""Render orthographic front and side views of the body in a .blend.

Uses the Workbench engine with MATERIAL colour so it needs no lighting rig and runs
headless in a second or two. Meant as a sanity check that matches what the numbers claim --
several wrong conclusions in this investigation came from trusting a measurement whose
instrument was broken, and a render is the cheapest way to catch a gross error.

Usage:
  blender --background --factory-startup --python AgentScripts\render_body_views.py \
      -- <file.blend> --out <dir> [--hide Shirt_Real] [--size 900] [--tag name]
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
raw = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="render_body_views")
p.add_argument("file")
p.add_argument("--out", required=True)
p.add_argument("--hide", default="", help="comma-separated meshes to hide")
p.add_argument("--only", default="", help="comma-separated meshes to keep visible")
p.add_argument("--size", type=int, default=900)
p.add_argument("--tag", default="view")
p.add_argument("--engine", default="workbench", choices=["workbench", "eevee", "cycles"],
               help="workbench is fast but shows the VIEWPORT colour, not textures; use eevee "
                    "or cycles to actually see a baked material")
p.add_argument("--samples", type=int, default=48)
opts = p.parse_args(raw)

bpy.ops.wm.open_mainfile(filepath=opts.file)

hide = {n.strip() for n in opts.hide.split(",") if n.strip()}
only = {n.strip() for n in opts.only.split(",") if n.strip()}
for o in bpy.data.objects:
    if o.type != "MESH":
        continue
    if only:
        o.hide_render = o.name not in only
    elif o.name in hide:
        o.hide_render = True

# Frame every visible mesh.
pts = []
for o in bpy.data.objects:
    if o.type != "MESH" or o.hide_render:
        continue
    pts.extend(o.matrix_world @ v.co for v in o.data.vertices)
if not pts:
    raise SystemExit("nothing visible to render")
lo = Vector((min(p[i] for p in pts) for i in range(3)))
hi = Vector((max(p[i] for p in pts) for i in range(3)))
centre = (lo + hi) / 2.0
span = max((hi - lo).x, (hi - lo).z) * 1.15
print("RENDER bbox %s .. %s  centre=%s span=%.3f"
      % (tuple(round(c, 3) for c in lo), tuple(round(c, 3) for c in hi),
         tuple(round(c, 3) for c in centre), span))

cam_data = bpy.data.cameras.new("ViewCam")
cam_data.type = "ORTHO"
cam_data.ortho_scale = span
cam = bpy.data.objects.new("ViewCam", cam_data)
bpy.context.scene.collection.objects.link(cam)
bpy.context.scene.camera = cam

scene = bpy.context.scene
if opts.engine == "workbench":
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "MATERIAL"
else:
    for name in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE"):
        try:
            scene.render.engine = name
            break
        except TypeError:
            continue
    if opts.engine == "cycles":
        scene.render.engine = "CYCLES"
        scene.cycles.samples = opts.samples
    elif hasattr(scene, "eevee"):
        scene.eevee.taa_render_samples = opts.samples

    # A lit environment, so a textured material is actually visible.
    world = scene.world or bpy.data.worlds.new("RenderWorld")
    scene.world = world
    world.use_nodes = True
    bg = next((n for n in world.node_tree.nodes if n.type == "BACKGROUND"), None)
    if bg:
        bg.inputs[0].default_value = (0.06, 0.07, 0.09, 1.0)
        bg.inputs[1].default_value = 1.0
    key = bpy.data.lights.new("KeyLight", "SUN")
    key.energy = 4.0
    key_obj = bpy.data.objects.new("KeyLight", key)
    scene.collection.objects.link(key_obj)
    key_obj.rotation_euler = (math.radians(58), 0.0, math.radians(35))
    fill = bpy.data.lights.new("FillLight", "SUN")
    fill.energy = 1.5
    fill_obj = bpy.data.objects.new("FillLight", fill)
    scene.collection.objects.link(fill_obj)
    fill_obj.rotation_euler = (math.radians(70), 0.0, math.radians(-140))

scene.render.resolution_x = opts.size
scene.render.resolution_y = opts.size
scene.render.film_transparent = False

views = {
    "front": (0.0, -4.0, 0.0, (math.radians(90), 0.0, 0.0)),
    "side": (4.0, 0.0, 0.0, (math.radians(90), 0.0, math.radians(90))),
    "back": (0.0, 4.0, 0.0, (math.radians(90), 0.0, math.radians(180))),
}

os.makedirs(opts.out, exist_ok=True)
for name, (ox, oy, oz, rot) in views.items():
    cam.location = centre + Vector((ox, oy, oz))
    cam.rotation_euler = rot
    scene.render.filepath = os.path.join(opts.out, "%s-%s.png" % (opts.tag, name))
    bpy.ops.render.render(write_still=True)
    print("RENDER wrote %s" % scene.render.filepath)
print("DONE_RENDER")
