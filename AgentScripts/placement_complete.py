"""THE PLACEMENT, COMPLETED: the shirt placed from the marker pairs, with the residual shown on top.

Same per-region solve as `marker_fit_regions.py` (torso similarity + one per sleeve, blended over the sleeve
axis), now rendered as a finished placement: three views, both marker sets, and a coloured connector per pair so
what the placement achieved and what it cost are visible in the same picture.

    blender -b clothes-fit/build75.blend --python AgentScripts/placement_complete.py
"""
import json
import math
import os

import bpy
import numpy as np
from mathutils import Matrix, Vector

OUT = r"A:\Zombera\clothes-fit\markers\placement-complete.blend"
REPORT = r"A:\Zombera\clothes-fit\markers\placement-complete.txt"
MARKS = r"A:\Zombera\clothes-fit\markers"
GARMENT_JSON = os.path.join(MARKS, "retopo-landmarks.json")
BODY_JSON = os.path.join(MARKS, "body-landmarks.json")
RETOPO_BLEND = r"A:\Zombera\clothes-fit\swat-retopo\padded-armour\Swat Armour_padded.blend"

TORSO = ("neck_front", "neck_back", "upper_back", "lower_back", "pelvis", "chest_L", "chest_R",
         "armpit_L", "armpit_R")
SLEEVE = ("shoulder", "upper_arm", "elbow", "forearm", "wrist")
SLEEVE_RADIUS = 0.105
SLEEVE_FADE = 0.075
BALL_R = 0.012
LINE_R = 0.0022

GREEN = (0.15, 1.00, 0.30, 1.0)
AMBER = (1.00, 0.70, 0.10, 1.0)
RED = (1.00, 0.15, 0.15, 1.0)

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def umeyama(points, targets):
    p = np.array(points, dtype=float)
    q = np.array(targets, dtype=float)
    count = len(p)
    mu_p, mu_q = p.mean(axis=0), q.mean(axis=0)
    pc, qc = p - mu_p, q - mu_q
    h = pc.T @ qc / count
    u, s, vt = np.linalg.svd(h)
    flip = np.sign(np.linalg.det(vt.T @ u.T))
    d = np.diag([1.0, 1.0, flip])
    r = vt.T @ d @ u.T
    scale = np.trace(np.diag(s) @ d) / ((pc ** 2).sum() / count)
    return r, float(scale), mu_q - scale * (r @ mu_p)


def apply(point, r, scale, t):
    return Vector(scale * (r @ np.array([point.x, point.y, point.z])) + t)


def segment_distance(p, a, b):
    ab = b - a
    length = ab.length_squared
    k = 0.0 if length < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / length))
    return (p - (a + ab * k)).length


def material(name, rgba, strength=1.6):
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    for node in list(nodes):
        nodes.remove(node)
    emit = nodes.new("ShaderNodeEmission")
    emit.inputs["Color"].default_value = rgba
    emit.inputs["Strength"].default_value = strength
    out = nodes.new("ShaderNodeOutputMaterial")
    mat.node_tree.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def ball(name, point, rgba, collection):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=BALL_R, location=point, segments=16, ring_count=8)
    obj = bpy.context.active_object
    obj.name = name
    obj.data.materials.append(material("PL_" + name, rgba))
    obj.show_in_front = True
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


def link(name, a, b, rgba, collection):
    length = (b - a).length
    if length < 1e-5:
        return None
    bpy.ops.mesh.primitive_cylinder_add(radius=LINE_R, depth=length, location=(a + b) * 0.5, vertices=8)
    obj = bpy.context.active_object
    obj.name = name
    obj.rotation_euler = (b - a).to_track_quat("Z", "Y").to_euler()
    obj.data.materials.append(material("PLL_" + name, rgba))
    obj.show_in_front = True
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


garment = {k: Vector(v) for k, v in json.load(open(GARMENT_JSON, encoding="utf-8")).items()}
body = {k: Vector(v) for k, v in json.load(open(BODY_JSON, encoding="utf-8")).items()}


def fit(names):
    pairs = [(n, garment[n], body["B_" + n]) for n in names if n in garment and ("B_" + n) in body]
    r, s, t = umeyama([p for _n, p, _q in pairs], [q for _n, _p, q in pairs])
    return pairs, (r, s, t)


torso_pairs, torso = fit(TORSO)
left_pairs, left = fit([n + "_L" for n in SLEEVE])
right_pairs, right = fit([n + "_R" for n in SLEEVE])

