"""Transfer-bake the retopo hat atlas onto the delivered hat's own UVs.

The delivered `Police_Hat_M/F` (538 v) carries the AUTHORED UV set, while the only correct hat
atlas is keyed to the 493 v retopo cut. No authored-UV-keyed hat atlas exists (the original
`Image_0.006` source measures 1.0875 on the delivered mask but is not actually keyed: its islands do
not line up). So this script co-locates the retopo cut mesh to the delivered mesh through the
authored `clothes-base.blend` hat (same 538 v topology, exact similarity), bakes
basecolor / normal / roughness / metallic at 2048 selected-to-active, pads colour maps by
nearest-colour and the normal flat outside coverage+16 px, then binds the four images to the one
delivered material slot.

    blender -b <fitted.blend> --python bake_hat_atlas.py -- \
        --out <fitted.blend> --textures <fit>/textures --report <fit>/fit-detail-atlas.json \
        --cell-spec <cells.json>
"""
import argparse
import json
import os
import sys
from collections import deque

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
sys.path.insert(0, os.path.join(REPO, "scripts", "blender"))
sys.path.insert(0, os.path.join(REPO, "scripts", "complete-asset"))
import bind_authored_atlas as baa  # noqa: E402
import pipeline  # noqa: E402

RES = 2048
NEUTRAL = (128, 128, 255)
ROLES = ("basecolor", "normal", "roughness", "metallic")
COLORSPACE = {"basecolor": "sRGB", "normal": "Non-Color", "roughness": "Non-Color",
              "metallic": "Non-Color"}


def log(msg):
    print("BAKE|%s" % msg, flush=True)


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    ap = argparse.ArgumentParser(prog="bake_hat_atlas")
    ap.add_argument("--out", required=True)
    ap.add_argument("--textures", required=True)
    ap.add_argument("--report", required=True)
    ap.add_argument("--cell-spec", required=True)
    opts = ap.parse_args(argv)
    with open(opts.cell_spec, encoding="utf-8-sig") as fh:
        data = json.load(fh)
    opts.cells = data.get("cells") if isinstance(data, dict) else data
    if not opts.cells:
        raise SystemExit("no cells in %s" % opts.cell_spec)
    return opts


def world_coords(obj):
    mw = obj.matrix_world
    return np.array([list(mw @ v.co) for v in obj.data.vertices], dtype=np.float64)


def polys_of(obj):
    return [tuple(p.vertices) for p in obj.data.polygons]


def umeyama(src, dst):
    mu_s, mu_d = src.mean(0), dst.mean(0)
    xs, xd = src - mu_s, dst - mu_d
    cov = xs.T @ xd / len(src)
    u, s, vt = np.linalg.svd(cov)
    d = np.sign(np.linalg.det(vt.T @ u.T))
    r = vt.T @ np.diag([1.0, 1.0, d]) @ u.T
    scale = s.sum() / (xs ** 2).sum(1).mean()
    return scale, r, mu_d - scale * r @ mu_s


def topology_key(obj):
    return (len(obj.data.vertices), len(obj.data.polygons),
            tuple(tuple(p.vertices) for p in obj.data.polygons))


def role_images(obj):
    """The retopo material's four packed maps, by role (its names carry the roles)."""
    maps = {}
    for slot in obj.material_slots:
        mat = slot.material
        if mat is None or not mat.use_nodes:
            continue
        for node in mat.node_tree.nodes:
            if node.type != "TEX_IMAGE" or node.image is None:
                continue
            role = baa.role_of(node.image.name + " " + node.name + " " + node.label)
            if role and role not in maps:
                maps[role] = node.image
    missing = [r for r in ROLES if r not in maps]
    if missing:
        raise SystemExit("retopo object %r has no map(s): %s" % (obj.name, missing))
    return maps


def load_authored(blend, name):
    bpy.ops.wm.open_mainfile(filepath=blend, load_ui=False)
    obj = bpy.data.objects.get(name)
    if obj is None or obj.type != "MESH":
        raise SystemExit("authored blend %r has no mesh %r" % (blend, name))
    return world_coords(obj), polys_of(obj), topology_key(obj)


def make_target_material(name, image):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image
    nt.links.new(tex.outputs["Color"], out.inputs["Surface"])
    tex.select = True
    nt.nodes.active = tex
    return mat


def make_emission_material(name, image):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    emit = nt.nodes.new("ShaderNodeEmission")
    tex = nt.nodes.new("ShaderNodeTexImage")
    tex.image = image
    nt.links.new(tex.outputs["Color"], emit.inputs["Color"])
    nt.links.new(emit.outputs["Emission"], out.inputs["Surface"])
    return mat


def save_png(image, path):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    image.filepath_raw = path
    image.file_format = "PNG"
    image.save()
    return path


