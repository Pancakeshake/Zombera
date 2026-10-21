"""Strip a garment's binding: no vertex groups, no armature parenting, no armature modifier.

WHAT THIS IS FOR. A skinned garment is not freely placeable - its vertices are driven by the rig, so moving
the object fights the armature and the weights are tied to bone positions. To place and experiment with a
garment by hand you want plain geometry with its material intact.

The world transform is PRESERVED across the unparenting. Setting `parent = None` alone relocates the mesh,
because the vertices are stored in local space and the parent's transform was doing part of the work -
assigning `matrix_world` back afterwards is what keeps it exactly where it was.

The material and its baked textures are left untouched, so the result still renders textured.

Usage:
    blender --background --factory-startup --python unweight_garment.py -- <file.blend>
        --garment Shirt_Retopo [--collection Clothes] [--report <txt>] [--dry-run]
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="unweight_garment")
p.add_argument("file")
p.add_argument("--garment", required=True)
p.add_argument("--collection", default=None, help="move it here so it is easy to find in the outliner")
p.add_argument("--report", default=None)
p.add_argument("--dry-run", action="store_true")
opts = p.parse_args(args)

lines = []


def log(text):
    print(text, flush=True)
    lines.append(text)
    if opts.report:
        with open(opts.report, "w") as fh:
            fh.write("\n".join(lines) + "\n")


bpy.ops.wm.open_mainfile(filepath=opts.file)
obj = bpy.data.objects.get(opts.garment)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r" % opts.garment)

log("UNWEIGHT file=%s" % opts.file)
log("UNWEIGHT %r before: verts=%d groups=%d parent=%s modifiers=%s"
    % (obj.name, len(obj.data.vertices), len(obj.vertex_groups),
       obj.parent.name if obj.parent else None, [(m.type) for m in obj.modifiers]))

if opts.dry_run:
    log("UNWEIGHT dry-run: nothing changed")
    print("DONE_UNWEIGHT")
    raise SystemExit(0)

world = obj.matrix_world.copy()

# Capture the group names first: removing one invalidates the RNA of the others still in the list.
group_names = [g.name for g in obj.vertex_groups]
for name in group_names:
    vg = obj.vertex_groups.get(name)
    if vg is not None:
        obj.vertex_groups.remove(vg)
log("UNWEIGHT removed %d vertex group(s)" % len(group_names))

removed = []
for m in list(obj.modifiers):
    if m.type == "ARMATURE":
        obj.modifiers.remove(m)
        removed.append("ARMATURE")
log("UNWEIGHT removed modifiers: %s" % (removed or "none"))

if obj.parent is not None:
    obj.parent = None
    obj.matrix_world = world          # restores the position the parent was supplying
    log("UNWEIGHT unparented; world transform restored")

if opts.collection:
    coll = bpy.data.collections.get(opts.collection)
    if coll is None:
        coll = bpy.data.collections.new(opts.collection)
        bpy.context.scene.collection.children.link(coll)
    for c in list(obj.users_collection):
        c.objects.unlink(obj)
    coll.objects.link(obj)
    log("UNWEIGHT moved into collection %r" % coll.name)

log("UNWEIGHT %r after: verts=%d groups=%d parent=%s modifiers=%s"
    % (obj.name, len(obj.data.vertices), len(obj.vertex_groups),
       obj.parent.name if obj.parent else None, [m.type for m in obj.modifiers]))
lo = obj.matrix_world.translation
log("UNWEIGHT object loc=(%.4f, %.4f, %.4f) scale=%s"
    % (lo.x, lo.y, lo.z, tuple(round(v, 4) for v in obj.matrix_world.to_scale())))

bpy.ops.wm.save_mainfile()
log("UNWEIGHT SAVED %s (%.1f MB)" % (opts.file, os.path.getsize(opts.file) / 1024 / 1024))
print("DONE_UNWEIGHT")