say("=" * 88)
say("PLACEMENT COMPLETE  -  torso + two sleeve similarities, blended")
say("=" * 88)
say("torso scale %.4f   sleeve L %.4f   sleeve R %.4f" % (torso[1], left[1], right[1]))

axis_l = (garment["shoulder_L"], garment["wrist_L"])
axis_r = (garment["shoulder_R"], garment["wrist_R"])


def blended(point):
    out = apply(point, *torso)
    for (a, b), transform in ((axis_l, left), (axis_r, right)):
        distance = segment_distance(point, a, b)
        w = min(1.0, max(0.0, (SLEEVE_RADIUS + SLEEVE_FADE - distance) / SLEEVE_FADE))
        w = w * w * (3.0 - 2.0 * w)
        if w > 0.0:
            out = out + (apply(point, *transform) - out) * w
    return out


# ---- the mesh
with bpy.data.libraries.load(RETOPO_BLEND, link=False) as (source, target):
    target.objects = [name for name in source.objects if name == "Swat Armour"]
retopo = target.objects[0]
retopo.name = "Swat Armour_PLACED"
bpy.context.scene.collection.objects.link(retopo)

matrix = retopo.matrix_world.copy()
world = [matrix @ v.co for v in retopo.data.vertices]
inverse = matrix.inverted()
for index, point in enumerate(world):
    retopo.data.vertices[index].co = inverse @ blended(point)
retopo.data.update()

# ---- markers + connectors
collection = bpy.data.collections.new("Placement")
bpy.context.scene.collection.children.link(collection)

say("")
say("%-13s %8s  %s" % ("pair", "gap", "line"))
gaps = []
for name, point in sorted(garment.items()):
    twin = body.get("B_" + name)
    if twin is None:
        continue
    placed = blended(point)
    gap = (placed - twin).length
    gaps.append(gap)
    colour = GREEN if gap <= 0.030 else (AMBER if gap <= 0.100 else RED)
    ball("P_S_" + name, placed, (0.95, 0.45, 1.00, 1.0), collection)
    ball("P_B_" + name, twin, (0.20, 0.70, 1.00, 1.0), collection)
    link("P_L_" + name, placed, twin, colour, collection)
    say("%-13s %7.4f  %s" % (name, gap, "green" if colour == GREEN else ("amber" if colour == AMBER else "red")))

say("")
say("worst %.4f m   mean %.4f m   under 30 mm: %d of %d"
    % (max(gaps), sum(gaps) / len(gaps), sum(1 for g in gaps if g <= 0.030), len(gaps)))

for obj in bpy.data.objects:
    if obj.type in {"MESH", "CURVE"} and obj.name not in ("UMA_Human_Male", retopo.name) \
            and not obj.name.startswith(("P_S_", "P_B_", "P_L_")):
        obj.hide_viewport = True
        obj.hide_render = True

# ---- render
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 32
scene.cycles.use_denoising = True
world_data = scene.world or bpy.data.worlds.new("World")
scene.world = world_data
world_data.use_nodes = True
world_data.node_tree.nodes["Background"].inputs[0].default_value = (0.13, 0.13, 0.15, 1.0)
world_data.node_tree.nodes["Background"].inputs[1].default_value = 0.8

camera = bpy.data.cameras.new("PLCAM")
camera.type = "ORTHO"
cam = bpy.data.objects.new("PLCAM", camera)
scene.collection.objects.link(cam)
scene.camera = cam
for name, energy, rot in (("PLKEY", 3.4, (55, 0, 35)), ("PLFILL", 1.5, (70, 0, -140))):
    light = bpy.data.lights.new(name, "SUN")
    light.energy = energy
    obj = bpy.data.objects.new(name, light)
    scene.collection.objects.link(obj)
    obj.rotation_euler = tuple(math.radians(v) for v in rot)

body_obj = bpy.data.objects["UMA_Human_Male"]
pts = [body_obj.matrix_world @ v.co for v in body_obj.data.vertices]
low = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
high = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
centre = (low + high) * 0.5
span = high - low
scene.render.resolution_x, scene.render.resolution_y = 760, 880
for name, direction in (("front", Vector((0, -1, 0))), ("three_quarter", Vector((0.7, -0.7, 0.1))),
                        ("back", Vector((0, 1, 0)))):
    cam.location = centre + direction.normalized() * (max(span) * 3)
    cam.data.ortho_scale = max(span.x / (760 / 880), span.z) * 1.10
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(MARKS, "placement-%s.png" % name)
    bpy.ops.render.render(write_still=True)
    say("RENDER %s" % scene.render.filepath)

bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("SAVED %s" % OUT)
open(REPORT, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print("DONE", flush=True)
