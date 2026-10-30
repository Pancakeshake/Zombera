"""FBX export and fresh-scene round-trip validation."""
import os

import bpy

from pb_common import log, tri_count
from pb_import import bbox_of


def _select_asset(low, glass):
    bpy.ops.object.select_all(action='DESELECT')
    low.select_set(True)
    if glass is not None:
        glass.select_set(True)
    bpy.context.view_layer.objects.active = low


def export_fbx(path, low, glass):
    _select_asset(low, glass)
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        object_types={'MESH'},
        use_mesh_modifiers=False,
        mesh_smooth_type='OFF',
        use_tspace=True,
        add_leaf_bones=False,
        apply_scale_options='FBX_SCALE_ALL',
        axis_forward='-Z',
        axis_up='Y',
        embed_textures=False,
        path_mode='AUTO',
        bake_anim=False,
        use_custom_props=False,
    )
    log("FBX wrote %s bytes=%d" % (path, os.path.getsize(path)))


def _asset_materials(meshes):
    return sorted({s.material.name for ob in meshes for s in ob.material_slots
                   if s.material is not None})


def _used_images(meshes, base_dir=None):
    """Images referenced by the materials actually on the exported meshes.

    The round-trip importer has no saved .blend path, so a relative `//...`
    FBX texture path cannot resolve by itself; resolve it against the FBX
    folder and reload before deciding an image is missing.
    """
    used = {}
    for ob in meshes:
        for slot in ob.material_slots:
            m = slot.material
            if m is None or not m.use_nodes or m.node_tree is None:
                continue
            for node in m.node_tree.nodes:
                if node.type != 'TEX_IMAGE' or node.image is None:
                    continue
                img = node.image
                try:
                    # Accessing size forces a lazy image load before has_data.
                    size = tuple(img.size)
                    ok = bool(img.has_data and size[0] > 0 and size[1] > 0)
                except (AttributeError, RuntimeError):
                    ok = False
                if not ok and base_dir:
                    raw = (img.filepath or "").replace("\\", "/")
                    cands = []
                    if raw:
                        c = raw[2:] if raw.startswith("//") else raw
                        cands.append(c if os.path.isabs(c) else os.path.join(base_dir, c))
                        cands.append(os.path.join(base_dir, os.path.basename(c)))
                    cands.append(os.path.join(base_dir, (img.name or "") + ".png"))
                    for cand in cands:
                        if not cand or not os.path.isfile(cand):
                            continue
                        try:
                            img.filepath = cand
                            img.filepath_raw = cand
                            img.source = 'FILE'
                            img.reload()
                            ok = bool(img.has_data and img.size[0] > 0)
                        except (RuntimeError, OSError):
                            ok = False
                        if ok:
                            break
                used[img.name] = ok
    return used


def export_and_roundtrip(path, low, glass):
    objs = [low] + ([glass] if glass is not None else [])
    expected = {
        "tris": sum(tri_count(ob) for ob in objs),
        "uv": [len(ob.data.uv_layers) for ob in objs],
        "materials": _asset_materials(objs),
        "bbox": bbox_of(objs),
    }
    export_fbx(path, low, glass)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=path)
    meshes = [ob for ob in bpy.data.objects if ob.type == 'MESH']
    if not meshes:
        raise RuntimeError("round-trip FBX imported no meshes")
    actual_tris = sum(tri_count(ob) for ob in meshes)
    actual_uv = [len(ob.data.uv_layers) for ob in meshes]
    actual_mats = _asset_materials(meshes)
    actual_box = bbox_of(meshes)
    max_diff = max(abs(a - b) for a, b in zip(
        expected["bbox"]["min"] + expected["bbox"]["max"],
        actual_box["min"] + actual_box["max"]))
    uv_ok = sorted(set(actual_uv)) == sorted(set(expected["uv"])) and 0 not in actual_uv
    used = _used_images(meshes, os.path.dirname(os.path.abspath(path)))
    missing_used = sorted(n for n, ok in used.items() if not ok)
    result = {
        "pass": bool(actual_tris == expected["tris"] and uv_ok
                     and len(actual_mats) == len(expected["materials"])
                     and max_diff <= 0.001 and not missing_used),
        "used_images": sorted(used),
        "missing_used_images": missing_used,
        "expected": {
            "tris": expected["tris"],
            "uv_layers_per_object": expected["uv"],
            "materials": expected["materials"],
            "bbox_m": expected["bbox"],
        },
        "actual": {
            "tris": actual_tris,
            "uv_layers_per_object": actual_uv,
            "materials": actual_mats,
            "mesh_objects": len(meshes),
            "bbox_m": actual_box,
        },
        "tris_equal": actual_tris == expected["tris"],
        "uv_equal": uv_ok,
        "materials_equal": len(actual_mats) == len(expected["materials"]),
        "bbox_max_diff_mm": max_diff * 1000.0,
        "bbox_within_1mm": max_diff <= 0.001,
    }
    log("ROUNDTRIP pass=%s tris=%d/%d uv=%s mats=%s bbox_diff_mm=%.4f" % (
        result["pass"], actual_tris, expected["tris"], actual_uv, actual_mats,
        max_diff * 1000.0))
    return result