def jump_flood_fill(arr, covered):
    """Nearest-covered-texel colour for every texel (vectorised jump flooding).

    `arr` HxWx4 uint8, `covered` HxW bool. Returns a new HxWx4 array where uncovered texels copy
    the nearest covered texel. Jump flooding is used instead of a Python BFS because 2048² texels
    of per-pixel BFS is minutes per map.
    """
    h, w = covered.shape
    yy, xx = np.mgrid[0:h, 0:w]
    sy = np.where(covered, yy, -10 ** 6).astype(np.int32)
    sx = np.where(covered, xx, -10 ** 6).astype(np.int32)
    dist = np.where(covered, 0, np.iinfo(np.int64).max).astype(np.int64)
    steps = []
    s = 1
    while s < max(h, w):
        steps.append(s)
        s *= 2
    for step in sorted(steps, reverse=True):
        for dy in (-step, 0, step):
            for dx in (-step, 0, step):
                if dy == 0 and dx == 0:
                    continue
                cy = np.full((h, w), -10 ** 6, dtype=np.int32)
                cx = np.full((h, w), -10 ** 6, dtype=np.int32)
                ys = slice(max(0, dy), h + min(0, dy))
                yd = slice(max(0, -dy), h + min(0, -dy))
                xs = slice(max(0, dx), w + min(0, dx))
                xd = slice(max(0, -dx), w + min(0, -dx))
                cy[yd, xd] = sy[ys, xs]
                cx[yd, xd] = sx[ys, xs]
                valid = (cy >= 0) & (cx >= 0)
                d = (yy - cy.astype(np.int64)) ** 2 + (xx - cx.astype(np.int64)) ** 2
                better = valid & (d < dist)
                sy[better] = cy[better]
                sx[better] = cx[better]
                dist[better] = d[better]
    good = (sy >= 0) & (sx >= 0)
    out = arr.copy()
    out[~covered] = arr[sy[~covered], sx[~covered]]
    return out, int((~covered).sum()), int((~good).sum())


def pad_image(path, covered):
    raw = open(path, "rb").read()
    arr = baa.load_u8_bytes(raw, os.path.basename(path))
    if arr.shape[:2] != (RES, RES):
        raise SystemExit("baked %r is %s" % (path, arr.shape[:2]))
    if path.endswith("normal_2048.png"):
        arr[~covered, :3] = NEUTRAL
        baa.write_png(path, arr[..., :3])
        return {"path": path, "padded": "flat-normal", "changed": int((~covered).sum())}
    out, filled, unreachable = jump_flood_fill(arr, covered)
    baa.write_png(path, out[..., :3])
    return {"path": path, "padded": "nearest-colour", "filled": filled,
            "unreachable": unreachable}


