"""Save `garment-landmarks.blend`: the fitted shirt with S_ balls, seeded from the user's B_ positions.

The body landmarks are the ones the user moved by hand (read from `body-landmarks.json`); each garment marker
starts at the NEAREST POINT ON THE CLOTH to its body counterpart. That is the correspondence a placement would
use, so it is the right seed - the user then nudges only what the projection got wrong.

Both sets are in the file: `B_` (blue-ish, on the skin) and `S_` (on the shirt), paired by name suffix.

    blender -b clothes-fit/build75.blend --python AgentScripts/garment_landmarks_blend.py
"""
import json
import os

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

OUT = r"A:\Zombera\clothes-fit\markers\garment-landmarks.blend"
REPORT = r"A:\Zombera\clothes-fit\markers\garment-landmarks.txt"
BODY_JSON = r"A:\Zombera\clothes-fit\markers\body-landmarks.json"

GARMENT = "Swat Armour_M"
RIG = "Hips"
BALL_R = 0.020
BODY_BALL_R = 0.018

COLOURS = {
    "head": (0.10, 0.90, 1.00, 1.0),
    "spine": (0.15, 1.00, 0.35, 1.0),
    "arm": (1.00, 0.72, 0.05, 1.0),
    "wrist": (1.00, 1.00, 1.00, 1.0),
    "leg": (0.20, 0.45, 1.00, 1.0),
    "torso": (0.90, 0.30, 1.00, 1.0),
    "armpit": (1.00, 0.35, 0.10, 1.0),
}

# body landmark -> colour group, and whether a shirt counterpart exists. A top has no head, knee or ankle, so
# those three keep their body ball and get no S_ twin; the file says so rather than silently dropping them.
GROUPS = {
    "head": "head", "neck_front": "head", "neck_back": "head",
    "upper_back": "spine", "lower_back": "spine", "pelvis": "spine",
    "shoulder": "arm", "upper_arm": "arm", "elbow": "arm", "forearm": "arm",
    "wrist": "wrist", "knee": "leg", "ankle": "leg",
    "armpit": "armpit", "chest": "torso",
}
NO_SHIRT = ("head", "knee", "ankle")

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def base_of(landmark):
    """`upper_arm_L` -> `upper_arm`. Sides are per-instance; the landmark kind is what picks a colour and decides
    whether a shirt counterpart exists at all."""
    for suffix in ("_L", "_R"):
        if landmark.endswith(suffix):
            return landmark[:-2]
    return landmark


def group_of(landmark):
    return GROUPS[base_of(landmark)]


def material(name, rgba):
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
    emit.inputs["Strength"].default_value = 1.5
    out = nodes.new("ShaderNodeOutputMaterial")
    mat.node_tree.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def ball(name, point, colour, radius, collection):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=radius, location=point, segments=20, ring_count=10)
    obj = bpy.context.active_object
    obj.name = name
    obj.data.name = name
    obj.data.materials.append(material("BALL_" + colour, COLOURS[colour]))
    obj.show_in_front = True
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


def garment_points(obj, rig):
    """Evaluated, mapped through the RIG: the fitted garment's raw mesh is in a 100x space (see the body file)."""
    bpy.context.view_layer.update()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    mesh = obj.evaluated_get(depsgraph).to_mesh()
    matrix = rig.matrix_world.copy()
    points = [matrix @ v.co for v in mesh.vertices]
    polys = [list(p.vertices) for p in mesh.polygons]
    obj.evaluated_get(depsgraph).to_mesh_clear()
    return points, polys


def reveal(obj):
    """Un-exclude the object's collection in the view layer.

    THE PUBLISHED BUILD KEEPS MOST COLLECTIONS EXCLUDED, and an excluded collection does not render at all:
    measured here, `Swat_M` was excluded, so the shirt was invisible in the preview and every S_ ball looked
    like it was floating on the skin.
    """
    layer = bpy.context.view_layer.layer_collection

    def walk(node):
        if node.collection in obj.users_collection:
            node.exclude = False
            node.hide_viewport = False
            return True
        return any(walk(child) for child in node.children)

    walk(layer)


scene = bpy.context.scene
garment = bpy.data.objects[GARMENT]
rig = bpy.data.objects[RIG]
body = bpy.data.objects["UMA_Human_Male"]

points, polys = garment_points(garment, rig)
tree = BVHTree.FromPolygons(points, polys, all_triangles=False)
reveal(garment)
reveal(body)
bpy.context.view_layer.update()
depsgraph = bpy.context.evaluated_depsgraph_get()
body_mesh = body.evaluated_get(depsgraph).to_mesh()
body_points = [body.matrix_world @ v.co for v in body_mesh.vertices]
body_polys = [list(p.vertices) for p in body_mesh.polygons]
body_tree = BVHTree.FromPolygons(body_points, body_polys, all_triangles=False)

body_marks = json.load(open(BODY_JSON, encoding="utf-8"))

garment_collection = bpy.data.collections.new("GarmentLandmarks")
scene.collection.children.link(garment_collection)
body_collection = bpy.data.collections.new("BodyLandmarks")
scene.collection.children.link(body_collection)

say("=" * 92)
say("GARMENT LANDMARKS  -  seeded from the adjusted body landmarks")
say("=" * 92)
say("garment : %s  (%d verts)" % (garment.name, len(garment.data.vertices)))
say("body    : %s  (%d markers read)" % (body.name, len(body_marks)))
say("")
say("%-18s %-26s %-26s %s" % ("pair", "body (yours)", "shirt (projected)", "gap"))

for name in sorted(body_marks):
    landmark = name[2:]
    position = Vector(body_marks[name])
    colour = COLOURS[group_of(landmark)]
    ball(name, position, group_of(landmark), BODY_BALL_R, body_collection)
    if base_of(landmark) in NO_SHIRT:
        continue
    location, normal, _index, _distance = tree.find_nearest(position)
    if location is None:
        say("  %-16s NO CLOTH within reach" % landmark)
        continue
    shirt = location + normal * (BALL_R * 0.55)
    ball("S_" + landmark, shirt, group_of(landmark), BALL_R, garment_collection)
    say("  %-16s (%6.3f,%6.3f,%6.3f)  (%6.3f,%6.3f,%6.3f)  %6.3f"
        % (landmark, position.x, position.y, position.z, shirt.x, shirt.y, shirt.z,
           (shirt - position).length))

# only the body, the armour and the balls stay visible
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj is not body and obj is not garment and not obj.name.startswith("B_") \
            and not obj.name.startswith("S_"):
        obj.hide_viewport = True
        obj.hide_render = True

text = bpy.data.texts.new("README_garment_landmarks")
text.write(
    "GARMENT LANDMARKS - S_ on the shirt, B_ on the body\n"
    "===================================================\n"
    "\n"
    "S_ balls start at the NEAREST POINT ON THE CLOTH to their B_ counterpart, which is the correspondence a\n"
    "placement would use. Move either set; nothing is parented.\n"
    "\n"
    "No S_ twin for head / knee / ankle: a top has no counterpart, so those three are body-only.\n"
    "\n"
    "  cyan    neck front, neck back\n"
    "  green   upper back, lower back, pelvis (hem)\n"
    "  amber   shoulder, upper arm, elbow, forearm\n"
    "  white   wrist (cuff)\n"
    "  violet  chest\n"
    "  orange  armpit\n")

os.makedirs(os.path.dirname(OUT), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("")
say("SAVED %s" % OUT)

with open(REPORT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("DONE", flush=True)
