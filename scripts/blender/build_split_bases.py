"""Split build261.blend into three self-contained parts and a linked master.

Usage:
    blender --background --factory-startup --python scripts/blender/build_split_bases.py -- --part clothes
    ... --part props | zombies | master | all

The source build is opened read-only and is never saved. Every output is refused if it already exists.
Parts keep only their top-level collections (all descendants, names, hierarchy, custom properties and
view-layer states untouched), remove every other object/collection, then recursively purge only what
became unused. Packed images stay packed. The master links the parts with relative library paths in
the source's top-level order and copies anything that lived directly in the scene root / world.
"""

import argparse
import json
import os
import sys

import bpy

PROJECT = r"A:\Zombera"
SOURCE = os.path.join(PROJECT, "clothes-fit", "build261.blend")
OUT_DIR = os.path.join(PROJECT, "clothes-fit")
PARTS = {
    "clothes": (os.path.join(OUT_DIR, "clothes-base.blend"), [
        "UMA", "Clothes Source", "Weighted_Optimised_Clothes_Male",
        "Weighted_Optimised_Clothes_Female", "Clothes Retopo",
    ]),
    "props": (os.path.join(OUT_DIR, "props-base.blend"), [
        "Throwables", "Guns", "Gun_Weapon_Attachment", "Tools", "Melee", "Bows",
        "Explosives", "Vehicles",
    ]),
    "zombies": (os.path.join(OUT_DIR, "zombies-base.blend"), ["Zombies"]),
}
MASTER = os.path.join(OUT_DIR, "base-master.blend")


def say(text):
    print(text, flush=True)


def fail(message):
    raise SystemExit("SPLIT_REFUSED: " + message)


def checked_output(path):
    if os.path.exists(path):
        fail("refusing to overwrite existing %s" % path)
    if os.path.abspath(path) == os.path.abspath(SOURCE):
        fail("output equals source")


def collection_tree(root):
    """Every collection in root's subtree, root included."""
    names = [root.name]
    for child in root.children:
        names.extend(collection_tree(child))
    return names


def object_names_under(collection):
    names = {obj.name for obj in collection.objects}
    for child in collection.children:
        names.update(object_names_under(child))
    return names


def remove_collection_tree(collection):
    for child in list(collection.children):
        remove_collection_tree(child)
    bpy.data.collections.remove(collection)


def prune_part(keep_names):
    """Leave exactly the top-level collections in keep_names and the objects they contain."""
    scene = bpy.context.scene
    existing = {c.name: c for c in scene.collection.children}
    missing = [name for name in keep_names if name not in existing]
    if missing:
        fail("source is missing top-level collections: %s" % missing)
    doomed = [c for c in list(scene.collection.children) if c.name not in keep_names]
    keep_objects = set()
    for name in keep_names:
        keep_objects.update(object_names_under(existing[name]))
    for collection in doomed:
        say("SPLIT_REMOVE|%s|objects=%d" % (collection.name, len(object_names_under(collection))))
        scene.collection.children.unlink(collection)
        remove_collection_tree(collection)

    # Remove objects that are not under a kept top-level collection. They are the removed parts'
    # objects, plus any direct scene-root object (which belongs in the master, not in a part).
    for obj in list(bpy.data.objects):
        if obj.name not in keep_objects:
            bpy.data.objects.remove(obj, do_unlink=True)

    # Any collection not in the kept tree is now parentless; drop it explicitly so purge cannot leave
    # empty duplicates behind in bpy.data.collections.
    keep_collections = set()
    for name in keep_names:
        keep_collections.update(collection_tree(bpy.data.collections[name]))
    for collection in list(bpy.data.collections):
        if collection.name not in keep_collections:
            bpy.data.collections.remove(collection)

    removed_total = 0
    for _ in range(32):
        removed = bpy.data.orphans_purge(do_local_ids=True, do_linked_ids=True, do_recursive=True)
        removed_total += int(removed or 0)
        if not removed:
            break
    say("SPLIT_PURGE|removed=%d" % removed_total)
    return sorted(keep_objects)


