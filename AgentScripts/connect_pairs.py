"""CONNECT the body landmarks to the shirt landmarks: one line per pair, coloured by how far apart they land.

The shirt is placed by the best single similarity over the 19 pairs (computed here, not copied), so the lines are
the residual field itself: a short green line means the pair agrees under that placement, a long red one means the
shirt cannot reach the body there with any one transform. That is the map of where a per-region correction is
needed.

Writes `connect.blend` (body + placed shirt + both marker sets + connector lines) and `pairs.json`.

    blender -b clothes-fit/build75.blend --python AgentScripts/connect_pairs.py
"""
import json
import math
import os

import bpy
import numpy as np
from mathutils import Matrix, Vector

OUT = r"A:\Zombera\clothes-fit\markers\connect.blend"
PAIRS_JSON = r"A:\Zombera\clothes-fit\markers\pairs.json"
REPORT = r"A:\Zombera\clothes-fit\markers\connect.txt"
GARMENT_JSON = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.json"
BODY_JSON = r"A:\Zombera\clothes-fit\markers\body-landmarks.json"
RETOPO_BLEND = r"A:\Zombera\clothes-fit\swat-retopo\padded-armour\Swat Armour_padded.blend"

MARKS = r"A:\Zombera\clothes-fit\markers"
BALL_R = 0.014
LINE_R = 0.0025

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
    t = mu_q - scale * (r @ mu_p)
    return r, float(scale), t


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
    obj.data.materials.append(material("CONN_" + name.split("_")[0], rgba))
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
    obj.data.materials.append(material("CONNL_" + name.split("_")[0], rgba))
    obj.show_in_front = True
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


garment = {k: Vector(v) for k, v in json.load(open(GARMENT_JSON, encoding="utf-8")).items()}
body = {k: Vector(v) for k, v in json.load(open(BODY_JSON, encoding="utf-8")).items()}

pairs = [(name, point, body["B_" + name]) for name, point in sorted(garment.items()) if ("B_" + name) in body]
r, scale, t = umeyama([p for _n, p, _q in pairs], [q for _n, _p, q in pairs])

say("=" * 92)
say("CONNECT  -  %d pairs, shirt placed by one similarity" % len(pairs))
say("=" * 92)
say("scale %.4f   translation (%.4f, %.4f, %.4f)" % (scale, t[0], t[1], t[2]))
say("")

# ---- the shirt, placed by that similarity
with bpy.data.libraries.load(RETOPO_BLEND, link=False) as (source, target):
    target.objects = [name for name in source.objects if name == "Swat Armour"]
retopo = target.objects[0]
retopo.name = "Swat Armour_CONNECT"
bpy.context.scene.collection.objects.link(retopo)

transform = (Matrix.Translation(Vector(t))
             @ Matrix([list(map(float, row)) for row in r]).to_4x4()
             @ Matrix.Scale(float(scale), 4))
retopo.matrix_world = transform @ retopo.matrix_world

collection = bpy.data.collections.new("Connectors")
bpy.context.scene.collection.children.link(collection)

body_collection = bpy.data.collections.new("BodyLandmarks_connect")
bpy.context.scene.collection.children.link(body_collection)
shirt_collection = bpy.data.collections.new("ShirtLandmarks_connect")
bpy.context.scene.collection.children.link(shirt_collection)

GREEN = (0.15, 1.00, 0.30, 1.0)
AMBER = (1.00, 0.70, 0.10, 1.0)
RED = (1.00, 0.15, 0.15, 1.0)

table = {}
say("%-13s %-22s %-22s %8s  %s" % ("pair", "shirt marker (placed)", "body marker", "gap", "line"))
for name, point, twin in pairs:
    placed = Vector(scale * (r @ np.array([point.x, point.y, point.z])) + t)
    gap = (placed - twin).length
    colour, word = ((GREEN, "green") if gap <= 0.030 else
                    (AMBER, "amber") if gap <= 0.100 else (RED, "red"))
    ball("C_S_" + name, placed, (0.95, 0.45, 1.00, 1.0), shirt_collection)
    ball("C_B_" + name, twin, (0.20, 0.70, 1.00, 1.0), body_collection)
    link("L_" + name, placed, twin, colour, collection)
    table[name] = {"shirt": [round(v, 5) for v in placed], "body": [round(v, 5) for v in twin],
                   "gap": round(gap, 5), "line": word}
    say("%-13s (%7.4f,%7.4f,%7.4f) (%7.4f,%7.4f,%7.4f) %7.4f  %s"
        % (name, placed.x, placed.y, placed.z, twin.x, twin.y, twin.z, gap, word))

open(PAIRS_JSON, "w", encoding="utf-8").write(json.dumps(table, indent=2, sort_keys=True))
say("")
say("wrote %s" % PAIRS_JSON)

# only the body, the shirt and the connectors stay visible
keep = {"UMA_Human_Male", retopo.name}
for obj in bpy.data.objects:
    if obj.type in {"MESH", "CURVE"} and obj.name not in keep and not obj.name.startswith(("C_S_", "C_B_", "L_")):
        obj.hide_viewport = True
        obj.hide_render = True

# ---- camera, lights, two views
scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 24
scene.cycles.use_denoising = True
world = scene.world or bpy.data.worlds.new("World")
scene.world = world
world.use_nodes = True
world.node_tree.nodes["Background"].inputs[0].default_value = (0.12, 0.12, 0.14, 1.0)
world.node_tree.nodes["Background"].inputs[1].default_value = 0.75
camera = bpy.data.cameras.new("CONN_CAM")
camera.type = "ORTHO"
cam = bpy.data.objects.new("CONN_CAM", camera)
scene.collection.objects.link(cam)
scene.camera = cam
for name, energy, rot in (("CONN_KEY", 3.2, (55, 0, 35)), ("CONN_FILL", 1.4, (70, 0, -140))):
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
scene.render.resolution_x, scene.render.resolution_y = 720, 820
for name, direction in (("front", Vector((0, -1, 0))), ("side", Vector((1, 0, 0)))):
    cam.location = centre + direction.normalized() * (max(span) * 3)
    cam.data.ortho_scale = max(span.x / (720 / 820), span.z) * 1.10
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = os.path.join(MARKS, "connect-%s.png" % name)
    bpy.ops.render.render(write_still=True)
    say("RENDER %s" % scene.render.filepath)

bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("SAVED %s" % OUT)
open(REPORT, "w", encoding="utf-8").write("\n".join(lines) + "\n")
print("DONE", flush=True)
