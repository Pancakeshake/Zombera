r"""Pull one object out of a master .blend into a small working file, keeping its transform and material.

WHY NOT RETOPO THE MASTER DIRECTLY. `C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend` is 172 MB of hand-organised content and
the retopo stages open, rewrite and save the file they are given. Running them against the master would mean
every stage is one bug away from damaging it, and each stage would spend its time loading 18 objects and 77
images to work on one. Extracting first makes the working file ~10 MB, leaves the master untouched until
the single deliberate append at the end, and keeps the source object's world transform so the retopo lands
exactly where the original sits.

WHY NOT THE PROJECT FBX INSTEAD. Measured: the FBX files under
`Assets/01_Game/05_Combat/Weapons/Melee/<W>/Model/` are NORMALISED by `ExportWeaponsToInbox.py` to true
metres (Fire_Axe 0.75 m, Pool_cue 1.45 m), while the master's objects are the raw **1.91 m** models — and
they are not uniformly scaled copies of each other either (the master's axe is 0.7733 x 0.1395 x 1.9107
against the FBX's 0.2913 x 0.0365 x 0.7500, so the thickness ratio alone differs by 3.8x). Retopoing the
FBX and appending the result would drop a differently-proportioned, 2.5x-smaller axe beside the original.
The master is also the better texture source: all 77 images are packed, so there is nothing to relink.

WHY APPEND RATHER THAN DELETE. This script used to open the master and delete the 17 other objects. The
file it produced contained an object that **could not be selected**: `select_set(True)` returned without
raising, `select_get()` stayed False, and `bpy.context.selected_objects` stayed empty, in a file where the
same calls on a fresh object work. Stage 1's `select_only()` therefore selected nothing and
`qremesher.remesh()` refused with "You must select one and only one object" — a failure that reads as a bug
in the retopo stage and is actually a bug in how the input file was assembled. Appending into an empty
scene never removes an object, so the state it produced is not reachable.

Usage:
    blender --background --factory-startup --python extract-weapon-source.py -- \\
        --blend C:\Users\codyc\OneDrive\Desktop\GameDev\Blender_Game_Assets\Weapons\Weapons.blend --object Fire_Axe --output artifacts\\pipeline\\Fire_Axe_source.blend
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="extract-weapon-source")
p.add_argument("--blend", required=True)
p.add_argument("--object", required=True)
p.add_argument("--output", required=True)
p.add_argument("--rename-to", dest="rename_to", default=None,
               help="rename the extracted object (and its mesh) to this, so later stages can address it by "
                    "the asset's name rather than whatever the source file happened to call it")
opts = p.parse_args(args)

print("EXTRACT blend=%s" % opts.blend)
print("EXTRACT object=%r" % opts.object)

# An empty scene to append into, so the only thing in the file is what we put there.
bpy.ops.wm.read_factory_settings(use_empty=True)

with bpy.data.libraries.load(opts.blend, link=False) as (src, dst):
    available = list(src.objects)
    if opts.object not in available:
        raise SystemExit("object %r not found in %s; it has: %s" % (opts.object, opts.blend, available))
    # The object's mesh, material and images come across as its dependencies - which is why this route
    # needs no image bookkeeping, unlike deleting everything else and hoping the survivors are the right 4.
    dst.objects = [opts.object]
    dst.materials = list(src.materials)
    dst.images = list(src.images)

target = bpy.data.objects.get(opts.object)
if target is None:
    raise SystemExit("append reported success but %r is not in bpy.data.objects" % opts.object)

# Optionally rename, so the rest of the pipeline can address the asset by its own name. A standalone source
# blend usually holds one generically-named object (`Mesh_0`), and every later stage takes `--object <name>`;
# renaming here means none of them needs a special case for where the asset came from.
if opts.rename_to:
    old = target.name
    target.name = opts.rename_to
    target.data.name = opts.rename_to
    print("EXTRACT renamed %r -> %r" % (old, target.name))

world = target.matrix_world.copy()
bpy.context.scene.collection.objects.link(target)
# Keep the saved world frame: an object from an excluded collection (build383 fitted.blend "Clothes Source") carries a
# stale location (x ~0.48 m) while its world matrix is the origin, and the first depsgraph update would move it there.
target.matrix_world = world

loc, rot, scale = target.matrix_world.decompose()
print("EXTRACT world loc=(%.4f, %.4f, %.4f) scale=(%.4f, %.4f, %.4f)"
      % (loc.x, loc.y, loc.z, scale.x, scale.y, scale.z))
print("EXTRACT verts=%d polys=%d dims=(%.4f, %.4f, %.4f)"
      % (len(target.data.vertices), len(target.data.polygons), *target.dimensions))

keep_images = set()
for mat in target.data.materials:
    if mat is None or not mat.use_nodes:
        continue
    for node in mat.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image is not None:
            keep_images.add(node.image.name)
            print("EXTRACT material %r samples %r (%dx%d, packed=%s)"
                  % (mat.name, node.image.name, node.image.size[0], node.image.size[1],
                     node.image.packed_file is not None))

for img in list(bpy.data.images):
    if img.name not in keep_images:
        bpy.data.images.remove(img)

# SELECT AND ACTIVATE IT. `bpy.ops.qremesher.remesh()` refuses with "You must select one and only one
# object" when nothing is selected, and stage 1 calls it directly. A freshly appended object is not
# selected, so without this the retopo stage fails on a file that looks perfectly normal.
bpy.context.view_layer.update()
for obj in list(bpy.context.view_layer.objects):
    if obj is not None:
        obj.select_set(False)
target.select_set(True)
bpy.context.view_layer.objects.active = target

print("EXTRACT collections=%s  target in %s"
      % ([(c.name, [o.name for o in c.objects]) for c in bpy.data.collections],
         [c.name for c in target.users_collection]))
print("EXTRACT remaining: objects=%d meshes=%d materials=%d images=%d"
      % (len(bpy.data.objects), len(bpy.data.meshes), len(bpy.data.materials), len(bpy.data.images)))
print("EXTRACT selectable=%s selected=%d"
      % (target.select_get(), len([o for o in bpy.context.selected_objects if o is not None])))

os.makedirs(os.path.dirname(os.path.abspath(opts.output)), exist_ok=True)
bpy.context.preferences.filepaths.save_version = 0
bpy.ops.wm.save_as_mainfile(filepath=opts.output)
print("EXTRACT SAVED %s (%.1f MB)" % (opts.output, os.path.getsize(opts.output) / 1024 / 1024))
print("DONE_EXTRACT")
