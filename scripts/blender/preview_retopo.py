"""Render a source-vs-retopo comparison sheet for one retopo_headless.py result.

Row of four: source front, result front, source back, result back. Each mesh is drawn
solid with its wireframe on top (Workbench), so the topology reads at a glance.
Both .blend files are only read, never saved.

Run:
  blender --background --factory-startup --python scripts/blender/preview_retopo.py -- `
    --source <garment.blend> --result <out-root>/<backend>/<Garment>_<quads>.blend `
    --object White_Shirt --label "decimate 1072 quads" --out <out-root>/preview-decimate.png
"""

import argparse
import math
import sys

import bpy
from mathutils import Matrix, Vector


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser(prog="preview_retopo")
    p.add_argument("--source", required=True)
    p.add_argument("--result", required=True)
    p.add_argument("--object", default=None)
    p.add_argument("--label", default="result")
    p.add_argument("--out", required=True)
    return p.parse_args(argv)


def load_mesh_object(path, name):
    with bpy.data.libraries.load(path) as (src, dst):
        names = [name] if name else src.objects
        dst.objects = list(names)
    meshes = [o for o in dst.objects if o is not None and o.type == "MESH"]
    if not meshes:
        raise RuntimeError("no mesh object %r in %s" % (name, path))
    obj = meshes[0]
    world = obj.matrix_world.copy()
    obj.parent = None
    obj.matrix_world = world
    obj.modifiers.clear()  # an armature modifier would pose it; compare the rest mesh
    bpy.context.scene.collection.objects.link(obj)
    return obj


def world_bounds(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def place(obj, slot_x, turn):
    """Centre obj at x=slot_x on the ground, optionally turned 180 deg to show the back."""
    if turn:  # via the matrix: the object may use quaternion rotation, which ignores rotation_euler
        obj.matrix_world = Matrix.Rotation(math.pi, 4, "Z") @ obj.matrix_world
        bpy.context.view_layer.update()
    lo, hi = world_bounds(obj)
    centre = (lo + hi) * 0.5
    obj.location += Vector((slot_x - centre.x, -centre.y, -lo.z))
    bpy.context.view_layer.update()


def add_wire(obj):
    wire = obj.copy()
    wire.data = obj.data
    bpy.context.scene.collection.objects.link(wire)
    mod = wire.modifiers.new("wire", "WIREFRAME")
    mod.thickness = 0.0015
    mod.use_replace = True
    wire.color = (0.05, 0.05, 0.08, 1.0)


def add_label(text, x, z, size=0.045):
    curve = bpy.data.curves.new("label", "FONT")
    curve.body = text
    curve.size = size
    curve.align_x = "CENTER"
    label = bpy.data.objects.new("label", curve)
    label.location = (x, -0.5, z)
    label.rotation_euler = (math.pi / 2, 0.0, 0.0)
    label.color = (0.1, 0.1, 0.1, 1.0)
    bpy.context.scene.collection.objects.link(label)


def setup_render(width, height):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "OBJECT"
    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.film_transparent = False
    if scene.world is None:
        scene.world = bpy.data.worlds.new("World")
    scene.world.color = (0.9, 0.9, 0.9)


def main():
    opts = parse_args()
    bpy.ops.wm.read_factory_settings(use_empty=True)
    setup_render(2000, 700)
    cols = [("source", opts.source, False), (opts.label, opts.result, False),
            ("source back", opts.source, True), (opts.label + " back", opts.result, True)]
    spacing, top = 0.0, 0.0
    objs = []
    for _, path, _ in cols:
        objs.append(load_mesh_object(path, opts.object))
    for obj in objs:
        lo, hi = world_bounds(obj)
        spacing = max(spacing, (hi.x - lo.x) * 1.15, (hi.y - lo.y) * 1.15)
        top = max(top, hi.z - lo.z)
    for i, ((label, _, turn), obj) in enumerate(zip(cols, objs)):
        x = (i - 1.5) * spacing
        obj.color = (0.78, 0.8, 0.84, 1.0)
        place(obj, x, turn)
        add_wire(obj)
        text = "%s (%d faces)" % (label, len(obj.data.polygons))
        # Shrink long labels so neighbours on narrow garments do not overlap.
        add_label(text, x, top + 0.04, min(0.045, 1.6 * spacing / len(text)))
    cam_data = bpy.data.cameras.new("cam")
    cam_data.type = "ORTHO"
    # Frame the whole row (meshes + labels) with a 10% margin; the old width-only scale cropped tall pants.
    bounds = [world_bounds(o) for o in objs]
    lo_x, hi_x = min(b[0].x for b in bounds), max(b[1].x for b in bounds)
    lo_z, hi_z = min(b[0].z for b in bounds), max(b[1].z for b in bounds) + 0.12
    aspect = bpy.context.scene.render.resolution_x / bpy.context.scene.render.resolution_y
    cam_data.ortho_scale = max(hi_x - lo_x, (hi_z - lo_z) * aspect) * 1.1
    cam = bpy.data.objects.new("cam", cam_data)
    cam.location = ((lo_x + hi_x) * 0.5, -10.0, (lo_z + hi_z) * 0.5)
    cam.rotation_euler = (math.pi / 2, 0.0, 0.0)
    bpy.context.scene.collection.objects.link(cam)
    bpy.context.scene.camera = cam
    bpy.context.scene.render.filepath = opts.out
    bpy.ops.render.render(write_still=True)
    print("PREVIEW_DONE %s" % opts.out, flush=True)


if __name__ == "__main__":
    main()
