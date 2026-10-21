"""PUT EVERY CUT ITEM IN ONE BLEND, in a row, so a human can orbit them together and look for errors.

    blender -b --factory-startup --python scripts/complete-asset/cut_review.py -- \
        --item "Swat Armour=clothes-fit/build28/steps/02-cut/cut-armour.blend" [--item ...] \
        --out clothes-fit/build28/review-cut.blend [--render review-cut.png]

WHY. The cut stage writes ONE blend per item, because each is a separate Blender run over its own padded
source. Reviewing five of them means opening five files and holding five framings in your head, which is how
a collar that lost its back or a boot with two ankle holes survives a review: it is obvious side by side and
invisible one at a time.

Each item is offset along X by its own width plus a gap, so nothing overlaps, and every object keeps its own
materials and armature - this file is for looking at, not for the pipeline to consume.
"""

import math
import os
import sys

import bpy
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import cut_report  # noqa: E402

GAP = 0.22


def say(message=""):
    print(message, flush=True)


def options(argv):
    box = {"items": [], "out": "", "render": ""}
    i = 0
    while i < len(argv):
        if argv[i] == "--item" and i + 1 < len(argv):
            box["items"].append(argv[i + 1])
            i += 2
        elif argv[i] == "--out" and i + 1 < len(argv):
            box["out"] = argv[i + 1]
            i += 2
        elif argv[i] == "--render" and i + 1 < len(argv):
            box["render"] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def append_item(blend, object_name):
    """Only the named item and its two siblings.

    NOT every object in the file: the armour's cut blend is small and holds two meshes, but the pants, boots,
    gloves and helmet ones were saved from 323 MB padded scenes and hold 45 objects each - appending those put
    161,935 faces per item in the review and laid the row out to 204 metres wide.
    """
    wanted = [name for name in (object_name, object_name + "_source", object_name + "_decision")]
    before = {obj.name for obj in bpy.data.objects}
    with bpy.data.libraries.load(os.path.abspath(blend), link=False) as (source, target):
        target.objects = [name for name in wanted if name in source.objects]
    fresh = [obj for obj in bpy.data.objects if obj.name not in before]
    for obj in fresh:
        if not obj.users_collection:
            bpy.context.scene.collection.objects.link(obj)
    return [obj for obj in fresh if obj.type == "MESH" and not obj.name.startswith(cut_report.MARKER_PREFIXES)]


def bounds(objects):
    points = [obj.matrix_world @ Vector(corner) for obj in objects for corner in obj.bound_box]
    if not points:
        return Vector((0.0, 0.0, 0.0)), Vector((1.0, 1.0, 1.0))
    low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
    high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
    return low, high


def studio():
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 24
    scene.cycles.use_denoising = False
    scene.render.image_settings.file_format = "PNG"
    world = bpy.data.worlds.new("review_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.17, 0.19, 1.0)
    scene.world = world
    for name, energy, rotation in (("review_key", 3.2, (58.0, 0.0, 38.0)),
                                   ("review_fill", 1.6, (72.0, 0.0, -118.0)),
                                   ("review_rim", 2.0, (108.0, 0.0, 200.0))):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        data.angle = 0.14
        light = bpy.data.objects.new(name, data)
        light.rotation_euler = tuple(math.radians(v) for v in rotation)
        bpy.context.scene.collection.objects.link(light)


def main(argv):
    box = options(argv)
    if not box["items"] or not box["out"]:
        say("REVIEW_FAIL pass --item and --out")
        return
    for stale in list(bpy.data.objects):
        bpy.data.objects.remove(stale, do_unlink=True)

    cursor = 0.0
    placed = []
    for spec in box["items"]:
        if "=" not in spec or "|" not in spec:
            say("REVIEW_SKIP %r - needs label=blend|object" % spec)
            continue
        label, rest = spec.split("=", 1)
        blend, object_name = rest.split("|", 1)
        if not os.path.exists(blend):
            say("REVIEW_SKIP %s - no blend at %s" % (label, blend))
            continue
        meshes = append_item(blend, object_name)
        if not meshes:
            say("REVIEW_SKIP %s - no mesh in %s" % (label, blend))
            continue
        low, high = bounds(meshes)
        width = max(high.x - low.x, 1e-3)
        shift = cursor - low.x
        for obj in meshes:
            obj.location.x += shift
        bpy.context.view_layer.update()
        placed.append({"label": label, "objects": [o.name for o in meshes], "width": width,
                       "centre": cursor + width / 2.0,
                       "faces": sum(len(o.data.polygons) for o in meshes)})
        say("REVIEW_ITEM %-14s meshes=%-2d faces=%-5d width=%.3f at x=%.3f"
            % (label, len(meshes), placed[-1]["faces"], width, cursor))
        cursor += width + width * GAP

    if not placed:
        say("REVIEW_FAIL nothing placed")
        return

    studio()
    low, high = bounds([bpy.data.objects[o] for row in placed for o in row["objects"]])
    centre = (low + high) * 0.5
    span = max((high - low).x, (high - low).z * 1.78, 0.5)
    data = bpy.data.cameras.new("review_camera")
    data.type = "ORTHO"
    data.ortho_scale = span * 1.06
    camera = bpy.data.objects.new("review_camera", data)
    bpy.context.scene.collection.objects.link(camera)
    bpy.context.scene.camera = camera
    direction = Vector((0.0, -1.0, 0.0))
    camera.location = centre + direction * (span * 3.0 + 2.0)
    camera.rotation_euler = (centre - camera.location).to_track_quat("-Z", "Y").to_euler()

    for row in placed:
        cut_report.make_label(row["label"], "REVIEW_label_%d" % int(row["centre"] * 1000),
                              row["centre"], low.y - 0.25, high.z + 0.06,
                              max(0.02, span * 0.018), facing="front")

    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(box["out"]))
    say("REVIEW_BLEND %s" % box["out"])
    if box["render"]:
        scene = bpy.context.scene
        scene.render.resolution_x, scene.render.resolution_y = 2400, 1200
        scene.render.filepath = os.path.abspath(box["render"])
        bpy.ops.render.render(write_still=True)
        say("REVIEW_PNG %s" % box["render"])
    say("REVIEW_DONE items=%d" % len(placed))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
