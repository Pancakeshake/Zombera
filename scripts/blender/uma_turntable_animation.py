r"""Turntable a garment set on the UMA body and render every angle as one contact sheet.

WHY AN ANIMATION AND NOT MORE SCREENSHOTS. Every fit defect found in this project so far - the buried
back panel, the inside-out reflection, the floating shoulder patch, the waistband flap - was visible from
ONE angle and invisible from the others. A turntable makes that class of defect impossible to miss,
because the bad angle arrives on its own.

What it does, in order:
  1. opens the master (never saves it),
  2. rotates ONLY the top-level objects named below - anything already parented stays parented, so the
     armature carries the mesh and nothing is transformed twice,
  3. keyframes a full 360 degrees across `--frames` frames, linear, so it is a real animation you can
     scrub in the saved copy rather than twelve separate renders,
  4. renders every keyed angle and stitches them into one contact-sheet PNG.

Output (under --outdir):
    contact-sheet.png   every angle, 4 per row
    angle-XX.png        the individual frames
    turntable.blend     the animated scene, openable and scrubbable

Run:
    blender --background <master.blend> --python scripts\blender\uma_turntable_animation.py -- ^
        --outdir <dir> --frames 12 --objects Hips,UMA_Human_Male,Shirt_Shell,Pants_Shell
"""

import math
import os
import sys

import bpy
from mathutils import Vector

TARGET_NAMES = ["Hips", "UMA_Human_Male", "Shirt_Shell", "Pants_Shell"]


def log(message):
    print("[turntable] %s" % message)


def parse_args():
    argv = sys.argv
    argv = argv[argv.index("--") + 1:] if "--" in argv else []
    opts = {}
    key = None
    for token in argv:
        if token.startswith("--"):
            key = token[2:]
            opts[key] = True
        elif key:
            opts[key] = token
            key = None
    return opts


def pick_engine(scene):
    available = [item.identifier for item in
                 bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items]
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES"):
        if candidate in available:
            scene.render.engine = candidate
            return candidate
    return scene.render.engine


def mesh_points(objects):
    points = []
    for obj in objects:
        if obj.type != "MESH":
            continue
        matrix = obj.matrix_world
        points.extend(matrix @ vertex.co for vertex in obj.data.vertices)
    return points


def root_of(obj):
    """Topmost ancestor of `obj`. Rotating a CHILD by hand leaves its parent's transform in place."""
    while obj.parent is not None:
        obj = obj.parent
    return obj


def make_linear(action):
    """Set LINEAR interpolation, tolerating Blender 5's slotted actions.

    `Action.fcurves` was removed in Blender 5 - actions are layered now and the curves live under
    `layers[].strips[].channelbags[].fcurves`. Getting this wrong is not cosmetic: BEZIER interpolation
    makes a turntable that races through the middle and crawls at the ends, which is exactly the wrong
    sampling for spotting a defect at an arbitrary angle.
    """
    curves = []
    try:
        curves = list(action.fcurves)
    except AttributeError:
        for layer in getattr(action, "layers", []):
            for strip in getattr(layer, "strips", []):
                for bag in getattr(strip, "channelbags", []):
                    curves.extend(getattr(bag, "fcurves", []))

    for curve in curves:
        for key in curve.keyframe_points:
            key.interpolation = "LINEAR"
    return len(curves)


def parent_to_pivot(objects, pivot):
    """Parent only objects that have no parent themselves: a child would move twice."""
    moved = []
    for obj in objects:
        if obj is None or obj.parent is not None:
            continue
        world = obj.matrix_world.copy()
        obj.parent = pivot
        obj.matrix_parent_inverse = pivot.matrix_world.inverted()
        obj.matrix_world = world
        moved.append(obj.name)
    return moved


