"""Textured renders of a fitted garment - the same framing as `render_fitted_glove.py`, but lit.

`render_fitted_glove.py` renders in BLENDER_WORKBENCH with `color_type=OBJECT`, so every surface is a flat
grey and the authored albedo never appears. That is the right tool for judging SHAPE, and the wrong one for
judging whether the fit has distorted the texture. This one sets a real engine, adds a three-point rig and
keeps the camera maths identical, so the two are directly comparable.

    blender -b <fitted.blend> --python AgentScripts/render_glove_textured.py -- \
        --object Swat_Gloves_M --body UMA_Human_Male --outdir clothes-fit/build209/tex-shots
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


NAME = opt("--object", "Swat_Gloves_M")
BODY = opt("--body", "UMA_Human_Male")
OUT = bpy.path.abspath(opt("--outdir", "clothes-fit/tex-shots"))
RES = int(opt("--res", "1100"))
os.makedirs(OUT, exist_ok=True)


def reopen():
    """Un-exclude layer collections, or `evaluated_get` returns an undeformed mesh."""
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
for other in bpy.data.objects:
    other.hide_render = other.name not in (NAME, BODY)
bpy.context.view_layer.update()

# shells, so each hand is framed on its own glove
depsgraph = bpy.context.evaluated_depsgraph_get()
ev = ob.evaluated_get(depsgraph)
mesh = ev.to_mesh()
matrix = ev.matrix_world
pts = [matrix @ v.co for v in mesh.vertices]
all_edges = [tuple(e.vertices) for e in mesh.edges]
ev.to_mesh_clear()

parent = list(range(len(pts)))


def find(a):
    while parent[a] != a:
        parent[a] = parent[parent[a]]
        a = parent[a]
    return a


for a, b in all_edges:
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra
groups = {}
for i in range(len(parent)):
    groups.setdefault(find(i), []).append(i)
shells = sorted([g for g in groups.values() if len(g) > 8], key=len, reverse=True)

boxes = []
for shell in shells[:2]:
    cp = [pts[i] for i in shell]
    boxes.append((Vector((min(p.x for p in cp), min(p.y for p in cp), min(p.z for p in cp))),
                  Vector((max(p.x for p in cp), max(p.y for p in cp), max(p.z for p in cp)))))
boxes.sort(key=lambda b: (b[0] + b[1]).x)
print("TEX|shells=%d|sizes=%s" % (len(shells), ["%.3f x %.3f x %.3f" % tuple(b[1] - b[0]) for b in boxes]))

scene = bpy.context.scene
for engine in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES"):
    try:
        scene.render.engine = engine
        break
    except TypeError:
        continue
print("TEX|engine=%s" % scene.render.engine)
if scene.render.engine.startswith("BLENDER_EEVEE") and hasattr(scene, "eevee"):
    scene.eevee.taa_render_samples = 64
elif scene.render.engine == "CYCLES":
    scene.cycles.samples = 64
    scene.cycles.device = "CPU"
scene.render.resolution_x = RES
scene.render.resolution_y = int(RES * 0.8)
scene.render.film_transparent = False
# Standard, not AgX: the question is what the albedo actually looks like, not a filmic grade of it.
scene.view_settings.view_transform = "Standard"

world = scene.world or bpy.data.worlds.new("TexWorld")
scene.world = world
world.use_nodes = True
background = world.node_tree.nodes.get("Background")
if background is not None:
    background.inputs[0].default_value = (0.045, 0.045, 0.05, 1.0)
    background.inputs[1].default_value = 1.0

# three-point rig, sized to the glove so it works for one hand or two
span = max((boxes[-1][1] - boxes[0][0]).length, 0.10)
centre_all = (boxes[0][0] + boxes[-1][1]) * 0.5


def add_sun(name, offset, energy, angle_deg, target):
    """SUN, not AREA: a sun's irradiance does not fall off with distance, so one energy works whether the
    camera is framing one glove or two - which an area light sized to `span` got badly wrong (it blew the
    albedo to white and the skin to magenta)."""
    data = bpy.data.lights.new(name, "SUN")
    data.energy = energy
    data.angle = math.radians(angle_deg)
    light = bpy.data.objects.new(name, data)
    scene.collection.objects.link(light)
    light.location = target + Vector(offset) * span
    direction = (target - light.location).normalized()
    light.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    return light


add_sun("Key", (0.9, -1.1, 1.2), 2.6, 12.0, centre_all)
add_sun("Fill", (-1.2, -0.9, 0.25), 0.9, 25.0, centre_all)
add_sun("Rim", (0.15, 1.4, 0.9), 1.6, 18.0, centre_all)

cam_data = bpy.data.cameras.new("TexCam")
cam_data.type = "ORTHO"
cam = bpy.data.objects.new("TexCam", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam


def shoot(name, loc, rot, scale):
    cam.location = loc
    cam.rotation_euler = rot
    cam_data.ortho_scale = scale
    scene.render.filepath = os.path.join(OUT, name)
    bpy.ops.render.render(write_still=True)
    print("TEX|%s" % scene.render.filepath)


# where the fingers point, for the close-up: wrist -> middle fingertip on the rig that owns this garment
finger_centre = None
rig = ob.parent if ob.parent is not None and ob.parent.type == "ARMATURE" else None
if rig is not None:
    hand = next((b for b in rig.pose.bones if b.name.endswith("Hand")), None)
    tip = next((b for b in rig.pose.bones if "HandFinger03_03" in b.name), None)
    if hand is not None and tip is not None:
        wrist = rig.matrix_world @ hand.head
        fingertip = rig.matrix_world @ tip.tail
        finger_centre = wrist.lerp(fingertip, 0.72)

for k, (lo, hi) in enumerate(boxes):
    tag = ("left", "right")[k] if len(boxes) == 2 else "solo"
    c = (lo + hi) * 0.5
    view_span = max((hi - lo).x, (hi - lo).y, (hi - lo).z) * 1.9
    shoot("%s-front.png" % tag, (c.x, c.y - 0.7, c.z), (1.5708, 0.0, 0.0), view_span)
    shoot("%s-top.png" % tag, (c.x, c.y, c.z + 0.7), (0.0, 0.0, 0.0), view_span)
    trio = (c.x + 0.55, c.y - 0.62, c.z + 0.32)
    direction = (c - Vector(trio)).normalized()
    shoot("%s-34.png" % tag, trio, direction.to_track_quat("-Z", "Y").to_euler(), view_span * 0.95)
    if finger_centre is not None:
        shoot("%s-digits.png" % tag, (finger_centre.x, finger_centre.y - 0.7, finger_centre.z),
              (1.5708, 0.0, 0.0), 0.115)

all_lo = Vector((min(b[0].x for b in boxes), min(b[0].y for b in boxes), min(b[0].z for b in boxes)))
all_hi = Vector((max(b[1].x for b in boxes), max(b[1].y for b in boxes), max(b[1].z for b in boxes)))
c = (all_lo + all_hi) * 0.5
shoot("both-34.png", (c.x + 0.7, c.y - 0.8, c.z + 0.4),
      (c - Vector((c.x + 0.7, c.y - 0.8, c.z + 0.4))).normalized().to_track_quat("-Z", "Y").to_euler(),
      max((all_hi - all_lo).x, 0.6) * 1.5)
print("TEX_END")
