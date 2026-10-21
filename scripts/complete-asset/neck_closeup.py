"""CLOSE-UP of one garment's neck opening, with every boundary loop drawn and measured.

    blender -b clothes-fit/build27/steps/02-cut/cut-armour.blend \
        --python scripts/complete-asset/neck_closeup.py -- \
        --object "Swat Armour" --outdir clothes-fit/neck-armour --stem neck-armour

WHY A SEPARATE SCRIPT. The pipeline's own sheet is a whole-garment lineup panel: five items at one scale, and at
that scale the neck is about forty pixels high. A boundary can be wrong in a way the lineup cannot show - split into
two loops, climbing over the shoulder, or a piece of collar left dangling inside the hole - so the check needs its
own frame.

The rim is the thing being judged, so it is never left to shading:
  * every boundary loop is drawn as a tube, because a boundary edge is where the surface STOPS and nothing in a
    shaded render marks it;
  * each loop in the neck region gets its own colour and its own number, because on the armour the cut leaves SEVERAL
    loops there and only one of them is the opening. Telling them apart by shape alone is guesswork;
  * two of the six panels are clay + wireframe, so the quad flow at the rim can be seen. A rim that is smooth in
    shading can still be a staircase of half-quads.

`--centre x,y,z --scale s` frames a region the caller already knows, which is how the same close-up is taken on the
padding blend for a before/after: an uncut garment has no neck loop for the script to find.
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

RESOLUTION = 900
SAMPLES = 40
WIRE_RGB = (0.02, 0.02, 0.02)
CLAY_RGB = (0.62, 0.60, 0.57)

# Green is reserved by the pipeline for "this is the cut", so the neck loop gets it; every other loop in the region
# gets a decorative colour and a number drawn beside it.
NECK_RGB = (0.15, 1.0, 0.25)
NEAR_PALETTE = [(0.25, 0.72, 1.0), (1.0, 0.35, 0.95), (1.0, 0.85, 0.15), (0.30, 1.0, 0.90)]

REGION_Z = 0.16      # a neighbour loop is one that is within this much below the neck loop ...
REGION_XY = 0.26     # ... and this close to it across it


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"object": "", "outdir": "clothes-fit/neck", "stem": "neck",
           "views": "front,three_quarter,top,side,wire:three_quarter,wire:top",
           "scale": 0.0, "centre": "", "caption": ""}
    i = 0
    while i < len(argv):
        key = argv[i]
        if key.startswith("--") and i + 1 < len(argv):
            box[key[2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def loop_metrics(points, loop):
    pts = [points[vertex] for vertex in loop]
    centre = sum(pts, Vector()) / len(pts)
    low = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    high = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    radii = [(p - centre).length for p in pts]
    mean = sum(radii) / len(radii) if radii else 0.0
    return {"verts": len(loop), "centre": centre, "low": low, "high": high, "radius": mean,
            "spread": (max(radii) - min(radii)) / mean if mean else 0.0,
            "area": cut_report.polygon_area(points, loop), "loop": loop, "points": pts}


def pick_neck(rows):
    """The neck is the biggest loop in the top band.

    NOT simply the highest loop: the two highest loops on the armour are 20-vertex slivers of 0.0005 and 0.0026 m2
    whose radius spread is ~2.0, the signature of a loop that walks ACROSS a surface rather than around a hole.
    Choosing by height alone frames the sliver.
    """
    if not rows:
        return None
    top = max(row["centre"].z for row in rows)
    band = [row for row in rows if row["centre"].z > top - 0.18]
    return max(band, key=lambda row: row["area"])


def region_of(rows, neck):
    return [row for row in rows
            if row is not neck
            and row["centre"].z > neck["centre"].z - REGION_Z
            and abs(row["centre"].x - neck["centre"].x) < REGION_XY
            and abs(row["centre"].y - neck["centre"].y) < REGION_XY]


def emissive(name, rgb, strength=3.0):
    return cut_report.marker_material_colour(name, rgb, strength)


def mark(points, row, material, radius):
    curve = cut_report.marker_curve("MARKER_neck_%d" % row["tally"], points, row["loop"], radius=radius)
    curve.data.materials.append(material)
    return curve


def clay_object(source, name="NECK_wire"):
    """A copy of the garment with a flat clay material and its edges drawn as thin dark wires."""
    copy = source.copy()
    copy.data = source.data.copy()
    copy.name = name
    bpy.context.scene.collection.objects.link(copy)
    copy.data.materials.clear()
    copy.data.materials.append(emissive("neck_clay", CLAY_RGB, 1.0))
    copy.data.materials.append(emissive("neck_wire", WIRE_RGB, 1.0))
    modifier = copy.modifiers.new("neck_wire", "WIREFRAME")
    modifier.thickness = 0.0016
    modifier.use_replace = False        # keep the clay faces and draw the wires on top of them
    modifier.use_even_offset = True
    modifier.material_offset = 1
    return copy


def camera_for(size):
    data = bpy.data.cameras.new("neck_camera")
    data.type = "ORTHO"
    data.ortho_scale = size
    camera = bpy.data.objects.new("neck_camera", data)
    bpy.context.scene.collection.objects.link(camera)
    bpy.context.scene.camera = camera
    return camera


def place(camera, centre, view, size):
    yaw, pitch = cut_report.VIEW_ANGLES.get(view, (0.0, 45.0))
    yaw_r, pitch_r = math.radians(yaw), math.radians(pitch)
    direction = Vector((math.sin(yaw_r) * math.cos(pitch_r),
                        -math.cos(yaw_r) * math.cos(pitch_r),
                        math.sin(pitch_r)))
    camera.location = centre + direction * (size * 3.0 + 0.6)
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()


def lights():
    for name, energy, rotation in (("neck_key", 3.2, (math.radians(58), 0.0, math.radians(38))),
                                   ("neck_fill", 1.5, (math.radians(72), 0.0, math.radians(-118))),
                                   ("neck_rim", 2.2, (math.radians(112), 0.0, math.radians(200)))):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = math.radians(8.0)
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = rotation
        bpy.context.scene.collection.objects.link(light)


def studio():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = False
    scene.render.resolution_x = RESOLUTION
    scene.render.resolution_y = RESOLUTION
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = "PNG"
    world = bpy.data.worlds.get("cut_studio") or bpy.data.worlds.new("cut_studio")
    world.use_nodes = True
    background = world.node_tree.nodes.get("Background")
    if background:
        # LIGHTER than the lineup's studio: the armour is near-black, and a 0.05 world swallows the silhouette the
        # neck edge has to be judged against.
        background.inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
        background.inputs[1].default_value = 1.0
    scene.world = world


def stack(paths, out_path, columns=2):
    import numpy

    images = [bpy.data.images.load(path) for path in paths]
    width, height = images[0].size
    blocks = []
    for image in images:
        buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
        image.pixels.foreach_get(buffer)
        blocks.append(buffer.reshape(height, width, 4))
    while len(blocks) % columns:
        blocks.append(blocks[-1] * 0.0)
    rows = [numpy.concatenate(blocks[start:start + columns], axis=1)
            for start in range(0, len(blocks), columns)]
    sheet = bpy.data.images.new("neck_sheet", width=width * columns, height=height * len(rows), alpha=True)
    sheet.pixels.foreach_set(numpy.concatenate(list(reversed(rows)), axis=0).ravel())
    sheet.filepath_raw = out_path
    sheet.file_format = "PNG"
    sheet.save()
    return out_path


def hide_pipeline_decoration():
    """The cut blend carries the lineup's own labels and cyan loop tubes. Both are render-visible and one of them is
    MIRRORED when seen from behind, which reads as a corrupt image rather than as a label."""
    hidden = 0
    for obj in bpy.data.objects:
        if obj.name.startswith(cut_report.MARKER_PREFIXES):
            obj.hide_render = True
            hidden += 1
    return hidden


def captions(text, centre, size):
    """Burn the STATE into the image.

    A before/after sheet is a claim about which file produced which row, and the two files are one stage apart in a
    pipeline whose whole point is that things get re-run. Reading a swapped pair as a result cost this session a
    round trip, so the counts that distinguish them - face count most of all, because the cut is defined as 1016 ->
    908 - are drawn in the frame rather than left in a log.
    """
    labels = {}
    for facing, place in (("front", (centre.x, centre.y - size * 0.62, centre.z + size * 0.47)),
                          ("up", (centre.x, centre.y + size * 0.42, centre.z + size * 0.52))):
        labels[facing] = cut_report.make_label(text, "LABEL_neck_%s" % facing, place[0], place[1], place[2],
                                               size * 0.040, facing=facing)
    return labels


def frame_region(neck, near):
    low = neck["low"].copy()
    high = neck["high"].copy()
    for row in near:
        for axis in range(3):
            low[axis] = min(low[axis], row["low"][axis])
            high[axis] = max(high[axis], row["high"][axis])
    return low, high


def main(argv):
    config = options(argv)
    name = config["object"] or next((obj.name for obj in bpy.data.objects
                                     if obj.type == "MESH" and "armour" in obj.name.lower()), "")
    source = bpy.data.objects.get(name)
    if source is None:
        say("NECK_CLOSEUP_FAIL no object %r" % name)
        return

    points = cut_report.world_points(source)
    polys = cut_report.faces(source)
    rows = [loop_metrics(points, loop) for loop in cut_report.ordered_loops(cut_report.boundary_edges(polys))]
    rows = [row for row in rows if row["verts"] >= 3]
    neck = pick_neck(rows)

    if config["centre"]:
        centre = Vector([float(part) for part in config["centre"].split(",")])
    elif neck is not None:
        centre = neck["centre"]
    else:
        say("NECK_CLOSEUP_FAIL no boundary loops on %s (an uncut mesh needs --centre)" % name)
        return

    near = region_of(rows, neck) if neck is not None else []
    low, high = frame_region(neck, near) if neck is not None else (centre, centre)
    size = float(config["scale"]) or max(high.x - low.x, high.y - low.y, high.z - low.z, 0.10) * 1.5

    if neck is not None:
        say("NECK_CLOSEUP object=%s loops=%d neck_verts=%d radius=%.4f spread=%.3f area=%.5f centre=(%+.3f,%+.3f,%+.3f)"
            % (source.name, len(rows), neck["verts"], neck["radius"], neck["spread"], neck["area"],
               neck["centre"].x, neck["centre"].y, neck["centre"].z))
    else:
        say("NECK_CLOSEUP object=%s loops=%d neck=none" % (source.name, len(rows)))
    say("NECK_CLOSEUP frame_centre=(%+.3f,%+.3f,%+.3f) size=%.3f near_loops=%d"
        % (centre.x, centre.y, centre.z, size, len(near)))
    for number, row in enumerate(near, start=1):
        say("NECK_NEAR %d verts=%d radius=%.4f spread=%.3f area=%.5f centre=(%+.3f,%+.3f,%+.3f) z=%.3f..%.3f"
            % (number, row["verts"], row["radius"], row["spread"], row["area"],
               row["centre"].x, row["centre"].y, row["centre"].z, row["low"].z, row["high"].z))

    previous = cut_report.isolate(source.name)
    say("NECK_CLOSEUP hid_pipeline_objects=%d" % hide_pipeline_decoration())

    studio()
    lights()
    camera = camera_for(size)

    if neck is not None:
        neck["tally"] = 0
        mark(points, neck, emissive("neck_green", NECK_RGB), radius=0.0045)
        for number, row in enumerate(near, start=1):
            row["tally"] = number
            mark(points, row, emissive("neck_near_%d" % number, NEAR_PALETTE[(number - 1) % len(NEAR_PALETTE)]),
                 radius=0.0024)

    os.makedirs(config["outdir"], exist_ok=True)
    stem = os.path.join(config["outdir"], config["stem"])
    scene = bpy.context.scene
    note = "%s  %d faces / %d loops" % (config["caption"], len(polys), len(rows))
    labels = captions(note, centre, size) if config["caption"] else {}
    made = []
    for view in [part.strip() for part in config["views"].split(",") if part.strip()]:
        wire = view.startswith("wire:")
        plain = view.split(":", 1)[1] if wire else view
        wanted = "front" if plain in {"front", "three_quarter", "side", "back"} else "up"
        for facing, label in labels.items():
            label.hide_render = facing != wanted
        if wire:
            copy = clay_object(source)
            source.hide_render = True
            place(camera, centre, plain, size)
        else:
            place(camera, centre, plain, size)
        path = "%s-%s.png" % (stem, view.replace(":", "-"))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        if os.path.exists(path):
            made.append(path)
            say("NECK_IMAGE %s" % path)
        if wire:
            source.hide_render = False
            data = copy.data
            bpy.data.objects.remove(copy, do_unlink=True)
            if data.users == 0:
                bpy.data.meshes.remove(data)

    if len(made) > 1:
        say("NECK_SHEET %s" % stack(made, "%s.png" % stem, columns=2))
    cut_report.restore_isolation(previous)
    say("NECK_CLOSEUP_DONE images=%d" % len(made))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
