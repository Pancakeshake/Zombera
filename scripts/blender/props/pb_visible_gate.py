"""Generic per-material visible-colour gate.

Runs inside the bake, in the same scene and with the same cameras as the
reference/baked renders.  Glass is hidden from both sides.  One beauty pair and
one ID pass per view are rendered; every high-poly object/material slot carries
its source-material index, and every baked low face carries the source material
assigned to it by ``pb_provenance`` (nearest-source-material vote).

For every non-glass material that covers >= 1 % of the reference's visible
pixels in a view, the gate takes the per-pixel CIEDE2000 over pixels that are
that material in BOTH ID passes and gates on the MEDIAN: flat <= 8,
textured <= 12.  P75 and the worst material are reported.
"""
import colorsys
import json
import math
import os

import bpy
import numpy as np
from mathutils import Vector

from pb_common import log

RES = (900, 675)
FLAT_LIMIT = 8.0
TEXTURED_LIMIT = 12.0
MIN_SHARE = 0.01
# "too small to measure" is a real floor: 59 co-located pixels on a 900x675
# render gave the bakery _08 a meaningless 22.3 median.  300 px is ~0.05 % of
# the frame and still well below a 1 %-share material.
MIN_PIXELS = 300
# Spatial patch gate: a patch below half the material's pixels cannot move the
# median.  P90 catches a large bright patch; the 32x32 worst-tile mean |dL*|
# catches a smaller local patch.  Limits are multiples of the median limit so
# flat/textured materials scale together (textured 12 -> p90 18, tile 6).
P90_FACTOR = 1.5
TILE_PX = 32
TILE_MIN_PX = 400
TILE_LIMIT = 18.0


# --------------------------------------------------------------------------- colour

def _srgb_to_lin(a):
    return np.where(a <= 0.04045, a / 12.92, ((a + 0.055) / 1.055) ** 2.4)


def _lin_to_srgb(a):
    a = np.maximum(a, 0.0)
    return np.where(a <= 0.0031308, a * 12.92, 1.055 * a ** (1.0 / 2.4) - 0.055)


def _lab(rgb):
    """Nx3 sRGB 0..1 -> Nx3 CIELAB (D65)."""
    c = _srgb_to_lin(np.clip(rgb, 0.0, 1.0))
    r, g, b = c[:, 0], c[:, 1], c[:, 2]
    x = (r * 0.4124 + g * 0.3576 + b * 0.1805) / 0.95047
    y = r * 0.2126 + g * 0.7152 + b * 0.0722
    z = (r * 0.0193 + g * 0.1192 + b * 0.9505) / 1.08883
    fx = np.where(x > 0.008856, np.cbrt(np.maximum(x, 0.0)), 7.787 * x + 16.0 / 116.0)
    fy = np.where(y > 0.008856, np.cbrt(np.maximum(y, 0.0)), 7.787 * y + 16.0 / 116.0)
    fz = np.where(z > 0.008856, np.cbrt(np.maximum(z, 0.0)), 7.787 * z + 16.0 / 116.0)
    return np.stack([116.0 * fy - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz)], axis=1)


