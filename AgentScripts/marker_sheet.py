"""The garment's ANATOMICAL LANDMARKS, drawn on the unplaced mesh: neck, back, arm stations, openings.

One rule set, applied to both meshes the pipeline holds (the RETOPO quad field and the authored SOURCE), so
the two can be compared landmark by landmark. Every point is snapped to the surface: it is the centroid of
the vertices within NEIGHBOURHOOD of a geometric anchor, which keeps the marker ON the cloth.

  opening   neck        highest vertex within NECK_CENTRE of the centre line
            hem         centroid of vertices within HEM_BAND of the lowest point
            wrist L/R   lowest outboard vertex (|x| beyond CUFF_OUTBOARD), neighbourhood centroid
  torso     upper back  back-most vertex at UPPER_BACK of the garment's height  (0 = hem, 1 = neck)
            lower back  back-most vertex at LOWER_BACK of the garment's height
  arm       shoulder    crest: highest vertex with |x| in [SHOULDER_INBOARD, SHOULDER_OUTBOARD]
            upper arm   station UPPER_ARM along shoulder -> wrist
            elbow       station ELBOW along the same chord
            forearm     station FOREARM along the same chord

The arm stations are fractions of the SHOULDER->CUFF chord, not of the body's bone lengths: on this shirt that
chord is 0.827 m against a 0.554 m arm, so an anatomical elbow is only approximately its midpoint. The point of
the sheet is to show where they fall, not to assert the mapping.

    blender -b clothes-fit/build75/steps/03-assemble/assembled.blend --python AgentScripts/marker_sheet.py
"""
import math
import os

import bpy
from mathutils import Vector

REPO = r"A:\Zombera"
PADDED = os.path.join(REPO, "clothes-fit", "swat-retopo", "padded-armour", "Swat Armour_padded.blend")
OUT = os.path.join(REPO, "clothes-fit", "markers")
REPORT = os.path.join(OUT, "markers.txt")

HEM_BAND = 0.030
CUFF_BAND = 0.035
CUFF_OUTBOARD = 0.30
SHOULDER_INBOARD = 0.15
SHOULDER_OUTBOARD = 0.32
SHOULDER_DEPTH = 0.12
NECK_CENTRE = 0.10
NEIGHBOURHOOD = 0.045
UPPER_BACK = 0.68
LOWER_BACK = 0.36
UPPER_ARM = 0.32
ELBOW = 0.50
FOREARM = 0.70
MARKER_R = 0.011

COLOURS = {
    "opening": (1.00, 0.10, 0.55, 1.0),   # hem / neck / wrist
    "torso": (0.10, 1.00, 0.35, 1.0),     # upper back / lower back
    "arm": (1.00, 0.80, 0.10, 1.0),       # shoulder / upper arm / elbow / forearm
}

lines = []


def say(msg=""):
    lines.append(msg)
    print(msg, flush=True)


def world_points(obj):
    bpy.context.view_layer.update()
    matrix = obj.matrix_world.copy()
    return [matrix @ v.co for v in obj.data.vertices]


def group(points, target, reach=NEIGHBOURHOOD):
    near = [p for p in points if (p - target).length <= reach]
    if not near:
        return target
    centre = Vector((0.0, 0.0, 0.0))
    for p in near:
        centre += p
    return centre / len(near)


