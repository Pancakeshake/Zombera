"""Save `retopo-landmarks.blend`: balls on the RETOPO+UV shirt, before weighting and placement.

This is the state the fit consumes: `<Item>` in the padded source blend, quad-retopo'd, UV'd and padded, and not
yet touched by the placer, the weight transfer or the sleeve map. The markers are geometric (there is no body in
this file to project against), and the ones that are genuinely approximate are called out in the report and in a
README block inside the blend.

    blender -b clothes-fit/swat-retopo/padded-armour/Swat Armour_padded.blend \
        --python AgentScripts/retopo_landmarks_blend.py
"""
import os

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

OUT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.blend"
REPORT = r"A:\Zombera\clothes-fit\markers\retopo-landmarks.txt"
OBJECT = "Swat Armour"
BALL_R = 0.012

COLOURS = {
    "head": (0.10, 0.90, 1.00, 1.0),
    "spine": (0.15, 1.00, 0.35, 1.0),
    "arm": (1.00, 0.72, 0.05, 1.0),
    "wrist": (1.00, 1.00, 1.00, 1.0),
    "torso": (0.90, 0.30, 1.00, 1.0),
    "armpit": (1.00, 0.35, 0.10, 1.0),
}

HEM_BAND = 0.030
CUFF_BAND = 0.030
CUFF_OUTBOARD = 0.28
SHOULDER_INBOARD = 0.13
SHOULDER_OUTBOARD = 0.28
NECK_CENTRE = 0.09
UPPER_BACK = 0.72
LOWER_BACK = 0.42
CHEST = 0.64
ARM_STATIONS = (("upper_arm", 0.32), ("elbow", 0.50), ("forearm", 0.70))

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def world_points(obj):
    matrix = obj.matrix_world.copy()
    return [matrix @ v.co for v in obj.data.vertices]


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
    emit.inputs["Strength"].default_value = 1.6
    out = nodes.new("ShaderNodeOutputMaterial")
    mat.node_tree.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def ball(name, point, colour):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=BALL_R, location=point, segments=20, ring_count=10)
    obj = bpy.context.active_object
    obj.name = name
    obj.data.name = name
    obj.data.materials.append(material("BALL_" + colour, COLOURS[colour]))
    obj.show_in_front = True
    for old in list(obj.users_collection):
        old.objects.unlink(obj)
    collection.objects.link(obj)
    return obj


def group(points, target, reach=0.030):
    near = [p for p in points if (p - target).length <= reach]
    if not near:
        return target
    centre = Vector((0.0, 0.0, 0.0))
    for p in near:
        centre += p
    return centre / len(near)


obj = bpy.data.objects.get(OBJECT)
if obj is None:
    raise SystemExit("no %r in %s" % (OBJECT, bpy.data.filepath))

points = world_points(obj)
low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
middle = (low.x + high.x) / 2.0
depth = (low.y + high.y) / 2.0
height = high.z - low.z

# HIDE THE CLOTH THAT IS NOT THE RETOPO - BEFORE THE MARKERS EXIST. Run after them, this loop hid the balls too:
# measured, the first save rendered a clean shirt with no markers at all.
for other in bpy.data.objects:
    if other.type == "MESH" and other is not obj:
        other.hide_viewport = True
        other.hide_render = True
collection = bpy.data.collections.new("GarmentLandmarks")
bpy.context.scene.collection.children.link(collection)

tree = BVHTree.FromPolygons(points, [list(p.vertices) for p in obj.data.polygons], all_triangles=False)


def on_surface(target):
    location, normal, _index, _distance = tree.find_nearest(target)
    if location is None:
        return target
    return location + normal * (BALL_R * 0.6)


say("=" * 92)
say("RETOPO LANDMARKS  -  %s, before weighting and placement" % obj.name)
say("=" * 92)
say("verts %d  faces %d   bbox x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
    % (len(obj.data.vertices), len(obj.data.polygons), low.x, high.x, low.y, high.y, low.z, high.z))
say("")

marks = {}

hem = [p for p in points if p.z <= low.z + HEM_BAND]
marks["hem"] = ("spine", sum(hem, Vector()) / len(hem), "lowest 3 cm, centroid")

near_neck = [p for p in points if abs(p.x - middle) <= NECK_CENTRE]
rim = group(points, max(near_neck, key=lambda p: p.z))
# FRONT AND BACK OF THE COLLAR ARE THE OPENING'S TWO WALLS. Neither the rim centroid nor a horizontal ray works
# here: the centroid sits behind the neck (y +0.07), and a ray at rim height leaves through the open collar. The
# nearest vertex to the centre line in the collar band, front-most and back-most, does work.
collar = [p for p in points if p.z >= high.z - 0.15 and abs(p.x - middle) <= 0.10]
if collar:
    marks["neck_front"] = ("head", min(collar, key=lambda p: p.y), "collar opening, front wall")
    marks["neck_back"] = ("head", max(collar, key=lambda p: p.y), "collar opening, back wall")
