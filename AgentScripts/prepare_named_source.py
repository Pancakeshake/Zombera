"""Pull one object out of a .blend into a clean file under a chosen name.

Written for re-remeshing: `Shirt_1000.blend` holds both the 1,000-quad retopo and the dense pre-remesh
original that stage 1's --keep-source left behind, and the original is what a higher-density remesh has to
start from. It is appended into an EMPTY scene rather than extracted by deleting the other object, because
a file assembled by deletion produced an object that could not be selected at all (the retopo runbook's
finding 8) - appending never removes an object, so that state is unreachable.

Renaming is the point: the pipeline's stage names read `<target>` and `<target>_source`, so leaving the
dense original called `Shirt_source` would produce `Shirt_source_source` downstream.

Usage:
    blender --background --factory-startup --python prepare_named_source.py -- \
        --blend <in.blend> --object Shirt_source --name Shirt --output <out.blend>
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="prepare_named_source")
p.add_argument("--blend", required=True)
p.add_argument("--object", required=True)
p.add_argument("--name", required=True)
p.add_argument("--output", required=True)
opts = p.parse_args(args)

bpy.ops.wm.read_factory_settings(use_empty=True)
with bpy.data.libraries.load(opts.blend, link=False) as (src, dst):
    available = list(src.objects)
    if opts.object not in available:
        raise SystemExit("object %r not in %s; has %s" % (opts.object, opts.blend, available))
    dst.objects = [opts.object]
    dst.materials = list(src.materials)
    dst.images = list(src.images)

obj = bpy.data.objects.get(opts.object)
if obj is None:
    raise SystemExit("append reported success but %r is absent" % opts.object)

obj.name = opts.name
obj.data.name = "%s_mesh" % opts.name
bpy.context.scene.collection.objects.link(obj)

me = obj.data
print("PREP %s -> %r  verts=%d polys=%d tris=%d uv=%s mats=%s"
      % (opts.object, obj.name, len(me.vertices), len(me.polygons),
         sum(len(f.vertices) - 2 for f in me.polygons),
         [u.name for u in me.uv_layers], [s.material.name if s.material else None for s in obj.material_slots]))
print("PREP dims=(%.4f, %.4f, %.4f)" % tuple(obj.dimensions))

bpy.context.view_layer.update()
for o in list(bpy.data.objects):
    o.select_set(False)
obj.select_set(True)
bpy.context.view_layer.objects.active = obj
print("PREP selectable=%s selected=%d" % (obj.select_get(), len(bpy.context.selected_objects)))

os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=opts.output)
print("PREP SAVED %s (%.1f MB)" % (opts.output, os.path.getsize(opts.output) / 1024 / 1024))
print("DONE_PREP")
