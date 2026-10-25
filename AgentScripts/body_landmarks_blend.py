"""Save `body-landmarks.blend`: the UMA body with COLOURED BALL markers on its anatomical landmarks.

Balls, not empties, and no cloth in the way: every garment object is hidden in the viewport, so the body is
bare and each marker is a solid emissive sphere you can grab. They are separate objects (nothing parented),
named `B_<landmark>`, grouped by colour:

    cyan    head / neck
    green   spine: upper back, lower back, pelvis
    amber   arm: shoulder, upper arm, elbow, forearm
    magenta wrist
    blue    leg: knee, ankle

    blender -b clothes-fit/build75.blend --python AgentScripts/body_landmarks_blend.py
"""
import math
import os

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

OUT = r"A:\Zombera\clothes-fit\markers\body-landmarks.blend"
REPORT = r"A:\Zombera\clothes-fit\markers\body-landmarks.txt"
RIG = "Hips"
BODY = "UMA_Human_Male"
BALL_R = 0.025

COLOURS = {
    "head": (0.10, 0.90, 1.00, 1.0),
    "spine": (0.15, 1.00, 0.35, 1.0),
    "arm": (1.00, 0.72, 0.05, 1.0),
    "wrist": (1.00, 1.00, 1.00, 1.0),
    "leg": (0.20, 0.45, 1.00, 1.0),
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


def ball(name, point, colour):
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


scene = bpy.context.scene
rig = bpy.data.objects.get(RIG)
body = bpy.data.objects.get(BODY)
if rig is None or body is None:
    raise SystemExit("need %r and %r in %s" % (RIG, BODY, bpy.data.filepath))

collection = bpy.data.collections.new("BodyLandmarks")
scene.collection.children.link(collection)

bones = rig.data.bones
matrix = rig.matrix_world


def head(name):
    return matrix @ bones[name].head_local


def tail(name):
    return matrix @ bones[name].tail_local


points = [
    ("B_head", head("Head"), "head", (0.0, -1.0, 0.0)),
    ("B_neck", head("Neck"), "head", (0.0, -1.0, 0.0)),
    ("B_upper_back", head("Spine1"), "spine", (0.0, 1.0, 0.0)),
    ("B_lower_back", head("LowerBack"), "spine", (0.0, 1.0, 0.0)),
    ("B_pelvis", (head("LeftUpLeg") + head("RightUpLeg")) * 0.5, "spine", (0.0, 1.0, 0.0)),
]
for side in ("L", "R"):
    upper = "Left" if side == "L" else "Right"
    outward = (1.0, 0.0, 0.0) if side == "L" else (-1.0, 0.0, 0.0)
    shoulder = head(upper + "Arm")
    elbow = head(upper + "ForeArm")
    wrist = head(upper + "Hand")
    knee = head(upper + "Leg")
    ankle = head(upper + "Foot")
    points += [
        ("B_shoulder_" + side, shoulder, "arm", outward),
        ("B_upper_arm_" + side, (shoulder + elbow) * 0.5, "arm", outward),
        ("B_elbow_" + side, elbow, "arm", outward),
        ("B_forearm_" + side, (elbow + wrist) * 0.5, "arm", outward),
        ("B_wrist_" + side, wrist, "wrist", outward),
        ("B_knee_" + side, knee, "leg", outward),
        ("B_ankle_" + side, ankle, "leg", outward),
]

say("=" * 88)
say("BODY LANDMARKS  -  coloured balls, bare body")
say("=" * 88)
say("rig  : %s  (%d bones)" % (rig.name, len(bones)))
say("body : %s  (%d verts)" % (body.name, len(body.data.vertices)))
say("")

# THE BALLS SIT ON THE SKIN, NOT ON THE BONE. A joint's head is INSIDE the body, so a ball placed there is buried:
# measured on the first pass, only the two elbows showed in a render. Each landmark is projected to the nearest
# point on the evaluated body surface and lifted clear by a third of its radius.
bpy.context.view_layer.update()
depsgraph = bpy.context.evaluated_depsgraph_get()
body_mesh = body.evaluated_get(depsgraph).to_mesh()
verts = [body.matrix_world @ v.co for v in body_mesh.vertices]
polys = [list(p.vertices) for p in body_mesh.polygons]
tree = BVHTree.FromPolygons(verts, polys, all_triangles=False)


def on_skin(point, direction):
    """The skin point in `direction` from the bone, not the nearest surface point.

    NEAREST IS NOT ANATOMICAL. A spine bone sits inside the torso, and the nearest surface to `LowerBack` is the
    FRONT of the pelvis: measured on the first projection, lower back and pelvis both landed at z 0.9326 - a 14 cm
    drop, on the wrong side of the body. A ray outward along the bone's own side hits the surface that landmark
    names.
    """
    direction = Vector(direction).normalized()
    # FROM INSIDE THE BODY OUTWARD. Starting 0.20 m outside and casting inward hits the FAR wall first: measured,
    # that put the head and neck markers on the back of the skull and the upper-back marker on the chest.
    location, _normal, _index, _distance = tree.ray_cast(point.copy(), direction, 1.0)
    if location is None:
        location, normal, _index, _distance = tree.find_nearest(point)
        if location is None:
            return point
        return location + normal * (BALL_R * 0.6)
    return location + direction * (BALL_R * 0.45)


for name, point, colour, direction in points:
    skin = on_skin(point, direction)
    ball(name, skin, colour)
    say("  %-16s bone (%.4f, %.4f, %.4f)  -> skin (%.4f, %.4f, %.4f)   %s"
        % (name, point.x, point.y, point.z, skin.x, skin.y, skin.z, colour))

# strip the cloth out of the viewport so the body and its markers read cleanly
hidden = 0
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj is not body and not obj.name.startswith("B_"):
        obj.hide_viewport = True
        obj.hide_render = True
        hidden += 1
say("")
say("hidden %d garment/prop mesh(es); body + %d marker ball(s) left visible" % (hidden, len(points)))

text = bpy.data.texts.new("README_body_landmarks")
text.write(
    "BODY LANDMARKS - coloured balls on the UMA body\n"
    "===============================================\n"
    "\n"
    "Every marker is a separate mesh sphere (radius %.3f m), emissive, shown in front, nothing parented:\n"
    "moving one is a pure translation. Garment meshes are hidden in this file.\n"
    "\n"
    "  cyan    B_head, B_neck\n"
    "  green   B_upper_back (Spine1), B_lower_back (LowerBack), B_pelvis (hip joints' midpoint)\n"
    "  amber   B_shoulder, B_upper_arm, B_elbow, B_forearm  (per side)\n"
    "  magenta B_wrist (Hand bone head)\n"
    "  blue    B_knee, B_ankle  (per side)\n"
    "\n"
    "upper_arm and forearm are the MIDPOINTS of their two bones; the rest are bone heads.\n"
    % BALL_R)

os.makedirs(os.path.dirname(OUT), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("")
say("SAVED %s" % OUT)

with open(REPORT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("DONE", flush=True)

