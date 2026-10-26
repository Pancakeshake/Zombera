"""Create clothes-fit/build261.blend = build218.blend + a `Clothes Retopo` library.

This script only CREATES the new base file.  It never saves build218, never runs
Quad Remesher and never changes the pipeline.  The approved-retopo resolution
lives in `scripts/complete-asset/retopo_manifest.py` (pure Python); this file is
the bpy half that appends the geometry and stamps the custom properties.

Hash contract (reused by the retopo-reuse probe, do not fork it):
    sha1( for v in vertices:  "%.6f,%.6f,%.6f\n" % local_co
          for p in polygons:  ",".join(vertex indices) + "\n" )
"""
import bpy
import hashlib
import json
import os
import sys

ROOT = r"A:\Zombera"
CLOTHES = os.path.join(ROOT, "clothes-fit")
BASE = os.path.join(CLOTHES, "build218.blend")
OUT = os.path.join(CLOTHES, "build261.blend")
LOG_DIR = os.path.join(CLOTHES, "build261")
sys.path.insert(0, os.path.join(ROOT, "scripts", "complete-asset"))
import retopo_manifest  # noqa: E402


def source_hash(obj):
    digest = hashlib.sha1()
    for vert in obj.data.vertices:
        digest.update(("%.6f,%.6f,%.6f\n" % (vert.co.x, vert.co.y, vert.co.z)).encode())
    for poly in obj.data.polygons:
        digest.update((",".join(str(i) for i in poly.vertices) + "\n").encode())
    return digest.hexdigest()


def find_object(item, names):
    """Pick the retopo object, never the `<Item>_source` pre-remesh copy."""
    exact = [n for n in names if n == item]
    if exact:
        return exact[0]
    squashed = [n for n in names if n.replace(" ", "_") == item.replace(" ", "_")]
    if squashed:
        return squashed[0]
    candidates = [n for n in names if n.startswith(item) and not n.endswith("_source")]
    return candidates[0] if len(candidates) == 1 else None


def append_object(path, item):
    with bpy.data.libraries.load(path, link=False) as (src, dst):
        mesh_names = list(src.objects)
        dst.objects = mesh_names
    meshes = [o for o in dst.objects if o is not None and o.type == 'MESH']
    names = [o.name for o in meshes]
    chosen_name = find_object(item, names)
    if chosen_name is None:
        raise RuntimeError("%s: no retopo object among %s in %s" % (item, names[:8], path))
    chosen = bpy.data.objects[chosen_name]
    for obj in meshes:
        if obj is not chosen:
            bpy.data.objects.remove(obj, do_unlink=True)
    chosen.name = item + "_retopo"
    return chosen


def new_collection(name, parent):
    """Always a NEW collection, named `<set> Retopo`: the set name itself already exists under
    `Clothes Source`, and Blender would otherwise suffix the twin as `Boots.001`."""
    coll = bpy.data.collections.new(name + " Retopo")
    parent.children.link(coll)
    return coll


def main():
    if os.path.exists(OUT):
        raise SystemExit("refusing to overwrite existing %s" % OUT)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.open_mainfile(filepath=BASE)
    records = retopo_manifest.resolve()
    source_root = bpy.data.collections.get("Clothes Source")
    if source_root is None:
        raise RuntimeError("build218 has no 'Clothes Source' collection")
    source_sets = [c.name for c in source_root.children]

    root = bpy.data.collections.new("Clothes Retopo")
    bpy.context.scene.collection.children.link(root)
    root.hide_viewport = False
    root.hide_render = False
    children = {name: new_collection(name, root) for name in source_sets}

    old_images = {img.name for img in bpy.data.images}
    built, skipped = [], []
    for rec in records:
        item = rec["item"]
        if rec["retopo_kind"] == "MISSING":
            skipped.append(rec)
            continue
        src = bpy.data.objects.get(rec["source_object"])
        if src is None:
            raise RuntimeError("%s: no Clothes Source object %r" % (item, rec["source_object"]))
        obj = append_object(rec["from_path"], item)
        set_name = rec["set"]
        for coll in list(obj.users_collection):
            coll.objects.unlink(obj)
        children[set_name].objects.link(obj)
        # The appended mesh is in the source frame; adopt the source object's
        # world matrix so it overlays the garment (SWAT sources sit at x~0.48).
        world = obj.matrix_world.copy()
        obj.parent = None
        obj.matrix_world = src.matrix_world if world.is_identity else world
        obj["source_hash"] = source_hash(src)
        obj["budget"] = int(rec["budget"])
        obj["quads"] = len(obj.data.polygons)
        obj["settings"] = json.dumps({
            "remesh_split": rec["remesh_split"],
            "source_clean": rec["source_clean"],
            "openings": rec["openings"],
            "density_map": rec["density_map"],
            "symmetry": rec["symmetry"],
        }, sort_keys=True)
        obj["engine"] = "quad_remesher"
        obj["from_build"] = rec["retopo_build"] if isinstance(rec["retopo_build"], int) else 0
        obj["from_path"] = rec["from_path"]
        obj["padded_path"] = rec["padded_path"]
        obj["shipped_fit_build"] = int(rec["shipped_fit_build"] or 0)
        obj["retopo_kind"] = rec["retopo_kind"]
        obj["approved"] = "2026-10-26"
        built.append({"item": item, "object": obj.name, "faces": len(obj.data.polygons),
                      "kind": rec["retopo_kind"], "source_object": src.name,
                      "from_path": rec["from_path"], "from_build": obj["from_build"]})
        print("APPENDED %-24s %-7s faces=%-5d from=%s" % (
            item, rec["retopo_kind"], len(obj.data.polygons), rec["from_path"]))

    # Appending materials can drag their packed textures in; the retopo library
    # is geometry, so drop only the images that came in with these appends.
    removed = []
    for img in list(bpy.data.images):
        if img.name not in old_images and img.packed_file:
            removed.append(img.name)
            bpy.data.images.remove(img)
    print("IMAGES_DROPPED", removed)

    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=OUT)
    payload = {"base": BASE, "out": OUT, "built": built, "skipped": skipped,
               "images_dropped": removed, "collections": [root.name] + source_sets}
    with open(os.path.join(LOG_DIR, "build.json"), "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2)
    print("BUILT", len(built), "SKIPPED", len(skipped), "->", OUT)


if __name__ == "__main__":
    main()
