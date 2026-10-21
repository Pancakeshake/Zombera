"""Replace a garment object in the master with an updated mesh from another file.

Written for a re-remesh: when the retopo is redone at a different density the object has to be swapped, but
everything else about it - its name, its collection, where it sits in the pipeline - must stay identical so
the fit, shape-edit, aperture, drape and skin stages all still address it by the same name.

The old object is removed by NAME after the append, and its removal happens last, so a failed append cannot
leave the master with no garment at all.

Usage:
    blender --background --factory-startup --python replace_garment.py -- <master.blend>
        --source <new.blend> --source-object Shirt --target Shirt_Retopo
        --collection Weighted_Optimised_Clothes [--report <txt>]
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="replace_garment")
p.add_argument("master")
p.add_argument("--source", required=True)
p.add_argument("--source-object", required=True)
p.add_argument("--target", required=True)
p.add_argument("--collection", default=None)
p.add_argument("--report", default=None)
opts = p.parse_args(args)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


bpy.ops.wm.open_mainfile(filepath=opts.master)
old = bpy.data.objects.get(opts.target)
log("REPLACE master=%s" % opts.master)
log("REPLACE old %r: %s" % (opts.target, "absent" if old is None else
                            "%d verts, %d polys, %d groups, parent=%s"
                            % (len(old.data.vertices), len(old.data.polygons),
                               len(old.vertex_groups), old.parent.name if old.parent else None)))

coll = bpy.data.collections.get(opts.collection) if opts.collection else None
if opts.collection and coll is None:
    raise SystemExit("no collection %r" % opts.collection)

with bpy.data.libraries.load(opts.source, link=False) as (src, dst):
    if opts.source_object not in list(src.objects):
        raise SystemExit("%r not in %s" % (opts.source_object, opts.source))
    dst.objects = [opts.source_object]
    dst.materials = list(src.materials)
    dst.images = list(src.images)

new = bpy.data.objects.get(opts.source_object)
if new is None:
    raise SystemExit("append reported success but %r is absent" % opts.source_object)
log("REPLACE appended %r: %d verts, %d polys, uv=%s"
    % (new.name, len(new.data.vertices), len(new.data.polygons),
       [u.name for u in new.data.uv_layers]))

# Rename the newcomer out of the way BEFORE the old one goes, so the two never collide on the name.
new.name = "%s_new" % opts.target
if old is not None:
    for c in list(old.users_collection):
        c.objects.unlink(old)
    mesh_name = old.data.name
    bpy.data.objects.remove(old, do_unlink=True)
    log("REPLACE removed the old %r" % opts.target)

new.name = opts.target
new.data.name = "%s_mesh" % opts.target
if coll is not None:
    for c in list(new.users_collection):
        c.objects.unlink(new)
    coll.objects.link(new)
    log("REPLACE linked into collection %r" % coll.name)

log("REPLACE now %r: %d verts, %d polys" % (new.name, len(new.data.vertices), len(new.data.polygons)))
bpy.ops.wm.save_mainfile()
log("REPLACE SAVED %s (%.1f MB)" % (opts.master, os.path.getsize(opts.master) / 1024 / 1024))
print("DONE_REPLACE")