def markers(obj):
    points = world_points(obj)
    low = min(p.z for p in points)
    high = max(p.z for p in points)
    left = max(p.x for p in points)
    right = min(p.x for p in points)
    middle = (left + right) / 2.0
    depth = (min(p.y for p in points) + max(p.y for p in points)) / 2.0
    height = high - low
    out = {}

    hem = [p for p in points if p.z <= low + HEM_BAND]
    out["hem"] = sum(hem, Vector()) / len(hem)

    near_neck = [p for p in points if abs(p.x - middle) <= NECK_CENTRE]
    out["neck"] = group(points, max(near_neck, key=lambda p: p.z))

    for label, fraction in (("upper back", UPPER_BACK), ("lower back", LOWER_BACK)):
        target_z = low + height * fraction
        # NO x FILTER. The authored mesh is coarse (528 verts) and at upper-back height the only vertices near
        # the centre line belong to the CHEST plate, so a centred band picked the front by 0.14 m. The back-most
        # vertex of a horizontal band is the back whatever its x, and `group()` then pulls it onto the surface.
        band = [p for p in points if abs(p.z - target_z) <= 0.035]
        if not band:
            band = [p for p in points if abs(p.z - target_z) <= 0.08]
        back = max(band, key=lambda p: p.y)
        out[label] = group(points, back)

    for side, sign in (("L", +1.0), ("R", -1.0)):
        outboard = [p for p in points if (p.x - middle) * sign >= CUFF_OUTBOARD]
        tip = min(outboard, key=lambda p: p.z)
        cuff = [p for p in outboard if (p - tip).length <= CUFF_BAND]
        out["wrist " + side] = sum(cuff, Vector()) / len(cuff)

        crest = [p for p in points
                 if SHOULDER_INBOARD <= (p.x - middle) * sign <= SHOULDER_OUTBOARD
                 and abs(p.y - depth) <= SHOULDER_DEPTH]
        highest = max(crest, key=lambda p: p.z)
        shoulder = group(points, highest)
        out["shoulder " + side] = shoulder

        chord = out["wrist " + side] - shoulder
        for label, fraction in (("upper arm", UPPER_ARM), ("elbow", ELBOW), ("forearm", FOREARM)):
            # ON THE OUTER SIDE OF THE SLEEVE, not the nearest surface point: the chord runs inside the arm, so
            # the nearest cloth is the sleeve's INNER wall and the marker hides behind the torso and the pouches
            # (measured: three labels buried in the front view). The outer-most vertex at that height is the
            # sleeve's visible face.
            anchor = shoulder + chord * fraction
            band = [p for p in points
                    if abs(p.z - anchor.z) <= 0.030 and (p.x - middle) * sign >= SHOULDER_INBOARD]
            outer = max(band, key=lambda p: (p.x - middle) * sign) if band else anchor
            out["%s %s" % (label, side)] = group(points, outer)

    out["_bounds"] = (low, high, right, left, middle, depth)
    return out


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
        emit.inputs["Strength"].default_value = 1.7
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
    curve.align_y = "CENTER"
    obj = bpy.data.objects.new("LBL_" + text, curve)
    bpy.context.scene.collection.objects.link(obj)
    obj.location = point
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
    world.node_tree.nodes["Background"].inputs[1].default_value = 0.60

    camera = bpy.data.cameras.new("LM_CAM")
    camera.type = "ORTHO"
    cam = bpy.data.objects.new("LM_CAM", camera)
    scene.collection.objects.link(cam)
    scene.camera = cam

    for name, energy, rot in (("LM_KEY", 3.2, (55.0, 0.0, 35.0)), ("LM_FILL", 1.3, (70.0, 0.0, -140.0))):
        light = bpy.data.lights.new(name, "SUN")
        light.energy = energy
        obj = bpy.data.objects.new(name, light)
        scene.collection.objects.link(obj)
        obj.rotation_euler = tuple(math.radians(v) for v in rot)
    return cam


def render_views(cam, low, high, tag, labels):
    centre = (low + high) * 0.5
    span = high - low
    aspect = 720.0 / 780.0
    scene = bpy.context.scene
    scene.render.resolution_x, scene.render.resolution_y = 720, 780
    for name, direction in (("front", Vector((0.0, -1.0, 0.0))),
                            ("back", Vector((0.0, 1.0, 0.0))),
                            ("three_quarter", Vector((0.75, -0.75, 0.15))),
                            ("side", Vector((1.0, 0.0, 0.0)))):
        cam.location = centre + direction.normalized() * (max(span) * 3.0)
        cam.data.ortho_scale = max(span.x / aspect, span.z) * 1.12
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        # BILLBOARD, PUSHED TOWARD THE CAMERA. A caption baked facing -Y is edge-on in the back and side views, and
        # one sitting on the cloth is INSIDE the garment from the front - measured, every arm caption disappeared
        # behind the sleeve. Each label is re-placed per view: 3 cm along the view direction, and 10 cm toward the
        # image centre along the camera's own right axis, because the arm markers sit at the silhouette's edge and
        # a centred caption is clipped by the frame.
        right = cam.rotation_euler.to_quaternion() @ Vector((1.0, 0.0, 0.0))
        for label, point in labels:
            inward = -right * 0.10 if (point - centre).dot(right) > 0 else right * 0.10
            label.location = (point + direction.normalized() * 0.25 + inward
                              + Vector((0.0, 0.0, MARKER_R * 3.2)))
            label.rotation_euler = cam.rotation_euler.copy()
        scene.render.filepath = os.path.join(OUT, "%s-%s.png" % (tag, name))
        bpy.ops.render.render(write_still=True)
        say("RENDER %s" % scene.render.filepath)


