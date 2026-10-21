"""Render a source mesh and its retopo from the same camera so the two can be compared directly.

WHY CLAY AS WELL AS TEXTURED. A textured render is the wrong instrument for judging a retopo, because the
baked albedo carries all the original surface detail and hides the geometry underneath. A retopo that has
lost the blade's bevel, or faceted the handle into a polygon, still renders as a convincing axe once the
normal map is applied. So each object is rendered twice from an identical camera:

    <name>_textured.png   what the asset will look like in game
    <name>_clay.png       flat grey - silhouette, faceting and lost bevels are visible here

Four views per object (front/side/back/top) because a single angle hides whichever feature it happens to
face away from, and an axe is thin in exactly one axis.

Usage:
    blender --background --factory-startup --python render-retopo-compare.py -- \\
        --source <file> --source-object Axe --retopo <file> --retopo-object Axe --out <dir>
"""
import math
import os
import sys

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []


def opt(name, default=None):
    return args[args.index(name) + 1] if name in args else default


SOURCE = opt("--source")
SOURCE_OBJ = opt("--source-object")
RETOPO = opt("--retopo")
RETOPO_OBJ = opt("--retopo-object")
OUT = opt("--out", "artifacts/retopo-compare")
RES = int(opt("--res", "700"))

if not all([SOURCE, RETOPO, OUT]):
    raise SystemExit("usage: ... -- --source <f> --retopo <f> --out <dir>")

os.makedirs(OUT, exist_ok=True)


def load(path, object_name):
    ext = os.path.splitext(path)[1].lower()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    if ext == ".blend":
        bpy.ops.wm.open_mainfile(filepath=path)
    elif ext == ".fbx":
        bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False)
    else:
        raise SystemExit("unsupported: %s" % ext)

    obj = bpy.data.objects.get(object_name) if object_name else None
    if obj is None:
        meshes = [o for o in bpy.data.objects if o.type == "MESH"]
        if not meshes:
            raise SystemExit("no mesh in %s" % path)
        # A `--keep-source` output holds BOTH the retopo and the pre-remesh copy named "<name>_source",
        # and the copy is by far the denser of the two - so "largest mesh" silently picks the SOURCE and
        # the retopo renders as an empty frame. Prefer anything that is not a keep-source copy.
        candidates = [o for o in meshes if not o.name.endswith("_source")] or meshes
        obj = max(candidates, key=lambda o: len(o.data.polygons))
    return obj


def hide_others(keep):
    """Only the object under test is visible, so a leftover source copy cannot appear in the frame.

    The subject itself has to be UN-hidden: `--keep-source` sets `hide_render=True` on its copy, and a
    hidden object is skipped by the renderer - measured, every retopo view came back as uniform
    background because the copy chosen above was hidden.
    """
    keep.hide_render = False
    keep.hide_viewport = False
    for o in bpy.data.objects:
        if o.type == "MESH" and o is not keep:
            o.hide_render = True
            o.hide_viewport = True


def setup_scene(obj):
    scene = bpy.context.scene
    for engine in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "CYCLES"):
        try:
            scene.render.engine = engine
            break
        except TypeError:
            continue
    scene.render.resolution_x = RES
    scene.render.resolution_y = RES
    scene.render.film_transparent = False

    # Neutral mid-grey world so nothing is lit by the character's own emission.
    world = bpy.data.worlds.new("w")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    # Three-point rig, sized to the object so a 75 cm axe and a 1.7 m character both frame correctly.
    span = max(obj.dimensions)
    for name, loc, energy in (
        ("key", (1.4, -1.6, 1.6), 4.0),
        ("fill", (-1.8, -0.9, 0.5), 1.6),
        ("rim", (0.2, 1.8, 1.4), 3.0),
    ):
        light_data = bpy.data.lights.new(name, type="AREA")
        light_data.energy = energy * (span ** 2) * 60.0
        light_data.size = span * 1.5
        light = bpy.data.objects.new(name, light_data)
        light.location = Vector(loc) * span
        direction = Vector((0, 0, 0)) - light.location
        light.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        bpy.context.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("cam")
    cam_data.lens = 60
    cam = bpy.data.objects.new("cam", cam_data)
    bpy.context.collection.objects.link(cam)
    scene.camera = cam
    return cam


def frame(cam, obj, angle_deg):
    """Place the camera on a circle around the object, distance derived from its size."""
    centre = Vector(((obj.bound_box[0][0] + obj.bound_box[6][0]) / 2,
                     (obj.bound_box[0][1] + obj.bound_box[6][1]) / 2,
                     (obj.bound_box[0][2] + obj.bound_box[6][2]) / 2))
    centre = obj.matrix_world @ centre
    radius = max(obj.dimensions) * 1.9

    # Elevation 12 degrees so the top face reads without the view becoming a plan.
    elev = math.radians(12)
    a = math.radians(angle_deg)
    offset = Vector((math.cos(a) * math.cos(elev), math.sin(a) * math.cos(elev), math.sin(elev))) * radius
    cam.location = centre + offset
    cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()


def set_clay(obj):
    mat = bpy.data.materials.new("clay")
    mat.use_nodes = True
    bsdf = next(n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED")
    bsdf.inputs["Base Color"].default_value = (0.62, 0.62, 0.64, 1.0)
    bsdf.inputs["Roughness"].default_value = 0.55
    bsdf.inputs["Metallic"].default_value = 0.0
    obj.data.materials.clear()
    obj.data.materials.append(mat)


def render(tag, cam, angle, path):
    frame(cam, TAG_OBJ, angle)
    bpy.context.scene.render.filepath = path
    bpy.ops.render.render(write_still=True)
    print("RENDER %-28s -> %s" % (tag, os.path.basename(path)), flush=True)


for label, path, obj_name in (("source", SOURCE, SOURCE_OBJ), ("retopo", RETOPO, RETOPO_OBJ)):
    TAG_OBJ = load(path, obj_name)
    hide_others(TAG_OBJ)
    cam = setup_scene(TAG_OBJ)
    dims = TAG_OBJ.dimensions
    print("LOAD %s %r verts=%d polys=%d dims=(%.4f, %.4f, %.4f)"
          % (label, TAG_OBJ.name, len(TAG_OBJ.data.vertices), len(TAG_OBJ.data.polygons),
             dims.x, dims.y, dims.z), flush=True)

    for angle, view in ((0, "front"), (90, "side"), (45, "threequarter")):
        render("%s-%s-textured" % (label, view), cam, angle,
               os.path.join(OUT, "%s_%s_textured.png" % (label, view)))

    set_clay(TAG_OBJ)
    for angle, view in ((0, "front"), (90, "side"), (45, "threequarter")):
        render("%s-%s-clay" % (label, view), cam, angle,
               os.path.join(OUT, "%s_%s_clay.png" % (label, view)))

print("DONE_COMPARE")
