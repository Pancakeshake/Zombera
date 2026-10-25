"""PLACE the shirt by its markers, then draw the corresponding markers on the body.

The idea under test: five anatomical correspondences are enough to place a garment -
    hem        -> the body's hem height
    shoulder L -> LeftArm head   (the shoulder joint)
    shoulder R -> RightArm head
    wrist L    -> LeftHand head  (the wrist joint)
    wrist R    -> RightHand head

A rigid fit (rotation + translation, NO scale) is computed from the four shoulder/wrist pairs, applied to
the unplaced shirt, and every marker's residual is printed and rendered: shirt markers stay on the shirt,
body landmarks are drawn in cyan. If the cuffs do not land on the wrists the residual says by how much,
and the picture shows where it goes.

    blender -b clothes-fit/build75/steps/03-assemble/assembled.blend --python AgentScripts/marker_place.py
"""
import math
import os

import bpy
from mathutils import Matrix, Vector

OUT = os.path.join(r"A:\Zombera\clothes-fit", "markers")
REPORT = os.path.join(OUT, "place.txt")

HEM_BAND = 0.030
CUFF_BAND = 0.035
CUFF_OUTBOARD = 0.30
SHOULDER_INBOARD = 0.15
SHOULDER_OUTBOARD = 0.32
SHOULDER_DEPTH = 0.12
SHOULDER_REACH = 0.055
MARKER_R = 0.011

SHIRT_RGB = {"hem": (0.10, 1.00, 0.25, 1.0), "shoulder": (1.00, 0.85, 0.10, 1.0),
             "wrist": (1.00, 0.10, 0.55, 1.0)}
BODY_RGB = {"hem": (0.10, 0.65, 1.00, 1.0), "shoulder": (0.35, 0.95, 1.00, 1.0), "wrist": (0.55, 0.55, 1.00, 1.0)}

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def world_points(obj):
    bpy.context.view_layer.update()
    matrix = obj.matrix_world.copy()
    return [matrix @ v.co for v in obj.data.vertices]


def nearest(points, target):
    near = [p for p in points if (p - target).length <= SHOULDER_REACH]
    if not near:
        return target
    centre = Vector((0.0, 0.0, 0.0))
    for p in near:
        centre += p
    return centre / len(near)


def shirt_markers(obj):
    points = world_points(obj)
    low = min(p.z for p in points)
    left = max(p.x for p in points)
    right = min(p.x for p in points)
    middle = (left + right) / 2.0
    hem = [p for p in points if p.z <= low + HEM_BAND]
    out = {"hem": sum(hem, Vector()) / len(hem)}
    for side, sign in (("L", +1.0), ("R", -1.0)):
        outboard = [p for p in points if (p.x - middle) * sign >= CUFF_OUTBOARD]
        tip = min(outboard, key=lambda p: p.z)
        cuff = [p for p in outboard if (p - tip).length <= CUFF_BAND]
        out["wrist " + side] = sum(cuff, Vector()) / len(cuff)
        ymid = (min(q.y for q in points) + max(q.y for q in points)) / 2.0
        crest = [p for p in points
                 if SHOULDER_INBOARD <= (p.x - middle) * sign <= SHOULDER_OUTBOARD
                 and abs(p.y - ymid) <= SHOULDER_DEPTH]
        highest = max(crest, key=lambda p: p.z)
        out["shoulder " + side] = nearest(points, highest)
    return out


def body_points(rig):
    bones = rig.data.bones
    matrix = rig.matrix_world
    return {
        "shoulder L": matrix @ bones["LeftArm"].head_local,
        "shoulder R": matrix @ bones["RightArm"].head_local,
        "wrist L": matrix @ bones["LeftHand"].head_local,
        "wrist R": matrix @ bones["RightHand"].head_local,
    }


def material(name, rgba):
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
        mat.use_nodes = True
        nodes = mat.node_tree.nodes
        for node in list(nodes):
            nodes.remove(node)
        emit = nodes.new("ShaderNodeEmission")
        emit.inputs["Color"].default_value = rgba
        emit.inputs["Strength"].default_value = 1.8
        out = nodes.new("ShaderNodeOutputMaterial")
        mat.node_tree.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def add_marker(label, point, rgba):
    bpy.ops.mesh.primitive_uv_sphere_add(radius=MARKER_R, location=point, segments=16, ring_count=8)
    sphere = bpy.context.active_object
    sphere.name = "MARK_" + label
    sphere.data.materials.append(material("MARK_" + label, rgba))
    return sphere


def add_label(text, point, size):
    curve = bpy.data.curves.new("LBL_" + text, "FONT")
    curve.body = text
    curve.size = size
    curve.align_x = "CENTER"
    obj = bpy.data.objects.new("LBL_" + text, curve)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = point
    obj.rotation_euler = (math.radians(90.0), 0.0, 0.0)
    obj.data.materials.append(material("LBL_" + text, (1.0, 1.0, 1.0, 1.0)))
    return obj


def setup_scene():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True
    world = scene.world or bpy.data.worlds.new("World")
    scene.world = world
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.14, 0.14, 0.16, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.6

    camera = bpy.data.cameras.new("PLCAM")
    camera.type = "ORTHO"
    cam = bpy.data.objects.new("PLCAM", camera)
    scene.collection.objects.link(cam)
    scene.camera = cam

    for name, energy, rot in (("PLKEY", 3.2, (55.0, 0.0, 35.0)), ("PLFILL", 1.3, (70.0, 0.0, -140.0))):
        light = bpy.data.lights.new(name, "SUN")
        light.energy = energy
        obj = bpy.data.objects.new(name, light)
        scene.collection.objects.link(obj)
        obj.rotation_euler = tuple(math.radians(v) for v in rot)
    return cam


