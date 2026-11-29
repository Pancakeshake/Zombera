"""A13: put the extraction's textured <g> into a stage-1 blend as <g>_source, the object qr_bake_textures.py bakes from.

    blender --background --factory-startup --python scripts/blender/attach_bake_source.py -- \
        --blend <last step>.blend --source <work>/<g>_source.blend --object <g> --output <work>/<g>_<quads>.blend

Headless prep steps (hat rebuild, glove shell, source fair) replace or reshape <g>, so the <g>_source they carry
is not the authored, textured mesh. This drops any <g>_source and appends the extraction's <g> under that name.
"""
import argparse
import sys

import bpy
from mathutils import Vector


def centre(obj):
    pts = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    return sum(pts, Vector()) / 8.0


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    p = argparse.ArgumentParser(prog="attach_bake_source")
    for flag in ("--blend", "--source", "--object", "--output"):
        p.add_argument(flag, required=True)
    opts = p.parse_args(argv)
    bpy.ops.wm.open_mainfile(filepath=opts.blend)
    g, name = opts.object, opts.object + "_source"
    old = bpy.data.objects.get(name)
    if old is not None:
        bpy.data.objects.remove(old, do_unlink=True)
    with bpy.data.libraries.load(opts.source, link=False) as (_src, dst):
        dst.objects = [g]
    src = dst.objects[0]
    if src is None:
        raise SystemExit("object %r not found in %s" % (g, opts.source))
    src.name = name
    bpy.context.scene.collection.objects.link(src)
    delta = (centre(bpy.data.objects[g]) - centre(src)).length * 1000.0
    print("ATTACH %s <- %s centre_delta_mm=%.1f" % (name, opts.source, delta), flush=True)
    bpy.ops.wm.save_as_mainfile(filepath=opts.output, copy=True)
    print("ATTACH_DONE output=%s" % opts.output, flush=True)


if __name__ == "__main__":
    main()