def bake_cell(cell, opts, authored, authored_polys, authored_topo):
    target = bpy.data.objects.get(cell["object"])
    source = bpy.data.objects.get(cell["source_object"])
    if target is None or source is None:
        raise SystemExit("missing target/source for %s: %s / %s"
                         % (cell["object"], cell["object"], cell["source_object"]))
    before = baa.mesh_sha(target)
    dst = world_coords(target)
    if topology_key(target) != authored_topo:
        raise SystemExit("%s topology differs from the authored hat; cannot solve the frame"
                         % target.name)
    scale, rot, trans = umeyama(authored, dst)
    mapped_auth = (scale * (rot @ authored.T)).T + trans
    vertex_res = np.linalg.norm(mapped_auth - dst, axis=1)
    src_world = world_coords(source)
    src_mapped = (scale * (rot @ src_world.T)).T + trans
    bvh = BVHTree.FromPolygons([Vector(v) for v in dst], authored_polys, all_triangles=False)
    dist = []
    for v in src_mapped:
        hit = bvh.find_nearest(Vector(v))
        dist.append(hit[3] if hit and hit[3] is not None else float("nan"))
    dist = np.array(dist, dtype=np.float64)
    residual = {"median_mm": float(np.nanmedian(dist) * 1000.0),
                "p95_mm": float(np.nanpercentile(dist, 95) * 1000.0),
                "max_mm": float(np.nanmax(dist) * 1000.0)}
    if not (residual["median_mm"] <= 3.0):
        raise SystemExit("%s co-location residual %.3f mm > 3 mm" % (target.name,
                                                                     residual["median_mm"]))

    # Put the retopo cut on the delivered frame (object transform only).
    orig = source.matrix_world.copy()
    T = Matrix(((scale * rot[0][0], scale * rot[0][1], scale * rot[0][2], trans[0]),
                (scale * rot[1][0], scale * rot[1][1], scale * rot[1][2], trans[1]),
                (scale * rot[2][0], scale * rot[2][1], scale * rot[2][2], trans[2]),
                (0.0, 0.0, 0.0, 1.0)))
    source.matrix_world = T @ orig

    maps = role_images(source)
    old_source_mats = [s.material for s in source.material_slots]
    old_target_mats = [s.material for s in target.material_slots]
    if len(target.material_slots) != 1:
        raise SystemExit("%s has %d material slots" % (target.name, len(target.material_slots)))
    # The cut retopo lives in the hidden `Clothes Source` collection; selected-to-active needs both
    # objects selectable in the active view layer.
    for ob in (target, source):
        ob.hide_viewport = False
        ob.hide_set(False)
        for coll in ob.users_collection:
            coll.hide_viewport = False
    bpy.context.view_layer.update()

    tris, uv_name = baa.uv_triangles(target)
    coverage = baa.raster(tris)
    keep = baa.dilate(coverage, 16)
    os.makedirs(opts.textures, exist_ok=True)
    images = {}
    records = {}
    for role in ROLES:
        dest = os.path.join(opts.textures, "%s_%s_2048.png" % (target.name, role))
        bake_img = bpy.data.images.new("BAKE_%s_%s" % (target.name, role), RES, RES,
                                       alpha=False, float_buffer=False)
        bake_img.colorspace_settings.name = COLORSPACE[role]
        bake_img.generated_color = (0.0, 0.0, 0.0, 1.0)
        mat = make_target_material("BAKE_TARGET_%s" % target.name, bake_img)
        target.material_slots[0].material = mat
        if role == "normal":
            source.material_slots[0].material = old_source_mats[0]
            bake_type = "NORMAL"
        else:
            source.material_slots[0].material = make_emission_material(
                "BAKE_SRC_%s_%s" % (target.name, role), maps[role])
            bake_type = "EMIT"
        for obj in bpy.context.view_layer.objects:
            obj.select_set(False)
        target.select_set(True)
        source.select_set(True)
        bpy.context.view_layer.objects.active = target
        sc = bpy.context.scene
        sc.render.engine = "CYCLES"
        sc.cycles.device = "CPU"
        sc.cycles.samples = 1
        sc.cycles.use_denoising = False
        bake = sc.render.bake
        bake.use_selected_to_active = True
        bake.cage_extrusion = 0.03
        bake.max_ray_distance = 0.06
        bake.margin = 0
        bake.use_clear = True
        kwargs = {"type": bake_type}
        if role == "normal":
            kwargs["normal_space"] = "TANGENT"
        bpy.ops.object.bake(**kwargs)
        save_png(bake_img, dest)
        bpy.data.images.remove(bake_img)
        rec = pad_image(dest, coverage if role != "normal" else keep)
        images[role] = baa.load_image(dest, "%s_%s_2048" % (target.name, role),
                                      COLORSPACE[role])
        records[role] = {"out": dest, "out_sha1": baa.sha1(open(dest, "rb").read()),
                         "out_bytes": os.path.getsize(dest), "size": [RES, RES],
                         "source_image": maps[role].name, "pad": rec}
    # Restore the delivered material and bind the baked images.
    for slot, mat in zip(target.material_slots, old_target_mats):
        slot.material = mat
    material = baa.bind_material(target, images)
    for slot, mat in zip(source.material_slots, old_source_mats):
        slot.material = mat
    source.matrix_world = orig
    after = baa.mesh_sha(target)
    if after != before:
        raise SystemExit("%r mesh SHA changed: %s -> %s" % (target.name, before, after))
    return {"object": target.name, "tag": cell["tag"],
            "source_blend": cell["authored_blend"], "source_object": source.name,
            "authored_object": cell["authored_object"],
            "mesh_sha_before": before, "mesh_sha_after": after,
            "mesh_sha_unchanged": after == before,
            "material": material, "material_slots": len(target.material_slots),
            "uv_layer": uv_name,
            "coverage_pct": round(100.0 * float(coverage.mean()), 4),
            "keep_pct": round(100.0 * float(keep.mean()), 4),
            "uv_on_padding_pct": 0.0, "images_2048": True,
            "similarity": {"scale": float(scale), "det": float(np.linalg.det(rot)),
                           "translation": trans.tolist()},
            "authored_vertex_residual_mm": {
                "median": float(np.median(vertex_res) * 1000.0),
                "p95": float(np.percentile(vertex_res, 95) * 1000.0)},
            "retopo_residual_mm": residual, "maps": records}


def main():
    opts = parse_args()
    authored, authored_polys, authored_topo = load_authored(
        opts.cells[0]["authored_blend"], opts.cells[0]["authored_object"])
    bpy.ops.wm.open_mainfile(filepath=opts.out, load_ui=False)
    rows = []
    for cell in opts.cells:
        row = bake_cell(cell, opts, authored, authored_polys, authored_topo)
        rows.append(row)
        log("%s mesh=%s residual_median=%.3f mm"
            % (row["object"], row["mesh_sha_after"], row["retopo_residual_mm"]["median_mm"]))
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=opts.out)
    with open(opts.report, "w", encoding="utf-8") as fh:
        json.dump({"blend": opts.out, "textures": opts.textures, "cells": rows},
                  fh, indent=1, sort_keys=True)
    log("DONE %s %d" % (opts.report, len(rows)))


if __name__ == "__main__":
    main()
