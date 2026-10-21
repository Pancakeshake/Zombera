"""Render a fitted blend from four angles, so placement can be judged before anything else is done to it.

    blender -b <fitted.blend> --python scripts/complete-asset/fit_preview.py -- \
        --outdir clothes-fit/build28/steps/04-fit --stem placement [--views front,side,back,three_quarter]

WHY. The fit's report is 40 numeric checks and not one of them says whether the collar sits on the neck or the
gloves close over the hands. Those are the failures a human catches in a glance and a stand-off figure reports
as fine, so the placement gets its own frames.

The armature modifier is REMOVED on every item before rendering, deliberately: the fit bakes weights, and a
weighted mesh at rest is the same shape as an unweighted one, but removing the modifier guarantees the picture
shows the PLACEMENT geometry and nothing a pose evaluation did to it.
"""

import math
import os
import sys

import bpy
import numpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

WIDTH, HEIGHT = 760, 1150
SAMPLES = 32
ANGLES = {"front": 0.0, "three_quarter": 38.0, "side": 90.0, "back": 180.0, "left": -55.0}


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"outdir": "clothes-fit", "stem": "placement", "views": "front,three_quarter,side,back",
           "centre": "", "scale": "", "keep": ""}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def keep_only(names):
    """Hide everything that is not part of what is being judged.

    A fitted blend is an EXPORT OF THE MASTER: it still holds the weapons, the vehicles, the female body, the
    camo outfit the master already had fitted, and the pre-remesh sources. Framed on all of that, one camera
    covers the whole scene and the garment under review ends up at the edge - which is exactly what the first
    run of this produced (frame width 3.17 m for a 2.0 m figure).
    """
    wanted = [name.strip() for name in names.split(",") if name.strip()]
    if not wanted:
        return 0
    hidden = 0
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        if any(obj.name == name for name in wanted):
            obj.hide_render = False
        else:
            obj.hide_render = True
            hidden += 1
    return hidden


def meshes():
    return [obj for obj in bpy.data.objects if obj.type == "MESH" and not obj.hide_render
            and not obj.name.startswith(cut_report.MARKER_PREFIXES)]


def strip_modifiers():
    removed = 0
    for obj in meshes():
        for modifier in [m for m in obj.modifiers if m.type == "ARMATURE"]:
            obj.modifiers.remove(modifier)
            removed += 1
    say("PREVIEW removed %d armature modifier(s)" % removed)


def studio():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = SAMPLES
    scene.cycles.use_denoising = False
    scene.render.resolution_x = WIDTH
    scene.render.resolution_y = HEIGHT
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    scene.view_settings.view_transform = "Standard"
    world = bpy.data.worlds.new("preview_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.17, 0.18, 0.20, 1.0)
    scene.world = world
    for name, energy, rotation in (("preview_key", 3.4, (56.0, 0.0, 34.0)),
                                   ("preview_fill", 1.5, (74.0, 0.0, -116.0)),
                                   ("preview_rim", 2.1, (110.0, 0.0, 196.0))):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = 0.16
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        bpy.context.scene.collection.objects.link(light)


def bounds():
    points = [obj.matrix_world @ Vector(corner) for obj in meshes() for corner in obj.bound_box]
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return low, high


def place(camera, centre, size, yaw):
    yaw_r = math.radians(yaw)
    direction = Vector((math.sin(yaw_r), -math.cos(yaw_r), 0.0))
    camera.location = centre + direction * (size * 3.0 + 2.0)
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()


def read(path):
    image = bpy.data.images.load(path, check_existing=False)
    width, height = image.size
    buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
    image.pixels.foreach_get(buffer)
    bpy.data.images.remove(image)
    return buffer.reshape(height, width, 4)


def main(argv):
    box = options(argv)
    if box["keep"]:
        say("PREVIEW hid %d object(s); keeping %s" % (keep_only(box["keep"]), box["keep"]))
    strip_modifiers()
    studio()
    low, high = bounds()
    centre = (low + high) * 0.5
    size = float(box["scale"]) if box["scale"] else (high.z - low.z) * 1.06
    if box["centre"]:
        centre = Vector([float(part) for part in box["centre"].split(",")])
    say("PREVIEW frame centre=(%+.3f,%+.3f,%+.3f) size=%.3f height=%.3f"
        % (centre.x, centre.y, centre.z, size, high.z - low.z))

    data = bpy.data.cameras.new("preview_camera")
    data.type = "ORTHO"
    data.ortho_scale = size * max(1.0, WIDTH / float(HEIGHT)) * 1.02
    camera = bpy.data.objects.new("preview_camera", data)
    bpy.context.scene.collection.objects.link(camera)
    bpy.context.scene.camera = camera

    os.makedirs(box["outdir"], exist_ok=True)
    made = []
    scene = bpy.context.scene
    for view in [part.strip() for part in box["views"].split(",") if part.strip()]:
        place(camera, centre, size, ANGLES.get(view, 0.0))
        path = os.path.join(box["outdir"], "%s-%s.png" % (box["stem"], view))
        scene.render.filepath = os.path.abspath(path)
        bpy.ops.render.render(write_still=True)
        say("PREVIEW_IMAGE %s" % path)
        made.append(path)

    if len(made) > 1:
        images = [read(path) for path in made]
        grid = numpy.concatenate(images, axis=1)
        out = bpy.data.images.new("preview_sheet", grid.shape[1], grid.shape[0], alpha=True)
        out.pixels.foreach_set(grid.ravel())
        out.filepath_raw = os.path.abspath(os.path.join(box["outdir"], "%s.png" % box["stem"]))
        out.file_format = "PNG"
        out.save()
        say("PREVIEW_SHEET %s" % out.filepath_raw)
    say("PREVIEW_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