else:
    marks["neck_front"] = ("head", rim + Vector((0.0, -0.012, 0.0)), "top rim nudged (no collar band)")
    marks["neck_back"] = ("head", rim + Vector((0.0, 0.012, 0.0)), "top rim nudged (no collar band)")

for label, fraction in (("upper_back", UPPER_BACK), ("lower_back", LOWER_BACK)):
    band = [p for p in points
            if abs(p.z - (low.z + height * fraction)) <= 0.03 and abs(p.x - middle) <= 0.10]
    if not band:
        band = [p for p in points if abs(p.z - (low.z + height * fraction)) <= 0.03]
    marks[label] = ("spine", on_surface(max(band, key=lambda p: p.y)), "back-most vertex at %.0f%% height"
                    % (100 * fraction))

for side, sign in (("L", +1.0), ("R", -1.0)):
    outboard = [p for p in points if (p.x - middle) * sign >= CUFF_OUTBOARD]
    tip = min(outboard, key=lambda p: p.z)
    cuff = [p for p in outboard if (p - tip).length <= CUFF_BAND]
    wrist = sum(cuff, Vector()) / len(cuff)
    marks["wrist_" + side] = ("wrist", wrist, "lowest outboard point (the cuff)")

    crest = [p for p in points
             if SHOULDER_INBOARD <= (p.x - middle) * sign <= SHOULDER_OUTBOARD
             and abs(p.y - depth) <= 0.10]
    shoulder = group(points, max(crest, key=lambda p: p.z))
    marks["shoulder_" + side] = ("arm", shoulder, "shoulder crest")

    chord = wrist - shoulder
    for label, fraction in ARM_STATIONS:
        anchor = shoulder + chord * fraction
        band = [p for p in points
                if abs(p.z - anchor.z) <= 0.025 and (p.x - middle) * sign >= SHOULDER_INBOARD]
        outer = max(band, key=lambda p: (p.x - middle) * sign) if band else anchor
        marks[label + "_" + side] = ("arm", group(points, outer), "outer sleeve face at %.0f%% of the chord"
                                     % (100 * fraction))

    # ARMPIT: the crease between sleeve and torso, approximated by a seed just inboard and below the shoulder
    # crest and projected onto the surface. The least certain of the set - move it first.
    seed = shoulder + Vector((-sign * 0.055, 0.0, -0.045))
    marks["armpit_" + side] = ("armpit", on_surface(seed), "GUESS: seed inboard/below the crest, projected")

    # CHEST: front surface at 64% of the height, one hand's width off the centre line.
    chest_seed = Vector((middle + sign * 0.085, low.y - 0.05, low.z + height * CHEST))
    marks["chest_" + side] = ("torso", on_surface(chest_seed), "front surface at %.0f%% height" % (100 * CHEST))

    # PELVIS/HEM front: the front waist, pairing with the body's 'pelvis' ball
    waist_seed = Vector((middle + sign * 0.05, low.y - 0.05, low.z + height * 0.30))
    if side == "L":
        marks["pelvis"] = ("spine", on_surface(waist_seed), "front waist at 30% height")

for name, (colour, point, why) in marks.items():
    ball(name, point, colour)
    say("  %-14s (%7.4f, %7.4f, %7.4f)   %-9s  %s" % (name, point.x, point.y, point.z, colour, why))

say("")
say("%d markers" % len(marks))

# hide the authored source so only the retopo and its markers read

text = bpy.data.texts.new("README_retopo_landmarks")
text.write(
    "RETOPO LANDMARKS - %s, before weighting and placement\n"
    "=====================================================\n"
    "\n"
    "Geometric markers on the retopo+UV shirt. The authored `_source` object is hidden in this file.\n"
    "Balls are %.3f m, emissive, shown in front, nothing parented.\n"
    "\n"
    "  hem         spine green    lowest 3 cm centroid\n"
    "  neck_front  cyan           top rim, nudged to the front\n"
    "  neck_back   cyan           top rim, nudged to the back\n"
    "  upper_back  spine green    back-most vertex at 72%% height\n"
    "  lower_back  spine green    back-most vertex at 42%% height\n"
    "  pelvis      spine green    front waist at 30%% height\n"
    "  shoulder    amber          shoulder crest\n"
    "  upper_arm   amber          outer sleeve face at 32%% of shoulder->cuff\n"
    "  elbow       amber          50%%\n"
    "  forearm     amber          70%%\n"
    "  wrist       white          lowest outboard point (the cuff)\n"
    "  armpit      orange         GUESS - seed inboard/below the crest, projected to the surface\n"
    "  chest       violet         front surface at 64%% height, 85 mm off centre\n"
    "\n"
    "The armpit pair is the least certain; the rest are rule-based and should only need nudging.\n" % (OBJECT, BALL_R))

os.makedirs(os.path.dirname(OUT), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=OUT)
say("")
say("SAVED %s" % OUT)

with open(REPORT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("DONE", flush=True)



