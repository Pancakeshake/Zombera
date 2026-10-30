"""Per-material BaseColor gate: baked atlas vs fixed source colour.

Reusable entry point: evaluate(source_blend, atlas_path, high_fbx, report) -> rows.
CLI: blender --background --python pb_colour_gate.py -- <source.blend> <atlas.png> <high.fbx> <report.json>
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

FLAT_LIMIT = 8.0
TEX_LIMIT = 12.0


def srgb(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def lab(rgb):
    r, g, b = (srgb(max(0.0, min(1.0, float(v)))) for v in rgb[:3])
    x = (r * .4124 + g * .3576 + b * .1805) / .95047
    y = (r * .2126 + g * .7152 + b * .0722)
    z = (r * .0193 + g * .1192 + b * .9505) / 1.08883
    f = lambda t: t ** (1 / 3) if t > .008856 else 7.787 * t + 16 / 116
    fx, fy, fz = f(x), f(y), f(z)
    return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz))


def de2000(a, b):
    L1, a1, b1 = lab(a)
    L2, a2, b2 = lab(b)
    C1, C2 = math.hypot(a1, b1), math.hypot(a2, b2)
    Cb = (C1 + C2) / 2
    G = .5 * (1 - math.sqrt(Cb ** 7 / (Cb ** 7 + 25 ** 7))) if Cb else 0
    A1, A2 = a1 * (1 + G), a2 * (1 + G)
    C1p, C2p = math.hypot(A1, b1), math.hypot(A2, b2)
    h1 = math.degrees(math.atan2(b1, A1)) % 360
    h2 = math.degrees(math.atan2(b2, A2)) % 360
    dL, dC = L2 - L1, C2p - C1p
    dh = h2 - h1
    if C1p * C2p == 0:
        dh = 0
    elif dh > 180:
        dh -= 360
    elif dh < -180:
        dh += 360
    dH = 2 * math.sqrt(C1p * C2p) * math.sin(math.radians(dh / 2))
    Lp, Cp = (L1 + L2) / 2, (C1p + C2p) / 2
    hp = (h1 + h2) / 2
    if C1p * C2p and abs(h1 - h2) > 180:
        hp = (h1 + h2 + 360) / 2 if h1 + h2 < 360 else (h1 + h2 - 360) / 2
    T = (1 - .17 * math.cos(math.radians(hp - 30)) + .24 * math.cos(math.radians(2 * hp))
         + .32 * math.cos(math.radians(3 * hp + 6)) - .20 * math.cos(math.radians(4 * hp - 63)))
    th = 30 * math.exp(-((hp - 275) / 25) ** 2)
    Rc = 2 * math.sqrt(Cp ** 7 / (Cp ** 7 + 25 ** 7)) if Cp else 0
    Sl = 1 + .015 * (Lp - 50) ** 2 / math.sqrt(20 + (Lp - 50) ** 2)
    Sc, Sh = 1 + .045 * Cp, 1 + .015 * Cp * T
    return math.sqrt((dL / Sl) ** 2 + (dC / Sc) ** 2 + (dH / Sh) ** 2
                     - math.sin(math.radians(2 * th)) * Rc * (dC / Sc) * (dH / Sh))


def _load_rgb(path):
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    arr = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(arr)
    return arr.reshape(h, w, 4)[:, :, :3], w, h


def _uv_centroid_samples(me, img_arr, w, h, face_ids):
    uv = np.empty(len(me.loops) * 2, dtype=np.float32)
    me.uv_layers["UVMap"].data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    out = []
    for p in me.polygons:
        if face_ids is not None and p.index not in face_ids:
            continue
        li = list(p.loop_indices)
        u = sum(uv[i][0] for i in li) / len(li)
        v = sum(uv[i][1] for i in li) / len(li)
        x = min(w - 1, max(0, int(u * w)))
        y = min(h - 1, max(0, int(v * h)))
        out.append((p.area, img_arr[y, x]))
    return out


def _raster_mean(me, img_arr, w, h, idx):
    uv = np.empty(len(me.loops) * 2, dtype=np.float32)
    me.uv_layers["UVMap"].data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    total = np.zeros(3, dtype=np.float64)
    count = 0
    for p in me.polygons:
        if p.material_index != idx:
            continue
        li = list(p.loop_indices)
        for t in range(1, len(li) - 1):
            tri = [uv[li[0]], uv[li[t]], uv[li[t + 1]]]
            xs = [v[0] * w - .5 for v in tri]
            ys = [v[1] * h - .5 for v in tri]
            x0, x1 = max(0, int(np.floor(min(xs)))), min(w - 1, int(np.ceil(max(xs))))
            y0, y1 = max(0, int(np.floor(min(ys)))), min(h - 1, int(np.ceil(max(ys))))
            if x1 < x0 or y1 < y0:
                continue
            det = ((ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2]))
            if abs(det) < 1e-12:
                continue
            gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5)
            a = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / det
            b = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / det
            m = (a >= -1e-9) & (b >= -1e-9) & (1 - a - b >= -1e-9)
            if m.any():
                total += img_arr[y0:y1 + 1, x0:x1 + 1][m].sum(axis=0)
                count += int(m.sum())
    return total / max(1, count), count


def evaluate(source_blend, atlas_path, high_fbx, report_path):
    report = json.load(open(report_path, encoding="utf-8"))
    mats = report["source_materials"]
    atlas, aw, ah = _load_rgb(atlas_path)

    # high-poly source texture mean, weighted by high face area at UV centroids
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=high_fbx)
    high = [o for o in bpy.data.objects if o.type == 'MESH']
    dg = bpy.context.evaluated_depsgraph_get()
    trees = []
    for ob in high:
        trees.append((ob.name.split(".")[0], BVHTree.FromObject(ob, dg),
                      ob.matrix_world.inverted(), ob.matrix_world.copy()))
    high_imgs = {}
    for m in mats:
        path = None
        for t in m.get("textures", []):
            if "BaseColor" in (t.get("role") or ""):
                path = t.get("extracted_path") or t.get("source_path")
                break
        if path and os.path.isfile(path):
            high_imgs[m["original_name"]] = _load_rgb(path)
    src_sum = {}
    src_cnt = {}
    print("GATE_OBJS", [(o.name, len(o.data.materials), len(o.material_slots)) for o in high[:5]], flush=True)
    print("GATE_HIGH_IMAGES", len(high_imgs), sorted(high_imgs)[:5], flush=True)
    for _k in sorted(high_imgs)[:2]:
        _a, _w, _h = high_imgs[_k]
        print("GATE_IMG", _k, _w, _h, _a.mean(axis=(0, 1)), flush=True)
    by_name = {m["original_name"]: m for m in mats}
    for ob in high:
        me = ob.data
        if not me.uv_layers:
            continue
        uv_layer = me.uv_layers[0]
        slots = [m.name if m else "" for m in ob.data.materials]
        n = len(me.polygons)
        mi = np.empty(n, dtype=np.int32)
        areas = np.empty(n, dtype=np.float64)
        starts = np.empty(n, dtype=np.int32)
        totals = np.empty(n, dtype=np.int32)
        me.polygons.foreach_get("material_index", mi)
        me.polygons.foreach_get("area", areas)
        me.polygons.foreach_get("loop_start", starts)
        me.polygons.foreach_get("loop_total", totals)
        uvs = np.empty(len(me.loops) * 2, dtype=np.float32)
        uv_layer.data.foreach_get("uv", uvs)
        uvs = uvs.reshape(-1, 2)
        u = (uvs[starts, 0] + uvs[np.minimum(starts + 1, len(uvs) - 1), 0]
             + uvs[np.minimum(starts + 2, len(uvs) - 1), 0]) / 3.0
        v = (uvs[starts, 1] + uvs[np.minimum(starts + 1, len(uvs) - 1), 1]
             + uvs[np.minimum(starts + 2, len(uvs) - 1), 1]) / 3.0
        for si, nm in enumerate([ob.name.split(".")[0]]):
            rec = by_name.get(nm)
            if rec is None:
                continue
            mask = np.ones(n, dtype=bool)
            if rec["original_name"] in high_imgs:
                arr, w, h = high_imgs[rec["original_name"]]
                x = np.clip((u[mask] * w).astype(np.int32), 0, w - 1)
                y = np.clip((v[mask] * h).astype(np.int32), 0, h - 1)
                cols = arr[y, x]
                wgt = areas[mask]
                src_sum[nm] = src_sum.get(nm, np.zeros(3)) + (cols * wgt[:, None]).sum(axis=0)
                src_cnt[nm] = src_cnt.get(nm, 0) + float(wgt.sum())
            else:
                raw = (rec.get("fixed") or {}).get("base_color", [1, 1, 1])[:3]
                col = np.array([1.055 * (max(0.0, float(v)) ** (1 / 2.4)) - 0.055
                                if v > 0.0031308 else 12.92 * float(v) for v in raw])
                wgt = float(areas[mask].sum())
                src_sum[nm] = src_sum.get(nm, np.zeros(3)) + col * wgt
                src_cnt[nm] = src_cnt.get(nm, 0) + wgt

    bpy.ops.wm.open_mainfile(filepath=source_blend)
    low = [o for o in bpy.data.objects if o.type == 'MESH' and len(o.data.polygons) > 500][0]
    me = low.data
    name_to_idx = {m["original_name"]: m["index"] for m in mats}
    # Re-derive the face -> source material assignment by exact nearest high
    # surface (the source blend's assignment is what we are validating here).
    mw = low.matrix_world
    for p in me.polygons:
        c = mw @ p.center
        best = (1e9, 0)
        for name, bvh, inv, hmw in trees:
            loc, nor, idx, dist = bvh.find_nearest(inv @ c)
            if loc is None:
                continue
            d = ((hmw @ loc) - c).length
            if d < best[0]:
                best = (d, name_to_idx.get(name, 0))
        p.material_index = best[1]
    face_area = {}
    for p in me.polygons:
        face_area[p.material_index] = face_area.get(p.material_index, 0.0) + p.area
    glass_idx = next((m["index"] for m in mats if m.get("glass")), None)
    if glass_idx is not None:
        for ob in bpy.data.objects:
            if ob.type == 'MESH' and "glass" in ob.name.lower():
                face_area[glass_idx] = face_area.get(glass_idx, 0.0) + sum(
                    p.area for p in ob.data.polygons)
    total_area = sum(face_area.values()) or 1.0
    rows = []
    for m in mats:
        idx = m["index"]
        mean, px = _raster_mean(me, atlas, aw, ah, idx)
        fixed = m.get("fixed") or m.get("initial") or {}
        tex = any("BaseColor" in (t.get("role") or "") for t in m.get("textures", []))
        if m["original_name"] in src_sum:
            src = src_sum[m["original_name"]] / max(1e-12, src_cnt[m["original_name"]])
        else:
            raw = fixed.get("base_color", [1, 1, 1, 1])[:3]
            src = np.array([1.055 * (max(0.0, float(v)) ** (1 / 2.4)) - 0.055
                            if v > 0.0031308 else 12.92 * float(v) for v in raw])
        d = de2000(mean, src)
        limit = TEX_LIMIT if tex else FLAT_LIMIT
        share = face_area.get(idx, 0.0) / total_area
        glass = bool(m.get("glass"))
        rows.append({"index": idx, "material": m["original_name"],
                     "textured": tex, "low_share": round(share, 4),
                     "baked_rgb": [round(float(v), 4) for v in mean],
                     "source_rgb": [round(float(v), 4) for v in src],
                     "delta_e": round(float(d), 3), "limit": limit,
                     "glass": glass,
                     "pass": bool((not glass) and d <= limit),
                     "gate": bool(share >= 0.01 and not glass)})
    return rows


def missing_images():
    miss = []
    for img in bpy.data.images:
        if img.type != 'IMAGE' or img.source == 'GENERATED':
            continue
        if not img.has_data:
            miss.append(img.name)
        elif img.source == 'FILE' and img.filepath and not img.packed_file:
            if not os.path.isfile(bpy.path.abspath(img.filepath)):
                miss.append(img.name)
    return miss


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:]
    rows = evaluate(*args)
    print("MAT idx  material                    share  tex  bakedRGB               sourceRGB              dE     limit pass")
    for r in rows:
        print("MAT %3d  %-28s %.4f  %s  %-22s %-22s %6.2f %5.1f %s" % (
            r["index"], r["material"], r["low_share"], "Y" if r["textured"] else "N",
            ",".join("%.3f" % v for v in r["baked_rgb"]),
            ",".join("%.3f" % v for v in r["source_rgb"]),
            r["delta_e"], r["limit"], "PASS" if r["pass"] else "FAIL"))
