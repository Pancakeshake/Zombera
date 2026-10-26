"""Write a NEW base copy with one `<Item>_retopo` replaced by a fresh stage-1 remesh.

This is the ONLY way a fresh remesh enters the retopo library. `pipeline.py --promote-retopo`
refuses unless the source build's fit gate passed for the item; this script then:

  1. opens `--base` (read-only: it is never saved),
  2. removes the old `<Item>_retopo` object, keeping its child collection,
  3. appends the raw remesh from `--retopo`, renamed `<Item>_retopo`, and adopts the live
     `Clothes Source` object's matrix exactly as `build_retopo_base.py` did,
  4. re-stamps `source_hash` (reusing `build_retopo_base.source_hash`, not a second hash),
     `budget`, `quads`, `settings`, `engine`, `from_build`, `from_path`, `padded_path`,
     `shipped_fit_build`, `retopo_kind`, `approved`,
  5. saves `--out`, refusing to overwrite any existing file.

Run headless (the caller passes every stamped value so the pipeline owns the row's settings):

    blender --background --factory-startup --python scripts\\blender\\promote_retopo.py -- \\
        --base clothes-fit\\build261.blend --item Long_shirt --retopo retopo-build262\\work\\Long_shirt_1000.blend \\
        --out clothes-fit\\build262.blend --source-object Long_shirt --budget 1000 \\
        --settings '{"remesh_split":"none",...}' --from-build 262 --from-path ... --padded-path ... \\
        --shipped-fit-build 262
"""
import argparse
import json
import os
import sys

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import build_retopo_base  # noqa: E402  (append_object + the one hash contract)

PROPS = ("source_hash", "budget", "quads", "settings", "engine", "from_build", "from_path",
         "padded_path", "shipped_fit_build", "retopo_kind", "approved")


def parse_args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="promote-retopo")
    p.add_argument("--base", required=True)
    p.add_argument("--item", required=True)
    p.add_argument("--retopo", required=True, help="the build's stage-1 raw remesh .blend")
    p.add_argument("--out", required=True)
    p.add_argument("--source-object", dest="source_object", required=True)
    p.add_argument("--budget", type=int, required=True)
    p.add_argument("--settings", required=True, help="canonical settings JSON")
    p.add_argument("--from-build", dest="from_build", type=int, required=True)
    p.add_argument("--from-path", dest="from_path", default="")
    p.add_argument("--padded-path", dest="padded_path", default="")
    p.add_argument("--shipped-fit-build", dest="shipped_fit_build", type=int, default=0)
    p.add_argument("--approved", default="")
    p.add_argument("--set", dest="set_name", default="", help="`<set> Retopo` collection to use")
    return p.parse_args(args)


def target_collection(item, set_name):
    if set_name:
        collection = bpy.data.collections.get(set_name + " Retopo")
        if collection is not None:
            return collection
    for collection in bpy.data.collections:
        if collection.name.endswith(" Retopo") and item + "_retopo" in collection.objects:
            return collection
    root = bpy.data.collections.get("Clothes Retopo")
    if root is not None:
        return root
    raise RuntimeError("no Clothes Retopo collection to put %s_retopo in" % item)


def main():
    opts = parse_args()
    if os.path.exists(opts.out):
        raise SystemExit("refusing to overwrite existing %s" % opts.out)
    if not os.path.exists(opts.retopo):
        raise SystemExit("raw remesh not found: %s" % opts.retopo)

    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.open_mainfile(filepath=opts.base)
    source = bpy.data.objects.get(opts.source_object)
    if source is None:
        raise SystemExit("base has no Clothes Source object %r" % opts.source_object)

    old = bpy.data.objects.get(opts.item + "_retopo")
    collections = list(old.users_collection) if old is not None else []
    collection = collections[0] if collections else target_collection(opts.item, opts.set_name)
    if old is not None:
        bpy.data.objects.remove(old, do_unlink=True)

    old_images = {img.name for img in bpy.data.images}
    new = build_retopo_base.append_object(opts.retopo, opts.item)
    for owner in list(new.users_collection):
        owner.objects.unlink(new)
    collection.objects.link(new)
    world = new.matrix_world.copy()
    new.parent = None
    new.matrix_world = source.matrix_world if world.is_identity else world

    props = {
        "source_hash": build_retopo_base.source_hash(source),
        "budget": int(opts.budget),
        "quads": len(new.data.polygons),
        "settings": json.dumps(json.loads(opts.settings), sort_keys=True),
        "engine": "quad_remesher",
        "from_build": int(opts.from_build),
        "from_path": opts.from_path,
        "padded_path": opts.padded_path,
        "shipped_fit_build": int(opts.shipped_fit_build),
        "retopo_kind": "raw",
        "approved": opts.approved or "promoted build %d" % opts.from_build,
    }
    for key, value in props.items():
        new[key] = value

    # Appending materials can drag their packed textures in; the library is geometry.
    dropped = []
    for image in list(bpy.data.images):
        if image.name not in old_images and image.packed_file:
            dropped.append(image.name)
            bpy.data.images.remove(image)

    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    print("PROMOTE|" + json.dumps({
        "out": opts.out, "item": opts.item, "object": new.name,
        "collection": collection.name, "faces": props["quads"],
        "from_build": props["from_build"], "source_hash": props["source_hash"],
        "images_dropped": dropped,
    }, sort_keys=True))


if __name__ == "__main__":
    main()
