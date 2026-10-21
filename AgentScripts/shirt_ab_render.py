r"""Render the MASTER garment and the EXPORTED garment alone, same camera, same light.

WHY A DIFFERENTIAL AND NOT ANOTHER NUMBER. Every fit metric this project has produced has been an
aggregate over the whole garment, and aggregates have twice now hidden a gross error - a 180 degree
rotation, and a rest-vs-posed mesh. A visual A/B of the two artefacts cannot do that: if the export
differs from the master, it is visible at a glance.

Renders, into --outdir:
    master-front.png / master-back.png    the Shirt_Shell object as the blend holds it
    export-front.png / export-back.png    the FBX the pipeline actually consumes

Run:
    blender --background <master.blend> --python AgentScripts\shirt_ab_render.py -- \
        --mesh Shirt_Shell --fbx <export.fbx> --outdir <tmp>
"""

import os
import sys

import bpy
from mathutils import Vector

FRONT = Vector((0.0, -1.0, 0.06))
BACK = Vector((0.0, 1.0, 0.06))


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
    for candidate in ("BLENDER_EEVEE", "BLENDER_EEVEE_NEXT", "CYCLES", "BLENDER_WORKBENCH"):
        if candidate in available:
            scene.render.engine = candidate
            return candidate
    return scene.render.engine


def setup(width=560, height=700):
    scene = bpy.context.scene
    pick_engine(scene)
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.film_transparent = False

    world = bpy.data.worlds.get("ab") or bpy.data.worlds.new("ab")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.10, 0.11, 0.13, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    for name, rotation, energy in (("key", (0.95, 0.15, 0.6), 4.0),
                                   ("fill", (1.2, -0.9, -2.4), 1.6)):
        light_data = bpy.data.lights.new(name, type="SUN")
        light_data.energy = energy
        light = bpy.data.objects.new(name, light_data)
        light.rotation_euler = rotation
        scene.collection.objects.link(light)

    cam_data = bpy.data.cameras.new("ab_cam")
    cam_data.lens = 60
    cam = bpy.data.objects.new("ab_cam", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam
    return cam


def garment_points(only=None):
    """Vertices to frame the camera on.

    `only` matters: without it the master render framed EVERY mesh in the blend (cars, weapons, other
    characters) and the shirt came out a few pixels tall in the middle of the scene.
    """
    points = []
    for obj in ([only] if only is not None else bpy.data.objects):
        if obj is None or obj.type != "MESH":
            continue
        matrix = obj.matrix_world
        points.extend(matrix @ vertex.co for vertex in obj.data.vertices)
    return points


def shoot(cam, tag, outdir, only=None):
    points = garment_points(only)
    if not points:
        raise SystemExit("no mesh geometry to render")
    low = [min(p[i] for p in points) for i in range(3)]
    high = [max(p[i] for p in points) for i in range(3)]
    centre = Vector(((low[0] + high[0]) / 2, (low[1] + high[1]) / 2, (low[2] + high[2]) / 2))
    reach = max(high[i] - low[i] for i in range(3))

    for name, direction in (("front", FRONT), ("back", BACK)):
        cam.location = centre + direction.normalized() * reach * 1.9
        cam.rotation_euler = (centre - cam.location).to_track_quat("-Z", "Y").to_euler()
        path = os.path.join(outdir, "%s-%s.png" % (tag, name))
        bpy.context.scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        print("[ab] wrote %s  (bounds %s .. %s)"
              % (path, [round(v, 3) for v in low], [round(v, 3) for v in high]))


def hide_everything_except(keep):
    for obj in bpy.data.objects:
        if obj.type != "MESH":
            continue
        obj.hide_render = obj is not keep


def main():
    opts = parse_args()
    name = opts.get("mesh", "Shirt_Shell")
    fbx = opts.get("fbx")
    outdir = opts.get("outdir") or os.environ.get("TEMP", ".")
    os.makedirs(outdir, exist_ok=True)

    cam = setup()

    # 1. the MASTER, with the eyes of the scene shut so nothing else is in frame
    master = bpy.data.objects.get(name)
    if master is None:
        raise SystemExit("mesh %r not in the blend" % name)
    hide_everything_except(master)
    shoot(cam, "master", outdir, only=master)

    # 2. the EXPORT, in a scene of its own
    bpy.ops.wm.read_homefile(use_empty=True)
    if not fbx or not os.path.exists(fbx):
        raise SystemExit("--fbx missing or not found: %r" % fbx)
    bpy.ops.import_scene.fbx(filepath=fbx)
    cam = setup()
    shoot(cam, "export", outdir)


main()
