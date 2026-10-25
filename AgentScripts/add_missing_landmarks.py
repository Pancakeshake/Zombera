"""ADD armpit / chest / neck-front / neck-back markers to the blend the user has already adjusted.

THE EDITS IN THAT FILE ARE THE POINT OF IT, so nothing is rebuilt: the current `B_*` objects are read, kept
exactly where they are, and only the new balls are created. `B_neck` is replaced by `B_neck_front` (seeded at the
existing position) and `B_neck_back`.

    blender -b clothes-fit/markers/body-landmarks.blend --python AgentScripts/add_missing_landmarks.py
"""
import os

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

BALL_R = 0.025
OUT = r"A:\Zombera\clothes-fit\markers\body-landmarks.blend"
REPORT = r"A:\Zombera\clothes-fit\markers\body-landmarks.txt"

COLOURS = {
    "head": (0.10, 0.90, 1.00, 1.0),
    "spine": (0.15, 1.00, 0.35, 1.0),
    "arm": (1.00, 0.72, 0.05, 1.0),
    "wrist": (1.00, 1.00, 1.00, 1.0),
    "leg": (0.20, 0.45, 1.00, 1.0),
    "torso": (0.90, 0.30, 1.00, 1.0),
    "armpit": (1.00, 0.35, 0.10, 1.0),
}

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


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


def ball(name, point, colour, collection):
    existing = bpy.data.objects.get(name)
    if existing is not None:
        existing.location = point
        existing.data.materials.clear()
        existing.data.materials.append(material("BALL_" + colour, COLOURS[colour]))
        return existing
    bpy.ops.mesh.primitive_uv_sphere_add(radius=BALL_R, location=point, segments=24, ring_count=12)
    obj = bpy.context.active_object
    obj.name = name
    obj.data.name = name
    obj.data.materials.append(material("BALL_" + colour, COLOURS[colour]))
    obj.show_in_front = True
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


def segment_distance(p, a, b):
    ab = b - a
    length = ab.length_squared
    t = 0.0 if length < 1e-12 else max(0.0, min(1.0, (p - a).dot(ab) / length))
    return (p - (a + ab * t)).length


scene = bpy.context.scene
rig = bpy.data.objects["Hips"]
body = bpy.data.objects["UMA_Human_Male"]
collection = bpy.data.collections["BodyLandmarks"]
bones = rig.data.bones
matrix = rig.matrix_world

bpy.context.view_layer.update()
depsgraph = bpy.context.evaluated_depsgraph_get()
mesh = body.evaluated_get(depsgraph).to_mesh()
verts = [body.matrix_world @ v.co for v in mesh.vertices]
polys = [list(p.vertices) for p in mesh.polygons]
tree = BVHTree.FromPolygons(verts, polys, all_triangles=False)


def head(name):
    return matrix @ bones[name].head_local


def cast(point, direction):
    direction = Vector(direction).normalized()
    location, _n, _i, _d = tree.ray_cast(point.copy(), direction, 1.0)
    if location is None:
        location, normal, _i, _d = tree.find_nearest(point)
        if location is None:
            return point
        return location + normal * (BALL_R * 0.6)
    return location + direction * (BALL_R * 0.45)


centre_x = (head("LeftUpLeg").x + head("RightUpLeg").x) * 0.5
say("=" * 88)
say("ADD  armpit L/R, chest L/R, neck front/back   (existing markers untouched)")
say("=" * 88)

old_neck = bpy.data.objects.get("B_neck")
neck_seed = old_neck.location.copy() if old_neck is not None else cast(head("Neck"), (0.0, -1.0, 0.0))
if old_neck is not None:
    bpy.data.objects.remove(old_neck, do_unlink=True)
    say("removed B_neck (replaced by B_neck_front / B_neck_back, front seeded at its position)")

added = []
added.append(("B_neck_front", neck_seed, "head"))
added.append(("B_neck_back", cast(head("Neck"), (0.0, 1.0, 0.0)), "head"))

for side in ("L", "R"):
    upper = "Left" if side == "L" else "Right"
    sign = 1.0 if side == "L" else -1.0
    shoulder = head(upper + "Arm")
    elbow = head(upper + "ForeArm")

    # ARMPIT: the crease where the arm meets the torso, found by projecting a point INSIDE the gap between them.
    # Two earlier rules failed and both are recorded: the lowest body vertex near the arm axis landed under the ARM
    # (x 0.3666), and an inboard ray_cast from the arm axis passed straight through the body to the FAR arm
    # (-0.3546) because a ray starting inside a closed mesh does not register the inner wall.
    seed = shoulder + (elbow - shoulder) * 0.20
    location, normal, _i, _d = tree.find_nearest(seed + Vector((-sign * 0.06, 0.0, 0.0)))
    armpit = (location + normal * (BALL_R * 0.5)) if location is not None else seed
    added.append(("B_armpit_" + side, armpit, "armpit"))

    # CHEST: UMA's own breast bones are on the chest for either sex, so their midpoint is the pectoral point.
    outer = bones.get(upper + "OuterBreast")
    inner = bones.get(upper + "InnerBreast")
    if outer is not None and inner is not None:
        seed = (matrix @ outer.head_local + matrix @ inner.head_local) * 0.5
    else:
        seed = head("Spine1") + Vector((sign * 0.10, 0.0, -0.06))
    added.append(("B_chest_" + side, cast(seed, (0.0, -1.0, 0.0)), "torso"))

for name, point, colour in added:
    ball(name, point, colour, collection)
    say("  %-16s (%.4f, %.4f, %.4f)   %s" % (name, point.x, point.y, point.z, colour))

say("")
say("now %d markers in 'BodyLandmarks'" % len(collection.objects))

bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("SAVED %s" % OUT)

with open(REPORT, "a", encoding="utf-8") as handle:
    handle.write("\n" + "\n".join(lines) + "\n")
print("DONE", flush=True)