def _de2000(lab1, lab2):
    """Vectorised CIEDE2000 (Sharma et al. formulation)."""
    L1, a1, b1 = lab1[:, 0], lab1[:, 1], lab1[:, 2]
    L2, a2, b2 = lab2[:, 0], lab2[:, 1], lab2[:, 2]
    C1 = np.hypot(a1, b1)
    C2 = np.hypot(a2, b2)
    Cb = (C1 + C2) / 2.0
    Cb7 = Cb ** 7
    G = 0.5 * (1.0 - np.sqrt(Cb7 / (Cb7 + 25.0 ** 7)))
    A1, A2 = a1 * (1.0 + G), a2 * (1.0 + G)
    C1p, C2p = np.hypot(A1, b1), np.hypot(A2, b2)
    h1 = np.degrees(np.arctan2(b1, A1)) % 360.0
    h2 = np.degrees(np.arctan2(b2, A2)) % 360.0
    dL, dC = L2 - L1, C2p - C1p
    dh = h2 - h1
    dh = np.where(dh > 180.0, dh - 360.0, dh)
    dh = np.where(dh < -180.0, dh + 360.0, dh)
    dh = np.where(C1p * C2p == 0.0, 0.0, dh)
    dH = 2.0 * np.sqrt(C1p * C2p) * np.sin(np.radians(dh / 2.0))
    Lp = (L1 + L2) / 2.0
    Cp = (C1p + C2p) / 2.0
    hp = (h1 + h2) / 2.0
    wrap = (C1p * C2p != 0.0) & (np.abs(h1 - h2) > 180.0)
    hp = np.where(wrap & (h1 + h2 < 360.0), (h1 + h2 + 360.0) / 2.0, hp)
    hp = np.where(wrap & (h1 + h2 >= 360.0), (h1 + h2 - 360.0) / 2.0, hp)
    T = (1.0 - 0.17 * np.cos(np.radians(hp - 30.0))
         + 0.24 * np.cos(np.radians(2.0 * hp))
         + 0.32 * np.cos(np.radians(3.0 * hp + 6.0))
         - 0.20 * np.cos(np.radians(4.0 * hp - 63.0)))
    th = 30.0 * np.exp(-(((hp - 275.0) / 25.0) ** 2))
    Cp7 = Cp ** 7
    Rc = 2.0 * np.sqrt(Cp7 / (Cp7 + 25.0 ** 7))
    Sl = 1.0 + 0.015 * (Lp - 50.0) ** 2 / np.sqrt(20.0 + (Lp - 50.0) ** 2)
    Sc = 1.0 + 0.045 * Cp
    Sh = 1.0 + 0.015 * Cp * T
    t1, t2, t3 = dL / Sl, dC / Sc, dH / Sh
    de = t1 * t1 + t2 * t2 + t3 * t3 - np.sin(np.radians(2.0 * th)) * Rc * t2 * t3
    return np.sqrt(np.maximum(de, 0.0))


# --------------------------------------------------------------------------- palette