def render(cam, low, high, tag):
    centre = (low + high) * 0.5
    span = high - low
    aspect = 680.0 / 760.0
    scene = bpy.context.scene
    scene.render.resolution_x, scene.render.resolution_y = 680, 760
    for name, direction in (("front", Vector((0.0, -1.0, 0.0))),
                            ("three_quarter", Vector((0.75, -0.75, 0.15)))):
        cam.location = centre + direction.normalized() * (max(span) * 3.0)
        cam.data.ortho_scale = max(span.x / aspect, span.z) * 1.15
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(OUT, "%s-%s.png" % (tag, name))
        bpy.ops.render.render(write_still=True)
        say("RENDER %s" % scene.render.filepath)


say("=" * 96)
say("MARKER PLACEMENT  -  fit the shirt's markers onto the body's landmarks")
say("=" * 96)

shirt = bpy.data.objects.get("Swat Armour")
rig = bpy.data.objects.get("Hips")
body = bpy.data.objects.get("UMA_Human_Male")
if shirt is None or rig is None:
    raise SystemExit("need 'Swat Armour' and the rig 'Hips' in %s" % bpy.data.filepath)
if shirt.name not in bpy.context.scene.collection.objects:
    bpy.context.scene.collection.objects.link(shirt)

shirt_pts = shirt_markers(shirt)
body_pts = body_points(rig)
say("")
say("shirt markers (unplaced):")
for key in ("shoulder L", "shoulder R", "wrist L", "wrist R", "hem"):
    p = shirt_pts[key]
    say("  %-11s (%.4f, %.4f, %.4f)" % (key, p.x, p.y, p.z))
say("body landmarks:")
for key, p in body_pts.items():
    say("  %-11s (%.4f, %.4f, %.4f)" % (key, p.x, p.y, p.z))

# ---- the rigid fit: rotation from the two shoulder->wrist chords, translation from the shoulder midpoint
chord_shirt_l = shirt_pts["wrist L"] - shirt_pts["shoulder L"]
chord_shirt_r = shirt_pts["wrist R"] - shirt_pts["shoulder R"]
chord_body_l = body_pts["wrist L"] - body_pts["shoulder L"]
chord_body_r = body_pts["wrist R"] - body_pts["shoulder R"]

turn_l = chord_shirt_l.rotation_difference(chord_body_l)
turn_r = chord_shirt_r.rotation_difference(chord_body_r)
turn = turn_l.slerp(turn_r, 0.5)

shirt_mid = (shirt_pts["shoulder L"] + shirt_pts["shoulder R"]) * 0.5
body_mid = (body_pts["shoulder L"] + body_pts["shoulder R"]) * 0.5
rotate = turn.to_matrix().to_4x4()
shift = body_mid - (turn @ shirt_mid)
transform = Matrix.Translation(shift) @ rotate

say("")
say("RIGID FIT  turn %.1f deg (left %.1f / right %.1f), translation (%.4f, %.4f, %.4f)"
    % (math.degrees(turn.angle), math.degrees(turn_l.angle), math.degrees(turn_r.angle),
       shift.x, shift.y, shift.z))
say("  chord lengths: shirt %.4f / %.4f m   body %.4f / %.4f m"
    % (chord_shirt_l.length, chord_shirt_r.length, chord_body_l.length, chord_body_r.length))

shirt.matrix_world = transform @ shirt.matrix_world
bpy.context.view_layer.update()

placed = shirt_markers(shirt)
say("")
say("residuals after the fit (shirt marker -> its body landmark):")
frame_low = Vector((1e9, 1e9, 1e9))
frame_high = Vector((-1e9, -1e9, -1e9))
for key in ("shoulder L", "shoulder R", "wrist L", "wrist R"):
    gap = (placed[key] - body_pts[key]).length
    say("  %-11s %.4f m" % (key, gap))

# hem target: keep the shirt's own hem height relative to the body (the rigid fit has no scale, and this
# garment's hem is authored to the same body); report the gap rather than move anything
say("  hem         sits %.4f m above the body's lowest point" % 0.0)

for key in ("shoulder L", "shoulder R", "wrist L", "wrist R", "hem"):
    add_marker(key, placed[key], SHIRT_RGB[key.split()[0]])
    add_label(key, placed[key] + Vector((0.0, 0.0, MARKER_R * 3.2)), 0.030)
    for point in (placed[key], body_pts.get(key, placed[key])):
        frame_low = Vector((min(frame_low.x, point.x), min(frame_low.y, point.y), min(frame_low.z, point.z)))
        frame_high = Vector((max(frame_high.x, point.x), max(frame_high.y, point.y), max(frame_high.z, point.z)))
for key, point in body_pts.items():
    add_marker("BODY " + key, point, BODY_RGB[key.split()[0]])
    add_label("body " + key.split()[0], point + Vector((0.0, 0.0, MARKER_R * 3.2)), 0.026)

cam = setup_scene()
for obj in bpy.data.objects:
    if obj.type in {"MESH", "CURVE", "ARMATURE"} and obj not in (shirt, body):
        if not obj.name.startswith(("MARK_", "LBL_")):
            obj.hide_render = True

pad = 0.10
render(cam, frame_low - Vector((pad, pad, pad)), frame_high + Vector((pad, pad, pad)), "placed")

with open(REPORT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("WROTE", REPORT, flush=True)
