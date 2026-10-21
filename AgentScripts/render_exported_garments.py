"""Render the EXPORTED FBXes, re-imported from the inbox, to see what Unity will actually receive.

WHY RENDER THE FILES RATHER THAN THE SCENE THEY CAME FROM. Everything else in the export is a number that
can be right while the result is wrong - a garment can be skinned, weighted and UV-mapped and still be
inside-out, half a metre too low, or facing backwards. A render of the re-imported file is the only check
that sees all of that at once.

Orientation is the specific thing under test. In the master's world space the character faces -Y (foot->toe
is (0.434, -0.901), the nose is at y -0.145 against a head at -0.023). The exporter deliberately does NOT
apply the 180 degree spin the previous garment exporter needed, so the front view here must show the hat's
brim and the toes, and the back view must show the backpack.

A reference body is appended when one is available, because a garment that is correctly oriented but the
wrong SIZE only shows against the body it is meant to fit.
"""

import math
import os
import sys

import bpy
from mathutils import Vector

INBOX = r"A:\Zombera\Assets\00_Inbox\Models"
OUT = r"A:\Zombera\artifacts\uma-export\renders"
BODY = r"A:\Zombera\artifacts\uma-quad-body\Body_Min.blend"

ITEMS = ["Shirt_White", "Camo_Pants", "Backpack", "Boots", "Camo_Hat"]
RESOLUTION = 900


def clean_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_item(item):
    path = os.path.join(INBOX, item, item + ".fbx")
    if not os.path.isfile(path):
        print("MISSING %s" % path)
        return None
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=True)
    return [o for o in bpy.data.objects if o not in before and o.type == "MESH"]


def append_body():
    if not os.path.isfile(BODY):
        print("no reference body at %s" % BODY)
        return 0
    before = set(bpy.data.objects)
    with bpy.data.libraries.load(BODY, link=False) as (src, dst):
        dst.objects = [n for n in src.objects if n.lower().startswith("uma")]
    added = 0
    for obj in bpy.data.objects:
        if obj in before or obj.type != "MESH":
            continue
        if not obj.users_collection:
            bpy.context.scene.collection.objects.link(obj)
        obj.hide_render = False
        added += 1
    print("appended %d body meshes" % added)
    return added


def scene_bounds():
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for obj in bpy.context.scene.objects:
        if obj.type != "MESH" or obj.hide_render:
            continue
        for vertex in obj.data.vertices:
            world = obj.matrix_world @ vertex.co
            for i in range(3):
                lo[i] = min(lo[i], world[i])
                hi[i] = max(hi[i], world[i])
    return lo, hi


def add_camera(lo, hi, direction, name):
    centre = (lo + hi) * 0.5
    extent = max((hi - lo).x, (hi - lo).y, (hi - lo).z)

    data = bpy.data.cameras.new(name)
    data.type = "ORTHO"
    data.ortho_scale = extent * 1.25
    camera = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(camera)

    camera.location = centre + direction * (extent * 3.0)
    # Aim at the centre: build the rotation from the view vector.
    forward = (centre - camera.location).normalized()
    camera.rotation_euler = forward.to_track_quat("-Z", "Y").to_euler()
    return camera


def add_lights():
    for name, direction, energy in (("key", Vector((0.6, -1.0, 0.7)), 4.0),
                                    ("fill", Vector((-0.8, -0.6, 0.3)), 2.0),
                                    ("rim", Vector((0.0, 1.0, 0.5)), 2.5)):
        data = bpy.data.lights.new(name, type="SUN")
        data.energy = energy
        obj = bpy.data.objects.new(name, data)
        bpy.context.scene.collection.objects.link(obj)
        obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()


def configure_render():
    scene = bpy.context.scene
    for engine in ("BLENDER_EEVEE_NEXT", "BLENDER_EEVEE", "BLENDER_WORKBENCH"):
        try:
            scene.render.engine = engine
            break
        except TypeError:
            continue
    print("engine=%s" % scene.render.engine)
    scene.render.resolution_x = RESOLUTION
    scene.render.resolution_y = RESOLUTION
    scene.render.film_transparent = False
    world = bpy.data.worlds.new("W")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.05, 0.05, 0.06, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world


def render_views(tag, body_present):
    lo, hi = scene_bounds()
    print("%s bounds x %.3f..%.3f  y %.3f..%.3f  z %.3f..%.3f"
          % (tag, lo.x, hi.x, lo.y, hi.y, lo.z, hi.z))

    os.makedirs(OUT, exist_ok=True)
    # The character faces -Y, so FRONT is a camera on the -Y side looking back at it.
    views = {
        "front": Vector((0.0, -1.0, 0.0)),
        "back": Vector((0.0, 1.0, 0.0)),
        "left": Vector((1.0, 0.0, 0.0)),
        "threequarter": Vector((-0.8, -1.0, 0.35)),
    }

    for name, direction in views.items():
        camera = add_camera(lo, hi, direction.normalized(), "cam_" + name)
        bpy.context.scene.camera = camera
        path = os.path.join(OUT, "%s_%s.png" % (tag, name))
        bpy.context.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        print("  wrote %s" % path)
        bpy.data.objects.remove(camera, do_unlink=True)


def main():
    clean_scene()
    configure_render()
    add_lights()

    appended = append_body()
    imported = []
    for item in ITEMS:
        meshes = import_item(item)
        if meshes:
            imported.append(item)
            print("imported %-14s meshes=%s" % (item, [m.name for m in meshes]))

    print("imported %d/%d items" % (len(imported), len(ITEMS)))
    render_views("outfit_body" if appended else "outfit", appended)
    print("RENDER_DONE")


main()