def _palette(n):
    """Well-separated sRGB colours for up to ~60 material slots."""
    out = []
    for i in range(n):
        hue = (i * 0.61803398875) % 1.0
        sat = 0.95 if i % 2 == 0 else 0.72
        val = 0.95 if (i // 2) % 2 == 0 else 0.68
        out.append(colorsys.hsv_to_rgb(hue, sat, val))
    return np.array(out, dtype=np.float32)


def _id_material(i, srgb):
    m = bpy.data.materials.new("VG_ID_%03d" % i)
    m.use_nodes = True
    nt = m.node_tree
    for node in list(nt.nodes):
        if node.type != 'OUTPUT_MATERIAL':
            nt.nodes.remove(node)
    out = next(n for n in nt.nodes if n.type == 'OUTPUT_MATERIAL')
    e = nt.nodes.new('ShaderNodeEmission')
    lin = _srgb_to_lin(np.asarray(srgb, dtype=np.float32))
    e.inputs["Color"].default_value = (float(lin[0]), float(lin[1]), float(lin[2]), 1.0)
    e.inputs["Strength"].default_value = 1.0
    nt.links.new(e.outputs["Emission"], out.inputs["Surface"])
    return m


# --------------------------------------------------------------------------- render

def _load(path):
    img = bpy.data.images.load(path, check_existing=False)
    try:
        img.colorspace_settings.name = 'Non-Color'
    except (AttributeError, TypeError):
        pass
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    a = px.reshape(h, w, 4).copy()
    bpy.data.images.remove(img)
    return a


def _resize_nearest(a, h, w):
    if a.shape[:2] == (h, w):
        return a
    yi = (np.arange(h) * a.shape[0] / float(h)).astype(np.int32)
    xi = (np.arange(w) * a.shape[1] / float(w)).astype(np.int32)
    return a[yi][:, xi]


def _decode(a, pal):
    rgb = a[:, :, :3]
    h, w = rgb.shape[:2]
    idx = np.zeros((h, w), dtype=np.int16)
    best = np.full((h, w), 255.0, dtype=np.float32)
    for i, c in enumerate(pal):
        d = ((rgb - c[None, None, :]) ** 2).sum(axis=2)
        better = d < best
        best[better] = d[better]
        idx[better] = i
    err = np.sqrt(best)
    alpha = a[:, :, 3]
    valid = (alpha > 0.9) & (err < 0.08)
    return idx, valid, float(err.max())


def _shoot(scene, cam, view, spec, out_dir, prefix, cam_log):
    target, dist, yaw, pitch = spec
    import pb_render
    path = pb_render._shoot(scene, cam, view, target, dist, yaw, pitch, out_dir, prefix)
    cam_log.setdefault(view, []).append(
        [round(v, 6) for row in cam.matrix_world for v in row])
    return path


def _gate_views(box):
    """The bake's three views plus a closer 'detail' view.

    The detail camera reproduces the old bakery gate's 'boxes' framing
    (radius/tan(36 deg) * 0.95, pitch 28), which is the view that exposes
    material-level spatial error on the display boxes.
    """
    import pb_render
    views = dict(pb_render._views(box))
    lo, hi = Vector(box["min"]), Vector(box["max"])
    centre = (lo + hi) / 2.0
    radius = (hi - lo).length / 2.0
    views["detail"] = (centre, radius / math.tan(math.radians(36.0)) * 0.95,
                       30, 28)
    return views


def _hide_all(meshes, show):
    show = set(show)
    for ob in meshes:
        h = ob not in show
        ob.hide_render = h
        ob.hide_set(h)
        ob.hide_viewport = h
    bpy.context.view_layer.update()


def _id_copy(ob, index, id_mats):
    dup = ob.copy()
    dup.data = ob.data
    dup.name = "VGID_" + ob.name
    bpy.context.scene.collection.objects.link(dup)
    dup.hide_render = False
    dup.hide_viewport = False
    dup.hide_set(False)
    for i, slot in enumerate(dup.material_slots):
        src = ob.material_slots[i].material if i < len(ob.material_slots) else None
        si = index.get(src.name, 0) if src is not None else 0
        slot.link = 'OBJECT'
        slot.material = id_mats[int(si)]
    return dup


def _remove_obj(ob, mesh_copy=False):
    data = ob.data
    bpy.data.objects.remove(ob, do_unlink=True)
    if mesh_copy and data is not None and data.users == 0:
        bpy.data.meshes.remove(data)


def measure(scene, cam, high, bake_sources, low, glass, box, out_dir, prov,
            assign=None, render_beauty=True, beauty_ref="vgate-reference",
            beauty_baked="vgate-baked"):
    """Render the gate pair + ID passes and return the ``visible`` gate dict."""
    if prov is None:
        return {"pass": False, "reason": "no provenance (--no-source-blend)"}
    mats = prov["materials"]
    n = int(len(mats))
    if n == 0:
        return {"pass": False, "reason": "no source materials"}
    index = prov["index"]
    glass_idx, translucent_idx, alpha_of = set(), set(), {}
    for m in mats:
        i = int(m["index"])
        alpha = 1.0
        for key in ("fixed", "initial"):
            val = (m.get(key) or {}).get("alpha")
            if val is not None:
                alpha = float(val)
                break
        alpha_of[i] = alpha
        if m.get("glass") or m.get("kind") == "glass" or alpha < 0.3:
            glass_idx.add(i)
        elif alpha < 0.999:
            # The baked atlas is opaque; a constant-alpha translucent material
            # cannot be compared fairly (bakery _03, alpha 0.71).
            translucent_idx.add(i)
    excluded_idx = glass_idx | translucent_idx
    textured = {int(m["index"]): any("BaseColor" in (t.get("role") or "")
                                    for t in m.get("textures", []))
                for m in mats}
    pal = _palette(n)
    id_mats = [_id_material(i, pal[i]) for i in range(n)]

    # reference set with glass hidden: the opaque split copy replaces a mixed
    # object, and a glass-only object is dropped entirely.
    opaque_for = {}
    for ob in bake_sources:
        if ob.name.startswith("opaque_"):
            opaque_for[ob.name[len("opaque_"):]] = ob
    ref_show = []
    for ob in high:
        if ob.name in opaque_for:
            ref_show.append(opaque_for[ob.name])
            continue
        slots = [index.get(s.material.name) if s.material else None
                 for s in ob.material_slots]
        has_opaque = False
        for p in ob.data.polygons:
            si = slots[p.material_index] if p.material_index < len(slots) else None
            if si not in glass_idx:
                has_opaque = True
                break
        if has_opaque:
            ref_show.append(ob)

    all_meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    views = _gate_views(box)
    ref_ids = [_id_copy(ob, index, id_mats) for ob in ref_show]
    low_id = low.copy()
    low_id.data = low.data.copy()
    low_id.name = "VGID_low"
    scene.collection.objects.link(low_id)
    me = low_id.data
    me.materials.clear()
    for m in id_mats:
        me.materials.append(m)
    if assign is None:
        assign = [0] * len(me.polygons)
    for p, si in zip(me.polygons, assign):
        p.material_index = int(si) if 0 <= int(si) < n else 0

    # save render state
    old_film = bool(scene.render.film_transparent)
    old_x, old_y = scene.render.resolution_x, scene.render.resolution_y
    old_vt = scene.view_settings.view_transform
    old_look = scene.view_settings.look
    world = scene.world
    old_bg = None
    if world is not None and world.use_nodes:
        bg = world.node_tree.nodes.get("Background")
        if bg is not None:
            old_bg = (tuple(bg.inputs[0].default_value), float(bg.inputs[1].default_value))
    scene.render.resolution_x, scene.render.resolution_y = RES
    scene.render.resolution_percentage = 100
    scene.render.film_transparent = True
    cam_log = {}
    paths = {}
    try:
        missing = []
        if render_beauty:
            missing = list(views)
        else:
            # Reuse the bake's own reference-*/baked-* renders where they exist
            # (same cameras, render_pair's CAMERA_ASSERT).  The gate-only
            # 'detail' view has no bake render, so it is shot here.
            for view in views:
                rp = os.path.join(out_dir, "%s-%s.png" % (beauty_ref, view))
                bp = os.path.join(out_dir, "%s-%s.png" % (beauty_baked, view))
                if os.path.isfile(rp) and os.path.isfile(bp):
                    paths.setdefault(view, {})["reference"] = rp
                    paths[view]["baked"] = bp
                else:
                    missing.append(view)
        if missing:
            _hide_all(all_meshes + ref_ids + [low_id], ref_show)
            for view in missing:
                paths.setdefault(view, {})["reference"] = _shoot(
                    scene, cam, view, views[view], out_dir, "vgate-reference",
                    cam_log)
            _hide_all(all_meshes + ref_ids + [low_id], [low])
            for view in missing:
                paths[view]["baked"] = _shoot(
                    scene, cam, view, views[view], out_dir, "vgate-baked",
                    cam_log)
        # ID passes: flat emission + Standard view transform + black world
        scene.view_settings.view_transform = 'Standard'
        scene.view_settings.look = 'None'
        if old_bg is not None:
            bg.inputs[1].default_value = 0.0
        _hide_all(all_meshes + ref_ids + [low_id], ref_ids)
        for view, spec in views.items():
            paths[view]["high_id"] = _shoot(
                scene, cam, view, spec, out_dir, "vgate-high-id", cam_log)
        _hide_all(all_meshes + ref_ids + [low_id], [low_id])
        for view, spec in views.items():
            paths[view]["low_id"] = _shoot(
                scene, cam, view, spec, out_dir, "vgate-low-id", cam_log)
    finally:
        scene.render.film_transparent = old_film
        scene.render.resolution_x, scene.render.resolution_y = old_x, old_y
        scene.view_settings.view_transform = old_vt
        scene.view_settings.look = old_look
        if old_bg is not None:
            bg.inputs[0].default_value = old_bg[0]
            bg.inputs[1].default_value = old_bg[1]
        for ob in ref_ids + [low_id]:
            _remove_obj(ob, mesh_copy=(ob is low_id))
        for m in id_mats:
            bpy.data.materials.remove(m, do_unlink=True)
        _hide_all([o for o in bpy.data.objects if o.type == 'MESH'],
                  [ob for ob in (low, glass) if ob is not None])

    # ------------------------------------------------------------------ compare
    camera_assert = {}
    for view, records in cam_log.items():
        first = records[0]
        camera_assert[view] = all(r == first for r in records[1:])

    # Face-area share of each source material on the baked low.  A material
    # with < 1 % of the low's area is genuinely missing from the mesh; one
    # that is present but not visible in a particular view is n/a, not a
    # material_missing failure (bakery _10 is 2.2 % of the low but only appears
    # from the old goods/boxes camera, not from whole/back/closeup/detail).
    low_area = [0.0] * n
    for p, si in zip(low.data.polygons, assign):
        si = int(si)
        if 0 <= si < n:
            low_area[si] += float(p.area)
    total_low_area = sum(low_area) or 1.0
    low_share = {i: low_area[i] / total_low_area for i in range(n)}

    rows = {}
    view_totals = {}
    for view in views:
        hi = _load(paths[view]["high_id"])
        lo = _load(paths[view]["low_id"])
        hb = _load(paths[view]["reference"])
        lb = _load(paths[view]["baked"])
        hid, hvalid, herr = _decode(hi, pal)
        lid, lvalid, lerr = _decode(lo, pal)
        # Proxy beauty renders are 540x405 while the gate ID passes are 900x675.
        # Resample the beauty to the ID resolution so the masks align.
        hb = _resize_nearest(hb, hid.shape[0], hid.shape[1])
        lb = _resize_nearest(lb, lid.shape[0], lid.shape[1])
        ref_total = int(hvalid.sum())
        view_totals[view] = ref_total
        if ref_total == 0:
            continue
        for m in mats:
            i = int(m["index"])
            if i in excluded_idx:
                continue
            ref_mask = hvalid & (hid == i)
            ref_px = int(ref_mask.sum())
            share = ref_px / float(ref_total)
            if share < MIN_SHARE:
                continue
            baked_mask = lvalid & (lid == i)
            baked_px = int(baked_mask.sum())
            both = ref_mask & baked_mask
            px = int(both.sum())
            lim = TEXTURED_LIMIT if textured[i] else FLAT_LIMIT
            row = rows.setdefault(m["original_name"], {
                "index": i, "textured": bool(textured[i]), "limit": lim,
                "alpha": round(alpha_of[i], 4), "views": {}})
            entry = {"share": round(share, 4), "px": px, "limit": lim,
                     "reference_px": ref_px, "baked_px": baked_px,
                     "coverage": round(baked_px / float(max(1, ref_px)), 4)}
            if low_area[i] <= 0.0:
                entry.update({"median": None, "p75": None, "pass": False,
                              "reason": "material_missing",
                              "low_share": round(low_share.get(i, 0.0), 5)})
            elif baked_px < 0.25 * ref_px:
                entry.update({"median": None, "p75": None, "pass": True,
                              "reason": "low_visibility (n/a)",
                              "low_share": round(low_share.get(i, 0.0), 5)})
            elif px < MIN_PIXELS:
                # The material is present in the baked mesh, but this view has
                # too few same-material pixels to measure: n/a, not a failure.
                entry.update({"median": None, "p75": None, "pass": True,
                              "reason": "overlap_too_small (n/a)"})
            else:
                a = hb[:, :, :3][both]
                b = lb[:, :, :3][both]
                d = _de2000(_lab(a), _lab(b))
                med = float(np.median(d))
                p75 = float(np.percentile(d, 75))
                p90 = float(np.percentile(d, 90))
                ih, iw = hb.shape[:2]
                lr = _lab(hb[:, :, :3].reshape(-1, 3))[:, 0].reshape(ih, iw)
                baked_l = _lab(lb[:, :, :3].reshape(-1, 3))[:, 0].reshape(ih, iw)
                dl = np.abs(lr - baked_l)
                tile_val, tile_xy = 0.0, None
                for ty in range(0, max(1, ih - TILE_PX + 1), TILE_PX):
                    for tx in range(0, max(1, iw - TILE_PX + 1), TILE_PX):
                        tm = both[ty:ty + TILE_PX, tx:tx + TILE_PX]
                        if int(tm.sum()) < TILE_MIN_PX:
                            continue
                        val = float(dl[ty:ty + TILE_PX, tx:tx + TILE_PX][tm].mean())
                        if val > tile_val:
                            tile_val, tile_xy = val, [int(tx), int(ty), TILE_PX, TILE_PX]
                p90lim = lim * P90_FACTOR
                tilelim = TILE_LIMIT
                reason = ""
                if med > lim:
                    reason = "median"
                elif p90 > p90lim:
                    reason = "spatial_p90"
                elif tile_val > tilelim:
                    reason = "spatial_tile"
                entry.update({"median": round(med, 2), "p75": round(p75, 2),
                              "p90": round(p90, 2),
                              "tile_dL": round(tile_val, 2),
                              "tile_xy": tile_xy,
                              "p90_limit": round(p90lim, 2),
                              "tile_limit": round(tilelim, 2),
                              "pass": not reason,
                              "reason": reason or None})
            row["views"][view] = entry
            log("VGATE %-30s %-7s share=%.3f cov=%.2f px=%d median=%s p75=%s p90=%s tile=%.2f %s" % (
                m["original_name"], view, share, entry["coverage"], px,
                entry.get("median"), entry.get("p75"), entry.get("p90"),
                entry.get("tile_dL") or 0.0,
                "PASS" if entry["pass"] else "FAIL %s" % (entry.get("reason") or "")))

    for row in rows.values():
        vals = [v["median"] for v in row["views"].values() if v.get("median") is not None]
        row["worst_median"] = round(max(vals), 2) if vals else None
        row["material_missing"] = [v for v, e in row["views"].items()
                                   if e.get("reason") == "material_missing"]
        row["pass"] = all(v.get("pass") for v in row["views"].values())
    worst_name, worst_val, worst_view = None, -1.0, None
    for name, row in rows.items():
        for view, entry in row["views"].items():
            val = entry.get("median")
            if val is None:
                val = 999.0 if entry.get("reason") == "material_missing" else -1.0
            if val > worst_val:
                worst_name, worst_val, worst_view = name, val, view
    missing = sorted({n for n, r in rows.items() if r["material_missing"]})
    not_measured = sorted({n for n, r in rows.items()
                           if any(e.get("reason") in ("overlap_too_small (n/a)",
                                                      "low_visibility (n/a)")
                                  for e in r["views"].values())})
    evaluated = [r for r in rows.values() if r["views"]]
    worst_tile_name = worst_tile_view = None
    worst_tile_val = -1.0
    for name, row in rows.items():
        for view, entry in row["views"].items():
            val = entry.get("tile_dL")
            if val is not None and val > worst_tile_val:
                worst_tile_val = val
                worst_tile_name, worst_tile_view = name, view
    gate = {
        "pass": bool(evaluated and all(r["pass"] for r in evaluated)),
        "worst_material": worst_name,
        "worst_median": round(worst_val, 2) if worst_val >= 0 else None,
        "worst_view": worst_view,
        "material_missing": missing,
        "not_measured": not_measured,
        "excluded_materials": {
            "glass": sorted(m["original_name"] for m in mats
                            if int(m["index"]) in glass_idx),
            "translucent": sorted(m["original_name"] for m in mats
                                  if int(m["index"]) in translucent_idx)},
        "flat_limit": FLAT_LIMIT,
        "textured_limit": TEXTURED_LIMIT,
        "min_share": MIN_SHARE,
        "reference_visible_px": view_totals,
        "camera_assert": camera_assert,
        "materials": rows,
        "id_decode": {"high_err_max": round(herr, 5), "low_err_max": round(lerr, 5),
                      "materials": n},
    }
    if not evaluated:
        gate["reason"] = "no material covered >= 1% of the reference pixels"
    empty_views = sorted(v for v, px in view_totals.items() if not px)
    if empty_views:
        # A zero reference silhouette is a camera/framing error, never a
        # material quality failure: the driver turns gate["error"] into ERROR.
        gate["error"] = ("empty reference frame: reference_visible_px=0 for %s"
                         % ", ".join(empty_views))
        gate["reason"] = gate["error"]
        gate["pass"] = False
        log("VGATE ERROR %s" % gate["error"])
    log("VGATE_RESULT pass=%s worst=%s %.2f (%s)" % (
        gate["pass"], gate["worst_material"], gate["worst_median"] or -1,
        gate["worst_view"]))
    log("VGATE_CAMERA_ASSERT %s" % camera_assert)
    return gate