def part_stats(path):
    return {
        "path": path,
        "bytes": os.path.getsize(path) if os.path.exists(path) else 0,
        "objects": len(bpy.context.scene.objects),
        "meshes": sum(1 for o in bpy.context.scene.objects if o.type == "MESH"),
        "images": len(bpy.data.images),
        "packed_images": sum(1 for i in bpy.data.images if i.packed_file is not None),
        "collections": len(bpy.data.collections),
        "top_level": [c.name for c in bpy.context.scene.collection.children],
    }


def build_part(kind):
    out, keep = PARTS[kind]
    checked_output(out)
    say("SPLIT_OPEN|%s|keep=%s" % (SOURCE, ",".join(keep)))
    bpy.ops.wm.open_mainfile(filepath=SOURCE, load_ui=False, use_scripts=False)
    bpy.context.preferences.filepaths.save_version = 0
    if os.path.abspath(bpy.data.filepath) != os.path.abspath(SOURCE):
        fail("opened %s, expected %s" % (bpy.data.filepath, SOURCE))
    top = [c.name for c in bpy.context.scene.collection.children]
    say("SPLIT_SOURCE|objects=%d|images=%d|top=%s"
        % (len(bpy.context.scene.objects), len(bpy.data.images), ",".join(top)))
    prune_part(keep)
    bpy.context.view_layer.update()
    kept_top = [c.name for c in bpy.context.scene.collection.children]
    if kept_top != keep:
        fail("top-level order after prune is %s, expected %s" % (kept_top, keep))
    stats = part_stats(out)
    say("SPLIT_SAVE|%s" % json.dumps(stats, sort_keys=True))
    bpy.ops.wm.save_as_mainfile(filepath=out, check_existing=False, compress=False,
                                relative_remap=False)
    if not os.path.exists(out):
        fail("save reported success but %s is absent" % out)
    stats = part_stats(out)
    say("SPLIT_DONE|%s" % json.dumps(stats, sort_keys=True))


def capture_master_source():
    """Read root/world/order from the source, then reset to an empty file."""
    bpy.ops.wm.open_mainfile(filepath=SOURCE, load_ui=False, use_scripts=False)
    bpy.context.preferences.filepaths.save_version = 0
    scene = bpy.context.scene
    info = {
        "top_level": [c.name for c in scene.collection.children],
        "root_objects": sorted(obj.name for obj in scene.collection.objects),
        "world": scene.world.name if scene.world is not None else None,
        "scene_props": {k: scene[k] for k in scene.keys()},
        "unit_system": scene.unit_settings.system,
        "scale_length": scene.unit_settings.scale_length,
        "length_unit": scene.unit_settings.length_unit,
        "render_engine": scene.render.engine,
        "resolution_x": scene.render.resolution_x,
        "resolution_y": scene.render.resolution_y,
        "fps": scene.render.fps,
    }
    say("MASTER_SOURCE|%s" % json.dumps({
        "top_level": info["top_level"],
        "root_objects": info["root_objects"],
        "world": info["world"],
    }, sort_keys=True))
    return info


def append_master_root(info):
    """Append the source's direct scene-root objects and world into the empty master."""
    wanted_objects = info["root_objects"]
    wanted_world = info["world"]
    if not wanted_objects and not wanted_world:
        return []
    with bpy.data.libraries.load(SOURCE, link=False, relative=True) as (src, dst):
        if wanted_objects:
            if any(name not in src.objects for name in wanted_objects):
                fail("scene-root object vanished from source")
            dst.objects = list(wanted_objects)
        if wanted_world:
            if wanted_world not in src.worlds:
                fail("world %r vanished from source" % wanted_world)
            dst.worlds = [wanted_world]
    scene = bpy.context.scene
    for name in wanted_objects:
        obj = bpy.data.objects.get(name)
        if obj is None:
            fail("append did not create scene-root object %r" % name)
        scene.collection.objects.link(obj)
    if wanted_world:
        world = bpy.data.worlds.get(wanted_world)
        if world is None:
            fail("append did not create world %r" % wanted_world)
        scene.world = world
    return wanted_objects


