"""Put every LOD tier of one asset side by side in a single .blend, for comparison.

WHY A SCENE RATHER THAN OPENING ONE TIER AT A TIME. A LOD chain is judged by comparing its tiers, and
opening three files in turn means holding the previous one in your head. Side by side, the question "does
LOD2 still read as the same vehicle" is answered by looking at it - and a tier that has lost its wheels, its
roof rack or its silhouette is obvious in a way no triangle count shows.

Each tier is placed under an EMPTY named after its label, and the whole tier is offset along X. The empty is
what makes the scene navigable: the Outliner shows LOD0 / LOD1 / LOD2 with the body and its four parented
wheels beneath each, which is also the readiest way to confirm the parenting survived into the file.

Usage:
    blender -b --factory-startup --python assemble-lod-showcase.py -- ^
        --blends <LOD0.blend>,<LOD1.blend>,<LOD2.blend> ^
        --labels LOD0,LOD1,LOD2 --out <showcase.blend> [--spacing 6.0]
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="assemble-lod-showcase")
p.add_argument("--blends", required=True)
p.add_argument("--labels", default=None)
p.add_argument("--out", required=True)
p.add_argument("--spacing", type=float, default=6.0)
p.add_argument("--per-row", dest="per_row", type=int, default=0,
               help="wrap the row into a grid of this many columns (0 = one long row). A fleet of vehicles "
                    "x several tiers is far too long to read as a single row")
p.add_argument("--row-spacing", dest="row_spacing", type=float, default=8.0)
opts = p.parse_args(args)

BLENDS = [b.strip() for b in opts.blends.split(",") if b.strip()]
LABELS = ([l.strip() for l in opts.labels.split(",")] if opts.labels
          else ["LOD%d" % i for i in range(len(BLENDS))])
if len(LABELS) != len(BLENDS):
    raise SystemExit("--labels has %d entries for %d blends" % (len(LABELS), len(BLENDS)))

bpy.ops.wm.read_factory_settings(use_empty=True)

# Measured across every tier so the whole row can be framed as one thing, and reported so a tier that came
# out at the wrong SCALE is visible as a number rather than only as an odd-looking row.
lo = [float("inf")] * 3
hi = [float("-inf")] * 3

for i, (path, label) in enumerate(zip(BLENDS, LABELS)):
    if not os.path.isfile(path):
        raise SystemExit("missing %s" % path)

    before = {o.name for o in bpy.data.objects}
    before_imgs = {n.name for n in bpy.data.images}
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        dst.objects = list(src.objects)
        dst.materials = list(src.materials)
        dst.images = list(src.images)
    new = [o for o in bpy.data.objects if o.name not in before]
    if not new:
        raise SystemExit("appending %s brought in no objects" % path)

    # LINK THEM TO THE SCENE. `bpy.data.libraries.load` APPENDS the datablocks but does NOT link them into
    # any collection, so an appended object sits in `bpy.data.objects` with zero users - it is visible to
    # every line of this script and Blender silently purges it on save. Measured: the first version of this
    # scene reported "objects=5 tris=9992 children of body: [...]" for every tier and the saved file
    # contained three empty parents and nothing else.
    #
    # This is the same failure as the one recorded in `extract-weapon-source.py`, arriving from the other
    # side: there an appended object could not be SELECTED, here it cannot be SAVED. Both come from treating
    # an append as if it placed the object in the scene.
    for o in new:
        try:
            bpy.context.scene.collection.objects.link(o)
        except RuntimeError:
            pass  # already linked to this collection

    root = bpy.data.objects.new(label, None)
    root.empty_display_type = "PLAIN_AXES"
    root.empty_display_size = 1.0
    bpy.context.scene.collection.objects.link(root)

    # Only TOP-LEVEL objects are reparented to the tier root. A wheel already parented to its body must stay
    # there, or the hierarchy this scene exists to show is flattened on the way in.
    tops = [o for o in new if o.parent is None]
    for o in tops:
        keep = o.matrix_world.copy()
        o.parent = root
        o.matrix_parent_inverse = root.matrix_world.inverted()
        o.matrix_world = keep

    # Offset the ROOT, so the whole tier - body and its children - moves as one. Moving each object
    # individually would break the parenting it was just given.
    col = i % opts.per_row if opts.per_row > 0 else i
    row = (i // opts.per_row) if opts.per_row > 0 else 0
    root.location.x = opts.spacing * col
    root.location.y = -opts.row_spacing * row

    bpy.context.view_layer.update()
    meshes = [o for o in new if o.type == "MESH"]
    tris = sum(sum(len(pp.vertices) - 2 for pp in o.data.polygons) for o in meshes)
    dims = [0.0] * 3
    for o in meshes:
        for c in o.bound_box:
            w = o.matrix_world @ __import__("mathutils").Vector(c)
            for a in range(3):
                lo[a] = min(lo[a], w[a])
                hi[a] = max(hi[a], w[a])
    biggest = max(meshes, key=lambda o: len(o.data.polygons))
    dims = biggest.dimensions
    kids = [o.name for o in new if o.parent is not None and o.parent is not root]
    print("SHOWCASE %-6s objects=%-2d tris=%-6d root=%-6s size=(%.3f, %.3f, %.3f)  children of body: %s"
          % (label, len(meshes), tris, biggest.name, dims.x, dims.y, dims.z, kids))

bpy.context.view_layer.update()
print("SHOWCASE row spans X %.3f..%.3f  Y %.3f..%.3f  Z %.3f..%.3f"
      % (lo[0], hi[0], lo[1], hi[1], lo[2], hi[2]))

os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=opts.out)
print("SHOWCASE SAVED %s (%.1f MB)" % (opts.out, os.path.getsize(opts.out) / 1024 / 1024))
print("DONE_SHOWCASE")
