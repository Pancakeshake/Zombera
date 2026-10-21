"""Render a rigged character front and back so its TEXTURE MAPPING is visible.

A stats table cannot tell a correct texture from a smeared one - both report the same vertex count and the
same atlas coverage. The failure this exists to catch is a UV layout reused after decimation: the islands
stretch, and the model reads as streaks of colour running along limbs.

Three lights at low intensity plus a lift ambient, so the material is legible without any one face going
to black, and the camera frames the mesh's own bounds so scale cannot be misread.

Usage:
    blender -b --factory-startup --python scripts/blender/render_character_check.py -- ^
        --blend <file.blend> --out <png> [--object char1] [--res 420]
"""
import argparse
import math
import sys

import bpy
from mathutils import Vector


def log(m):
    print("[rc] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="render_character_check")
    p.add_argument("--blend", required=True)
    p.add_argument("--out", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--res", type=int, default=420)
    return p.parse_args(args)


def render_one(obj, out, res, angle_deg):
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 32
    scene.cycles.use_denoising = False
    scene.render.resolution_x = res
    scene.render.resolution_y = int(res * 1.25)
    scene.render.film_transparent = False

    world = bpy.data.worlds.new("rc_world")
    world.use_nodes = True
    # A lift ambient keeps the dark tactical gear readable; without it the model is a silhouette and a
    # texture problem is indistinguishable from a lighting one.
    world.node_tree.nodes["Background"].inputs[0].default_value = (0.35, 0.36, 0.40, 1.0)
    world.node_tree.nodes["Background"].inputs[1].default_value = 1.0
    scene.world = world

    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    centre = (lo + hi) / 2.0
    height = hi.z - lo.z

    for i, (yaw, pitch, energy) in enumerate([(math.radians(-35), math.radians(55), 2.2),
                                              (math.radians(40), math.radians(75), 1.4),
                                              (math.radians(160), math.radians(70), 1.8)]):
        light = bpy.data.lights.new("rc_key_%d" % i, type="SUN")
        light.energy = energy
        light.angle = math.radians(20)
        lo_obj = bpy.data.objects.new("rc_key_%d" % i, light)
        scene.collection.objects.link(lo_obj)
        lo_obj.rotation_euler = (pitch, 0.0, yaw)

    cam_data = bpy.data.cameras.new("rc_cam")
    cam_data.lens = 55
    cam = bpy.data.objects.new("rc_cam", cam_data)
    scene.collection.objects.link(cam)
    dist = height * 1.9
    a = math.radians(angle_deg)
    cam.location = (centre.x + dist * math.sin(a), centre.y - dist * math.cos(a), centre.z + height * 0.06)
    cam.rotation_euler = (math.radians(90), 0.0, a)
    scene.camera = cam

    scene.render.filepath = out
    scene.render.image_settings.file_format = "PNG"
    bpy.ops.render.render(write_still=True)
    log("wrote %s" % out)


def main():
    opts = parse_opts()
    bpy.ops.wm.open_mainfile(filepath=opts.blend)

    obj = bpy.data.objects.get(opts.object) if opts.object else None
    if obj is None:
        # Prefer a mesh that actually has an image in its material, so we are looking at a textured model.
        best = None
        for o in [c for c in bpy.data.objects if c.type == "MESH"]:
            if o.name.startswith("Retopo_"):
                continue
            textured = any(n.type == "TEX_IMAGE" and n.image is not None
                           for m in o.data.materials if m and m.use_nodes
                           for n in m.node_tree.nodes)
            if textured and (best is None or len(o.data.vertices) < len(best.data.vertices)):
                best = o
        obj = best or next((o for o in bpy.data.objects if o.type == "MESH"), None)
    if obj is None:
        raise SystemExit("no mesh")

    textured = sum(1 for m in obj.data.materials if m and m.use_nodes
                   for n in m.node_tree.nodes if n.type == "TEX_IMAGE" and n.image is not None)
    log("rendering '%s' verts=%d polys=%d uv=%s texture nodes=%d"
        % (obj.name, len(obj.data.vertices), len(obj.data.polygons),
           [l.name for l in obj.data.uv_layers] or "NONE", textured))

    render_one(obj, opts.out.replace(".png", "_front.png"), opts.res, 0)
    render_one(obj, opts.out.replace(".png", "_back.png"), opts.res, 180)
    log("DONE_RC")


main()