def apply_master_scene_settings(info):
    scene = bpy.context.scene
    for key, value in info["scene_props"].items():
        try:
            scene[key] = value
        except Exception as exc:  # noqa: BLE001 - report a non-copyable prop instead of hiding it
            say("MASTER_SCENE_PROP_SKIP|%s|%s" % (key, exc))
    scene.unit_settings.system = info["unit_system"]
    scene.unit_settings.scale_length = info["scale_length"]
    scene.unit_settings.length_unit = info["length_unit"]
    scene.render.engine = info["render_engine"]
    scene.render.resolution_x = info["resolution_x"]
    scene.render.resolution_y = info["resolution_y"]
    scene.render.fps = info["fps"]


def link_collection(part_path, collection_name):
    with bpy.data.libraries.load(part_path, link=True, relative=True) as (src, dst):
        if collection_name not in src.collections:
            fail("%s does not contain collection %r" % (part_path, collection_name))
        dst.collections = [collection_name]
    collection = bpy.data.collections.get(collection_name)
    if collection is None or collection.library is None:
        fail("link did not produce linked collection %r from %s" % (collection_name, part_path))
    bpy.context.scene.collection.children.link(collection)
    return collection


def build_master():
    checked_output(MASTER)
    info = capture_master_source()

    owners = {}
    for kind, (_out, keep) in PARTS.items():
        for name in keep:
            owners[name] = PARTS[kind][0]
    if set(info["top_level"]) != set(owners):
        fail("source top-level list changed: %s" % info["top_level"])

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.preferences.filepaths.save_version = 0
    appended = append_master_root(info)
    apply_master_scene_settings(info)

    for name in info["top_level"]:
        part_path = owners[name]
        if not os.path.exists(part_path):
            fail("part missing before master link: %s" % part_path)
        collection = link_collection(part_path, name)
        say("MASTER_LINK|%s|%s|%s" % (name, os.path.basename(part_path),
                                       collection.library.filepath))

    # Force every linked file to a relative path beside the master, regardless of how the loader
    # resolved it while the master was still unsaved. Every part lives in OUT_DIR, so the basename
    # is the correct relative path and works whether the loader stored an absolute or // path.
    for library in bpy.data.libraries:
        library.filepath = "//" + os.path.basename(library.filepath.replace("\\", "/"))
        say("MASTER_LIBRARY|%s" % library.filepath)

    bpy.context.view_layer.update()
    stats = {
        "path": MASTER,
        "bytes": os.path.getsize(MASTER) if os.path.exists(MASTER) else 0,
        "objects": len(bpy.context.scene.objects),
        "collections": [c.name for c in bpy.context.scene.collection.children],
        "libraries": [lib.filepath for lib in bpy.data.libraries],
        "root_appended": appended,
        "world": bpy.context.scene.world.name if bpy.context.scene.world else None,
    }
    say("MASTER_SAVE|%s" % json.dumps(stats, sort_keys=True))
    bpy.ops.wm.save_as_mainfile(filepath=MASTER, check_existing=False, compress=False,
                                relative_remap=True)
    if not os.path.exists(MASTER):
        fail("save reported success but %s is absent" % MASTER)
    stats["bytes"] = os.path.getsize(MASTER)
    say("MASTER_DONE|%s" % json.dumps(stats, sort_keys=True))


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    parser = argparse.ArgumentParser(prog="build_split_bases")
    parser.add_argument("--part", required=True,
                        choices=["clothes", "props", "zombies", "master", "all"])
    opts = parser.parse_args(args)
    if not os.path.exists(SOURCE):
        fail("source missing: %s" % SOURCE)
    if opts.part == "all":
        for path in [PARTS["clothes"][0], PARTS["props"][0], PARTS["zombies"][0], MASTER]:
            checked_output(path)
        for kind in ("clothes", "props", "zombies"):
            build_part(kind)
        build_master()
    elif opts.part == "master":
        build_master()
    else:
        build_part(opts.part)


main()
