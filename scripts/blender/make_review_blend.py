"""Cut a large fitted blend down to just what a garment review needs, and save it elsewhere.

WHY. `clothes-fit/build<N>/steps/04-fit/fitted.blend` is an EXPORT OF THE MASTER - 355 MB holding the
weapons, the vehicles, the female body, the camo outfit the master already had, and every pre-remesh source.
Opening that to look at one sleeve is slow and the viewport is full of things that are not the garment, and
saving it from a GUI window risks writing over the artifact every measurement refers to.

So this keeps the named objects (plus their armature) and drops the rest into a small file the Blender GUI
opens instantly. It NEVER writes to the source: the source is only opened, and the output must be a
different path.

Run:
    blender -b <fitted.blend> --python scripts/blender/make_review_blend.py -- \
        --keep "Swat Armour_M,UMA_Human_Male,Hips" --out A:\Zombera\clothes-fit\sleeve-review.blend
"""

import os
import sys

import bpy

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
opts = {}
key = None
for token in argv:
    if token.startswith("--"):
        key = token[2:]
        opts[key] = True
    elif key:
        opts[key] = token
        key = None

keep = [name.strip() for name in str(opts.get("keep", "")).split(",") if name.strip()]
out = opts.get("out")
if not keep:
    raise SystemExit("--keep names nothing")
if not out:
    raise SystemExit("--out is required")
if os.path.abspath(out) == os.path.abspath(bpy.data.filepath):
    raise SystemExit("--out is the file that was opened; refusing to overwrite the source")

# Roots to delete: anything that is not kept, is not a child of something kept, and is not the rig. Deleting
# a parent would take its kept children with it, so children are reparented first.
protected = set(keep)
for name in keep:
    obj = bpy.data.objects.get(name)
    if obj is None:
        raise SystemExit("kept object %r is not in this blend" % name)
    parent = obj.parent
    while parent is not None:              # keep the whole ancestor chain, then unparent only the leaf
        protected.add(parent.name)
        parent = parent.parent

bodies = [o for o in bpy.data.objects if o.name in protected]
for obj in bodies:
    if obj.name in keep and obj.parent is not None:
        world = obj.matrix_world.copy()
        obj.parent = None
        obj.matrix_world = world

removed = 0
for obj in list(bpy.data.objects):
    if obj.name in protected:
        continue
    bpy.data.objects.remove(obj, do_unlink=True)
    removed += 1

# Purge datablocks nothing uses now, so the file is small - meshes and images dominate a fitted blend.
for collection in (bpy.data.meshes, bpy.data.materials, bpy.data.images, bpy.data.armatures,
                   bpy.data.actions, bpy.data.cameras, bpy.data.lights):
    for block in list(collection):
        if block.users == 0 and not block.use_fake_user:
            collection.remove(block)

kept = sorted(o.name for o in bpy.data.objects)
print("[review] removed %d object(s); kept %d: %s" % (removed, len(kept), ", ".join(kept)), flush=True)
print("[review] images left: %d" % len(bpy.data.images), flush=True)
os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(out))
print("[review] saved %s (%.1f MB)" % (out, os.path.getsize(out) / 1024 / 1024), flush=True)
