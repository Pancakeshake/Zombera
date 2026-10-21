"""Render a row of characters from the front, for a lineup contact sheet.

The single-character renderer frames one mesh's own bounds, which is useless for a group. This frames the
whole row instead, with a lift ambient so dark clothing stays readable - the failure this exists to catch
is a character that renders white or smeared, and both are easy to miss under a single hard light.

Usage:
    blender -b --factory-startup --python scripts/blender/render_lineup.py -- ^
        --blend <lineup.blend> --out <png> [--res 1400] [--yaw 0]
"""
import argparse
import math
import sys

import bpy
from mathutils import Vector


def log(m):
    print("[lineup-render] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="render_lineup")
    p.add_argument("--blend", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--res", type=int, default=1400)
    p.add_argument("--yaw", type=float, default=0.0, help="0 = front, 180 = back")
    return p.parse_args(args)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not meshes:
        raise SystemExit("no meshes in %s" % opts.blend)

    bounds = meshes[0].bound_box and None
    lo = Vector((1e9, 1e9, 1e9))
    hi = Vector((-1e9, -1e9, -1e9))
    for o in meshes:
        for corner in o.bound_box:
            p = o.matrix_world @ Vector(corner)
            lo.x, lo.y, lo.z = min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)
            hi.x, hi.y, hi.z = max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)
    log("row bounds X[%.2f..%.2f] Z[%.2f..%.2f]  %d meshes"
        % (lo.x, hi.x, lo.z, hi.z, len(meshes)))

    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 48
    scene.cycles.use_denoising = False
    # A row of characters is wide and short, but a strip 250 px tall shows nothing. The height is fixed
    # at a usable size and the ORTHO scale then fits the row into the width, which is what actually
    # frames them.
    scene.render.resolution_x = opts.res
    scene.render.resolution_y = int(opts.res * 0.5)
    scene.render.film_transparent = False

    world = bpy.data.worlds.new("lineup_world")
    world.use_nodes = True
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.34, 0.35, 0.39, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    for i, (yaw, pitch, energy) in enumerate([(math.radians(-30), math.radians(58), 2.4),
                                              (math.radians(35), math.radians(72), 1.5),
                                              (math.radians(155), math.radians(68), 1.9)]):
        light = bpy.data.lights.new("key_%d" % i, type="SUN")
        light.energy = energy
        light.angle = math.radians(18)
        ob = bpy.data.objects.new("key_%d" % i, light)
        scene.collection.objects.link(ob)
        ob.rotation_euler = (pitch, 0.0, yaw)

    cam_data = bpy.data.cameras.new("lineup_cam")
    cam_data.type = "ORTHO"
    span_x = hi.x - lo.x
    cam_data.ortho_scale = span_x * 1.08
    cam = bpy.data.objects.new("lineup_cam", cam_data)
    scene.collection.objects.link(cam)

    cx = (lo.x + hi.x) / 2.0
    cz = (lo.z + hi.z) / 2.0
    a = math.radians(opts.yaw)
    dist = max(span_x, 2.0) * 2.0
    cam.location = (cx + dist * math.sin(a), -dist * math.cos(a), cz)
    cam.rotation_euler = (math.radians(90), 0.0, a)
    scene.camera = cam

    scene.render.filepath = opts.out
    scene.render.image_settings.file_format = "PNG"
    bpy.ops.render.render(write_still=True)
    log("wrote %s (%dx%d)" % (opts.out, scene.render.resolution_x, scene.render.resolution_y))
    log("DONE_LINEUP_RENDER")


main()