def setup_scene(width, height):
    scene = bpy.context.scene
    engine = pick_engine(scene)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False
    scene.render.image_settings.file_format = "PNG"

    world = bpy.data.worlds.get("tt") or bpy.data.worlds.new("tt")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.11, 0.12, 0.14, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0),
                                   ("fill", (1.2, -0.9, -2.4), 1.6),
                                   ("rim", (1.1, 2.6, 0.4), 2.2)):
        light_data = bpy.data.lights.new(name, type="SUN")
        light_data.energy = energy
        light = bpy.data.objects.new(name, light_data)
        light.rotation_euler = rotation
        scene.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("tt_cam")
    cam_data.lens = 60
    cam = bpy.data.objects.new("tt_cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam


def aim(cam, centre, reach):
    direction = Vector((0.0, -1.0, 0.06)).normalized()
    cam.location = centre + direction * reach * 1.85
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()


def stitch(paths, out_path, columns=4):
    """Blender renders them one at a time; numpy pastes them into a single sheet."""
    import numpy

    loaded = [bpy.data.images.load(path) for path in paths]
    width, height = loaded[0].size
    rows = (len(loaded) + columns - 1) // columns

    sheet = numpy.zeros((rows * height, columns * width, 4), dtype=numpy.float32)
    for index, image in enumerate(loaded):
        pixels = numpy.array(image.pixels[:], dtype=numpy.float32).reshape(height, width, 4)
        row = rows - 1 - (index // columns)          # image rows are bottom-up
        column = index % columns
        sheet[row * height:(row + 1) * height, column * width:(column + 1) * width] = pixels

    output = bpy.data.images.new("contact_sheet", columns * width, rows * height, alpha=True)
    output.pixels = sheet.ravel().tolist()
    output.filepath_raw = out_path
    output.file_format = "PNG"
    output.save()
    for image in loaded:
        bpy.data.images.remove(image)
    log("wrote %s (%d x %d, %d angles)"
        % (out_path, columns * width, rows * height, len(paths)))


def main():
    opts = parse_args()
    outdir = opts.get("outdir") or os.environ.get("TEMP", ".")
    os.makedirs(outdir, exist_ok=True)
    frame_count = int(opts.get("frames", 12))

    names = TARGET_NAMES
    if isinstance(opts.get("objects"), str):
        names = [name.strip() for name in opts["objects"].split(",") if name.strip()]

    found = [bpy.data.objects.get(name) for name in names]
    present = [obj for obj in found if obj is not None]
    if not present:
        raise SystemExit("none of %s exist in this blend" % names)
    log("targets present: %s" % [obj.name for obj in present])

    points = mesh_points(present)
    if not points:
        raise SystemExit("targets have no mesh geometry to frame")
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    pivot = bpy.data.objects.new("TurntablePivot", None)
    pivot.empty_display_size = 0.3
    bpy.context.collection.objects.link(pivot)
    pivot.location = (centre.x, centre.y, 0.0)

    # ROTATE THE ROOTS, not the targets. Measured: all four targets already had parents, so a pivot
    # attached to them directly parented nothing and the plate would have rendered twelve identical
    # angles. Walking to each root and rotating that moves the whole hierarchy exactly once.
    roots = {}
    for obj in present:
        root = root_of(obj)
        roots[root.name] = root
    moved = parent_to_pivot(roots.values(), pivot)
    log("parented roots to pivot: %s" % moved)
    if not moved:
        raise SystemExit("refused: no root object could be attached to the pivot")

    scene = bpy.context.scene
    scene.frame_start = 1
    scene.frame_end = frame_count
    pivot.rotation_euler = (0.0, 0.0, 0.0)
    pivot.keyframe_insert("rotation_euler", frame=1)
    pivot.rotation_euler = (0.0, 0.0, 2.0 * math.pi)
    pivot.keyframe_insert("rotation_euler", frame=frame_count + 1)

    action = pivot.animation_data.action
    curve_count = make_linear(action)
    log("keyed 360 degrees over %d frames; %d curve(s) set to LINEAR" % (frame_count, curve_count))

    cam = setup_scene(int(opts.get("width", 480)), int(opts.get("height", 620)))
    aim(cam, centre, reach)

    paths = []
    for frame in range(1, frame_count + 1):
        scene.frame_set(frame)
        path = os.path.join(outdir, "angle-%02d.png" % frame)
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        paths.append(path)
        log("rendered %s (%d of %d)" % (path, frame, frame_count))

    stitch(paths, os.path.join(outdir, "contact-sheet.png"))

    blend_path = os.path.join(outdir, "turntable.blend")
    bpy.ops.wm.save_as_mainfile(filepath=blend_path)
    log("saved animated scene %s" % blend_path)


main()
