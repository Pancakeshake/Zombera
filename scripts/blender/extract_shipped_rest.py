"""A11: save the shipped <garment>_M (or _F) at the rig's rest pose as an unrigged source blend.

For garments whose unrigged QR mesh and shipped mesh list their polygons in a different order
(twin shoes, shorts with loose verts) the probe cannot carry the QR frame onto the fit, so the
candidate starts from the shipped mesh itself and the probe runs with --qr-shipped.
blender --background <fitted.blend> --python extract_shipped_rest.py -- --object Red_Joggers_M --rename-to Red_Joggers --output <src.blend>
"""
import argparse
import sys

import bpy


def main():
    argv = sys.argv[sys.argv.index("--") + 1:]
    p = argparse.ArgumentParser(prog="extract_shipped_rest")
    p.add_argument("--object", required=True)
    p.add_argument("--rename-to", required=True)
    p.add_argument("--output", required=True)
    opts = p.parse_args(argv)
    src = bpy.data.objects[opts.object]
    bpy.context.view_layer.update()
    mesh = src.data.copy()                      # undeformed data, as the probe's world_coords(ref) reads it
    mesh.transform(src.matrix_world)            # world frame, the frame the probe measures in
    for o in list(bpy.data.objects):
        bpy.data.objects.remove(o, do_unlink=True)
    obj = bpy.data.objects.new(opts.rename_to, mesh)
    mesh.name = opts.rename_to
    bpy.context.scene.collection.objects.link(obj)
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.wm.save_as_mainfile(filepath=opts.output)
    print("SHIPPED_REST %s verts=%d polys=%d" % (opts.rename_to, len(mesh.vertices), len(mesh.polygons)), flush=True)


if __name__ == "__main__":
    main()
