"""Import an FBX and repair its linked-image references from the inventory."""
import csv
import math
import os

import bpy
from mathutils import Matrix, Vector

from pb_common import log

INVENTORY = r"A:\Zombera\artifacts\asset-library\inventory.csv"


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def import_fbx(path):
    if not os.path.isfile(path):
        raise FileNotFoundError(path)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [ob for ob in bpy.data.objects if ob.type == 'MESH']
    if not meshes:
        raise RuntimeError("FBX contains no mesh objects: %s" % path)
    return meshes


def bbox_of(objs):
    pts = [ob.matrix_world @ Vector(c) for ob in objs for c in ob.bound_box]
    if not pts:
        raise RuntimeError("no bound_box points")
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    size = hi - lo
    return {
        "min": [lo.x, lo.y, lo.z],
        "max": [hi.x, hi.y, hi.z],
        "size": [size.x, size.y, size.z],
        "diagonal_m": size.length,
    }


def bbox_is_finite(box):
    vals = box["min"] + box["max"] + box["size"] + [box["diagonal_m"]]
    return all(math.isfinite(float(v)) for v in vals)


def apply_scale(meshes, scale):
    if scale == 1.0:
        return
    s = Matrix.Scale(float(scale), 4)
    for ob in meshes:
        ob.matrix_world = s @ ob.matrix_world
    bpy.context.view_layer.update()


def inventory_row(relpath):
    if not os.path.isfile(INVENTORY):
        return None
    want = relpath.replace("/", "\\").casefold()
    try:
        with open(INVENTORY, "r", encoding="utf-8-sig", newline="") as f:
            for row in csv.DictReader(f):
                if (row.get("relpath") or "").replace("/", "\\").casefold() == want:
                    return row
    except OSError:
        return None
    return None


def _image_ok(img):
    if img is None:
        return False
    try:
        # Touch size first: packed/relinked images load lazily, so has_data is
        # False until something asks for the pixels.
        size = tuple(img.size)
        if img.has_data and size[0] > 0 and size[1] > 0:
            return True
        raw = img.filepath or ""
        abs_path = bpy.path.abspath(raw) if raw else ""
        if abs_path and os.path.isfile(abs_path):
            img.reload()
            size = tuple(img.size)
        return bool(img.has_data and size[0] > 0 and size[1] > 0)
    except (AttributeError, RuntimeError, OSError):
        return False


def _image_nodes(materials):
    out = []
    for m in materials:
        if not m or not m.use_nodes or not m.node_tree:
            continue
        for node in m.node_tree.nodes:
            if node.type == 'TEX_IMAGE':
                out.append((m, node))
    return out


def _count_missing(nodes):
    return sum(1 for _m, n in nodes if not _image_ok(n.image))


def _found_map(row):
    raw = (row or {}).get("linked_missing_found_paths") or ""
    found = {}
    for path in raw.split(";"):
        path = path.strip()
        if not path or not os.path.isfile(path):
            continue
        found.setdefault(os.path.basename(path.replace("\\", "/")).casefold(), path)
    return found


def relink_images(meshes, row):
    """Relink missing image nodes by basename, reading only from the source path."""
    mats = []
    for ob in meshes:
        for slot in ob.material_slots:
            if slot.material not in mats:
                mats.append(slot.material)
    nodes = _image_nodes(mats)
    before = _count_missing(nodes)
    found = _found_map(row)
    relinked = []
    seen = set()
    for _m, node in nodes:
        img = node.image
        if _image_ok(img) or img is None:
            continue
        base = os.path.basename((img.filepath or "").replace("\\", "/")).casefold()
        path = found.get(base)
        if not path or (img.name, path) in seen:
            continue
        seen.add((img.name, path))
        try:
            img.filepath = path
            img.filepath_raw = path
            img.source = 'FILE'
            img.reload()
        except (RuntimeError, OSError) as exc:
            log("IMAGE relink failed %s -> %s: %s" % (img.name, path, exc))
            continue
        relinked.append({"image": img.name, "path": path})
        log("IMAGE relinked %s -> %s" % (img.name, path))
    after = _count_missing(_image_nodes(mats))
    log("IMAGES missing before=%d after=%d relinked=%d" % (before, after, len(relinked)))
    return {
        "before": before,
        "after": after,
        "relinked": relinked,
        "found_paths_in_inventory": len(found),
    }