say("=" * 96)
say("LANDMARKS  -  neck, back, arm stations and openings, before placement")
say("=" * 96)

target = bpy.data.objects.get("Swat Armour")
if target is None:
    raise SystemExit("no 'Swat Armour' in %s" % bpy.data.filepath)
if target.name not in bpy.context.scene.collection.objects:
    bpy.context.scene.collection.objects.link(target)
say("retopo : %s  %d verts %d faces" % (target.name, len(target.data.vertices), len(target.data.polygons)))

with bpy.data.libraries.load(PADDED, link=False) as (source, into):
    into.objects = [name for name in source.objects if name == "Swat Armour_source"]
authored = into.objects[0] if into.objects and into.objects[0] is not None else None
if authored is not None:
    authored.name = "LM_SOURCE"
    bpy.context.scene.collection.objects.link(authored)
    say("source : %s  %d verts %d faces" % (authored.name, len(authored.data.vertices),
                                             len(authored.data.polygons)))

cam = setup_scene()
os.makedirs(OUT, exist_ok=True)

for obj, tag in ((target, "retopo"), (authored, "source")):
    if obj is None:
        continue
    points = world_points(obj)
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    radius = max((high - low).x, (high - low).z) * 0.5
    label_size = radius * 0.042

    found = markers(obj)
    say("")
    say("--- %s (%s)" % (obj.name, tag))
    keep, labels = [obj.name], []
    for label, point in found.items():
        if label.startswith("_"):
            continue
        kind = label.split()[0]
        colour = COLOURS["opening"] if kind in ("hem", "neck", "wrist") else (
            COLOURS["torso"] if kind in ("upper", "lower") else COLOURS["arm"])
        add_marker(label, point, colour)
        keep.append("MARK_" + label)
        labels.append((add_label(label, point, label_size), point))
        keep.append("LBL_" + label)
        say("  %-13s (%.4f, %.4f, %.4f)" % (label, point.x, point.y, point.z))

    low_z, high_z, right_x, left_x, middle, depth = found["_bounds"]
    for side in ("L", "R"):
        upper = (found["upper arm " + side] - found["shoulder " + side]).length
        elbow = (found["elbow " + side] - found["upper arm " + side]).length
        fore = (found["forearm " + side] - found["elbow " + side]).length
        cuff = (found["wrist " + side] - found["forearm " + side]).length
        total = (found["wrist " + side] - found["shoulder " + side]).length
        say("  arm %s  shoulder->upper %.3f ->elbow %.3f ->forearm %.3f ->cuff %.3f   total %.4f m"
            % (side, upper, elbow, fore, cuff, total))
    say("  height %.4f m   width %.4f m   back at y %.3f..%.3f"
        % (high_z - low_z, left_x - right_x, min(p.y for p in points), max(p.y for p in points)))

    for other in bpy.data.objects:
        if other.type in {"MESH", "CURVE", "ARMATURE"} and other.name not in keep:
            other.hide_render = True

    pad = 0.20
    render_views(cam, low - Vector((pad, pad, pad)), high + Vector((pad, pad, pad)), tag, labels)
    for name in keep:
        if name.startswith(("MARK_", "LBL_")):
            doomed = bpy.data.objects.get(name)
            if doomed is not None:
                bpy.data.objects.remove(doomed, do_unlink=True)

with open(REPORT, "w", encoding="utf-8") as handle:
    handle.write("\n".join(lines) + "\n")
print("WROTE", REPORT, flush=True)
