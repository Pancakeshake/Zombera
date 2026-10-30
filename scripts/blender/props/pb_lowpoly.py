"""Low-poly build, BVH distance validation, normal cleanup and UV unwrap."""
import math
import os

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

from pb_common import log, tri_count
from pb_materials import assign_material


def activate(ob):
    bpy.ops.object.select_all(action='DESELECT')
    ob.select_set(True)
    bpy.context.view_layer.objects.active = ob


def build_bvh(meshes, with_mats=False):
    verts, polys, poly_mats = [], [], []
    for ob in meshes:
        me = ob.data
        mw = ob.matrix_world
        base = len(verts)
        slot_names = [s.material.name if s.material is not None else ""
                      for s in ob.material_slots]
        verts.extend(mw @ v.co for v in me.vertices)
        me.calc_loop_triangles()
        for lt in me.loop_triangles:
            polys.append(tuple(base + i for i in lt.vertices))
            idx = lt.material_index
            poly_mats.append(slot_names[idx] if 0 <= idx < len(slot_names) else "")
    log("BVH verts=%d tris=%d build..." % (len(verts), len(polys)))
    bvh = BVHTree.FromPolygons(verts, polys, all_triangles=True)
    del verts, polys
    if with_mats:
        return bvh, poly_mats
    return bvh


def measure_vertices(ob, bvh, over_limit):
    mw = ob.matrix_world
    mx = 0.0
    over = 0
    for v in ob.data.vertices:
        hit = bvh.find_nearest(mw @ v.co)
        d = hit[3] if hit[0] is not None else 999.0
        mx = max(mx, d)
        if d > over_limit:
            over += 1
    return mx, over


def stage(tag, objs, bvh, over_limit):
    mx = 0.0
    over = 0
    for ob in objs:
        m, n = measure_vertices(ob, bvh, over_limit)
        mx = max(mx, m)
        over += n
    log("STAGE %s tris=%d maxdist_mm=%.2f over_limit=%d" % (
        tag, sum(tri_count(ob) for ob in objs), mx * 1000.0, over))
    return mx, over


def mod(ob, kind, **kw):
    activate(ob)
    m = ob.modifiers.new(kind, kind)
    for k, v in kw.items():
        setattr(m, k, v)
    bpy.ops.object.modifier_apply(modifier=m.name)


def make_low_copies(low_sources):
    lows = []
    for src in low_sources:
        c = src.copy()
        c.data = src.data.copy()
        bpy.context.scene.collection.objects.link(c)
        c.name = "low_" + src.name
        lows.append(c)
    log("LOW copies=%d" % len(lows))
    return lows


def apply_transform(objs):
    if not objs:
        return
    bpy.ops.object.select_all(action='DESELECT')
    for ob in objs:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)


def remove_empty(objs):
    keep = []
    for ob in objs:
        if len(ob.data.polygons) == 0:
            data = ob.data
            bpy.data.objects.remove(ob, do_unlink=True)
            bpy.data.meshes.remove(data)
            log("DROP empty object")
        else:
            keep.append(ob)
    return keep


def drop_micro(ob, micro):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.verts.ensure_lookup_table()
    mw, seen, kill = ob.matrix_world, set(), []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, comp = [v], []
        seen.add(v.index)
        while stack:
            x = stack.pop()
            comp.append(x)
            for e in x.link_edges:
                y = e.other_vert(x)
                if y.index not in seen:
                    seen.add(y.index)
                    stack.append(y)
        w = [mw @ c.co for c in comp]
        span = (Vector((max(p.x for p in w), max(p.y for p in w), max(p.z for p in w)))
                - Vector((min(p.x for p in w), min(p.y for p in w), min(p.z for p in w))))
        if span.length < micro:
            kill.extend(comp)
    if kill:
        bmesh.ops.delete(bm, geom=kill, context='VERTS')
    bm.to_mesh(ob.data)
    bm.free()


def material_boundary_weights(ob, name="__mat_boundary__", bvh=None,
                              bvh_mats=None, tol=0.0):
    """Weight 0 on material borders + contact with another material, 1 inside.

    Blender's Decimate vertex-group influence with these weights keeps the
    border vertices exactly where they are (verified on a material-split grid:
    199/199 border positions preserved at 20% ratio) while the interior
    collapses.  `bvh_mats` adds the inter-object case: a cushion vertex lying on
    the wood is pinned even though the cushion object itself has one material.
    """
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.verts.ensure_lookup_table()
    border = set()
    for e in bm.edges:
        if len(e.link_faces) < 2:
            # Open silhouette borders are not material borders; pinning every
            # thin-shelf/book edge stalled the beverage at 21k tris.
            continue
        mi = e.link_faces[0].material_index
        if any(f.material_index != mi for f in e.link_faces[1:]):
            border.update(v.index for v in e.verts)
    if bvh is not None and bvh_mats and tol > 0.0:
        mw = ob.matrix_world
        for v in bm.verts:
            if not v.link_faces:
                continue
            low_mat = v.link_faces[0].material_index
            slots = [s.material.name if s.material is not None else ""
                     for s in ob.material_slots]
            low_name = slots[low_mat] if 0 <= low_mat < len(slots) else ""
            hit = bvh.find_nearest(mw @ v.co)
            if hit[0] is None or hit[2] is None:
                continue
            hi_name = bvh_mats[hit[2]] if 0 <= hit[2] < len(bvh_mats) else ""
            if hi_name and hi_name != low_name and hit[3] <= tol:
                border.add(v.index)
    bm.free()
    if not border:
        return None, 0
    old = ob.vertex_groups.get(name)
    if old is not None:
        ob.vertex_groups.remove(old)
    vg = ob.vertex_groups.new(name=name)
    interior = [v.index for v in ob.data.vertices if v.index not in border]
    if interior:
        vg.add(interior, 1.0, 'REPLACE')
    if border:
        vg.add(list(border), 0.0, 'REPLACE')
    return vg, len(border)


def collapse_objects(lows, target, limit, bvh, over_limit, retry=True, retry_names=None,
                     bvh_mats=None):
    mid = sum(tri_count(c) for c in lows)
    ratio0 = min(1.0, float(target) / max(1, mid))
    log("COLLAPSE mid=%d target=%d global_ratio=%.5f limit_mm=%.3f" % (
        mid, target, ratio0, limit * 1000.0))
    records = []
    for c in sorted(lows, key=lambda x: x.name):
        if tri_count(c) <= 60:
            records.append({"object": c.name, "ratio": 1.0, "tris": tri_count(c),
                            "maxdist_mm": 0.0, "attempts": 0, "retried": False,
                            "boundary_verts": 0})
            continue
        base = c.data.copy()
        ratio = ratio0
        attempts = 0
        mx = 0.0
        boundary = 0
        while True:
            old = c.data
            c.data = base.copy()
            if old is not None:
                bpy.data.meshes.remove(old)
            vg, boundary = material_boundary_weights(
                c, bvh=bvh, bvh_mats=bvh_mats, tol=0.0)
            kw = {}
            if vg is not None:
                kw = {"vertex_group": vg.name, "vertex_group_factor": 1.0}
            mod(c, 'DECIMATE', decimate_type='COLLAPSE', ratio=ratio,
                use_collapse_triangulate=True, **kw)
            g = c.vertex_groups.get("__mat_boundary__")
            if g is not None:
                c.vertex_groups.remove(g)
            mx, _over = measure_vertices(c, bvh, over_limit)
            attempts += 1
            log("COLLAPSE %s ratio=%.4f tris=%d maxdist_mm=%.2f boundary=%d" % (
                c.name, ratio, tri_count(c), mx * 1000.0, boundary))
            if mx <= limit or ratio >= 1.0 or not retry:
                break
            if retry_names is not None and c.name not in retry_names:
                break
            ratio = min(1.0, ratio * 2.0)
        bpy.data.meshes.remove(base)
        records.append({"object": c.name, "ratio": ratio, "tris": tri_count(c),
                        "maxdist_mm": mx * 1000.0, "attempts": attempts,
                        "retried": attempts > 1, "boundary_verts": boundary})
    log("COLLAPSE total=%d target=%d" % (sum(tri_count(c) for c in lows), target))
    return ratio0, records


def split_material_pieces(low, face_names):
    """Copy the low into one object per source material.

    The low's face assignment is the exact source material captured before
    assign_atlas().  Baking each piece only against the high sources that own
    that material is what stops a cushion-edge face sampling wood, or a shelf
    lip sampling the books behind it.
    """
    groups = {}
    for p, name in zip(low.data.polygons, face_names):
        groups.setdefault(name or "", []).append(p.index)
    pieces = []
    for name, keep in sorted(groups.items()):
        c = low.copy()
        c.data = low.data.copy()
        bpy.context.scene.collection.objects.link(c)
        c.name = "lowmat_%s" % (name or "none")[:40]
        bm = bmesh.new()
        bm.from_mesh(c.data)
        bm.faces.ensure_lookup_table()
        keep_set = set(keep)
        drop = [f for f in bm.faces if f.index not in keep_set]
        if drop:
            bmesh.ops.delete(bm, geom=drop, context='FACES')
        bm.to_mesh(c.data)
        bm.free()
        c.data.update()
        pieces.append({"low": c, "material": name, "tris": tri_count(c)})
    log("MATPIECES groups=%d tris=%s" % (
        len(pieces), [p["tris"] for p in pieces]))
    return pieces


def join_lows(lows, stem):
    if not lows:
        raise RuntimeError("no opaque low-poly objects")
    bpy.ops.object.select_all(action='DESELECT')
    for c in lows:
        c.select_set(True)
    bpy.context.view_layer.objects.active = lows[0]
    bpy.ops.object.join()
    low = bpy.context.view_layer.objects.active
    low.name = "%s_low" % stem
    return low


def clean_normals(low):
    activate(low)
    try:
        bpy.ops.mesh.customdata_custom_splitnormals_clear()
    except (RuntimeError, AttributeError):
        log("NORMALS no custom split normals to clear")
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.normals_make_consistent(inside=False)
    bpy.ops.object.mode_set(mode='OBJECT')


def pair_scan(ob, bvh, remove):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    bm.normal_update()
    mw = ob.matrix_world
    rot = mw.to_3x3()
    buckets, kill, pairs = {}, set(), 0
    cell = 0.001

    def openness(c, n):
        hit = bvh.ray_cast(c + n * 0.0005, n, 0.10)
        return hit[3] if hit[0] is not None else 0.10

    for f in bm.faces:
        c = mw @ f.calc_center_median()
        n = (rot @ f.normal).normalized()
        area = f.calc_area()
        key = (int(math.floor(c.x / cell)), int(math.floor(c.y / cell)),
               int(math.floor(c.z / cell)))
        hit = None
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    for g in buckets.get((key[0] + dx, key[1] + dy, key[2] + dz), ()):
                        if g[3] in kill:
                            continue
                        if (c - g[0]).length > 0.001:
                            continue
                        if abs(area - g[2]) > 0.05 * max(area, g[2], 1e-12):
                            continue
                        if n.dot(g[1]) < -0.99:
                            hit = g
                            break
                    if hit:
                        break
                if hit:
                    break
            if hit:
                break
        if hit is None:
            buckets.setdefault(key, []).append((c, n, area, f))
            continue
        pairs += 1
        if not remove:
            continue
        sf, sg = openness(c, n), openness(hit[0], hit[1])
        if abs(sf - sg) < 1e-4:
            hn = bvh.find_nearest(c)[1]
            if hn is not None:
                sf, sg = n.dot(hn), hit[1].dot(hn)
            else:
                sf, sg = n.z, hit[1].z
        kill.add(hit[3] if sf >= sg else f)
    if remove and kill:
        bmesh.ops.delete(bm, geom=list(kill), context='FACES')
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context='VERTS')
    bm.to_mesh(ob.data)
    bm.free()
    return pairs


def clean_pairs(low, bvh):
    pairs = pair_scan(low, bvh, True)
    log("COINCIDENT pairs=%d removed=%d rule=outward-ray" % (pairs, pairs))
    remaining = pair_scan(low, bvh, False)
    log("COINCIDENT remaining=%d" % remaining)
    return pairs, remaining


def _finish_low(low, bvh):
    """The post-join cleanup prop_bake runs, without the STAGE logging."""
    activate(low)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.remove_doubles(threshold=0.0005)
    bpy.ops.object.mode_set(mode='OBJECT')
    clean_normals(low)
    clean_pairs(low, bvh)


def _tail_tris(lows, stem, bvh):
    """Exact final low tri count for this collapse, without touching `lows`."""
    collection = bpy.context.scene.collection
    copies = []
    for c in lows:
        d = c.copy()
        d.data = c.data.copy()
        d.name = "tail_" + c.name
        collection.objects.link(d)
        copies.append(d)
    tail = join_lows(copies, stem + "_tail")
    _finish_low(tail, bvh)
    n = tri_count(tail)
    data = tail.data
    bpy.data.objects.remove(tail, do_unlink=True)
    bpy.data.meshes.remove(data)
    return n


def _snapshot(lows):
    return {c.name: c.data.copy() for c in lows}


def _restore(lows, snap):
    for c in lows:
        old = c.data
        c.data = snap[c.name].copy()
        bpy.data.meshes.remove(old)


def collapse_budget(lows, glass_tris, max_tris, min_tris, hard_limit, bvh, stem):
    """Find the base collapse target whose FINAL low+glass count lands in the band.

    Phase 1 decimates every object once.  Any object whose single-pass error
    exceeds the budget spike guard is then given the normal distance retry, and
    the base target is searched again with a lower budget so the retried objects
    take a larger share.  Objects already inside the guard stay single-pass:
    retrying all of them floors the total at 7,599 on the bakery, above 7,000.
    """
    mid = sum(tri_count(c) for c in lows)
    snap = _snapshot(lows)
    budget_low = max(1, max_tris - glass_tris)
    guess = max(1, int(round(budget_low * 0.45)))
    guard_mm = hard_limit * 1000.0
    tries = []
    best = None
    ratio0, records = 0.0, []

    def attempt(k, target, names):
        nonlocal ratio0, records
        _restore(lows, snap)
        retry = bool(names)
        ratio0, records = collapse_objects(
            lows, target, hard_limit if retry else 0.0, bvh,
            hard_limit if retry else 0.0, retry=retry, retry_names=names)
        low_final = _tail_tris(lows, stem, bvh)
        total = low_final + glass_tris
        maxdist = max([r["maxdist_mm"] for r in records] or [0.0])
        rec = {"try": k, "base_target": target, "total": total,
               "low": low_final, "glass": glass_tris,
               "collapse_total": sum(tri_count(c) for c in lows),
               "maxdist_mm": round(maxdist, 4),
               "in_band": bool(min_tris <= total <= max_tris),
               "spike_ok": bool(maxdist <= guard_mm),
               "retry_objects": sorted(names),
               "ratio0": ratio0, "records": records}
        tries.append(rec)
        log("BUDGET try=%d base_target=%d total=%d maxdist_mm=%.2f retried=%d" % (
            k, target, total, maxdist, len(names)))
        return rec

    def search(k0, start, names):
        nonlocal best
        lo = hi = None
        target = start
        for k in range(k0, 9):
            if target < 1:
                break
            rec = attempt(k, target, names)
            if rec["in_band"]:
                best = rec
                return
            if rec["total"] > max_tris:
                hi = target
                target = (max(1, target // 2) if lo is None else (lo + hi) // 2)
                if target >= hi:
                    target = hi - 1
            else:
                lo = target
                target = (min(mid, target * 2) if hi is None else (lo + hi) // 2)
                if target <= lo:
                    target = lo + 1
            if any(t["base_target"] == target for t in tries):
                target = max(1, target - 1)

    log("BUDGET start mid=%d glass=%d band=[%d,%d] guard_mm=%.2f guess=%d" % (
        mid, glass_tris, min_tris, max_tris, guard_mm, guess))
    first = attempt(1, guess, set())
    spike_list = sorted((r for r in records if r["maxdist_mm"] > guard_mm),
                        key=lambda r: -r["maxdist_mm"])
    names = {spike_list[0]["object"]} if spike_list else set()
    if names:
        log("BUDGET spike_objects=%s -> retrying only the worst (budget); "
            "residual=%s" % (sorted(names),
                            [r["object"] for r in spike_list[1:]]))
        search(2, max(1, int(round(guess * 0.8))), names)
    elif first["in_band"]:
        best = first
    else:
        search(2, guess, set())

    if best is None and tries:
        pool = [t for t in tries if t["retry_objects"]] or tries
        under = [t for t in pool if t["total"] <= max_tris]
        best = (max(under, key=lambda t: t["total"]) if under
                else min(pool, key=lambda t: t["total"]))
        names = set(best["retry_objects"])
        _restore(lows, snap)
        ratio0, records = collapse_objects(
            lows, best["base_target"], hard_limit if names else 0.0, bvh,
            hard_limit if names else 0.0, retry=bool(names), retry_names=names)
        log("BUDGET no try in band; keeping try=%d total=%d" % (
            best["try"], best["total"]))
    for d in snap.values():
        bpy.data.meshes.remove(d)

    return {
        "hard_limit_m": hard_limit,
        "hard_limit_mm": round(hard_limit * 1000.0, 4),
        "mid_tris": mid,
        "glass_tris": glass_tris,
        "base_target": best["base_target"] if best else None,
        "chosen_try": best["try"] if best else None,
        "retry_objects": best["retry_objects"] if best else [],
        "predicted_low": best["low"] if best else None,
        "predicted_total": best["total"] if best else None,
        "in_band": bool(best["in_band"]) if best else False,
        "tries": [{k: v for k, v in t.items()
                   if k not in ("records", "ratio0")} for t in tries],
        "ratio0": ratio0,
        "records": records,
    }

def uv_material_image(low, assign, size, path):
    """UV layout raster with one colour per SRC material (diagnostic)."""
    import numpy as np
    uv = np.zeros(len(low.data.loops) * 2, dtype=np.float64)
    low.data.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    pal = np.array([[0.90, 0.15, 0.15], [0.15, 0.75, 0.20], [0.15, 0.35, 0.95],
                    [0.95, 0.75, 0.10], [0.75, 0.20, 0.85], [0.10, 0.80, 0.85],
                    [0.95, 0.45, 0.10], [0.55, 0.35, 0.15], [0.90, 0.45, 0.65],
                    [0.40, 0.85, 0.55], [0.20, 0.55, 0.35], [0.65, 0.65, 0.95],
                    [0.95, 0.95, 0.55], [0.35, 0.20, 0.55], [0.55, 0.85, 0.95],
                    [0.85, 0.55, 0.85], [0.55, 0.55, 0.55], [0.95, 0.25, 0.45],
                    [0.25, 0.95, 0.75], [0.75, 0.95, 0.35]], dtype=np.float32)
    img = np.zeros((size, size, 4), dtype=np.float32)
    img[:, :, 3] = 1.0
    for p, si in zip(low.data.polygons, assign):
        col = pal[int(si) % len(pal)]
        li = list(p.loop_indices)
        for k in range(1, len(li) - 1):
            a0, b0, c0 = uv[li[0]], uv[li[k]], uv[li[k + 1]]
            x0, x1, x2 = a0[0] * size - 0.5, b0[0] * size - 0.5, c0[0] * size - 0.5
            y0, y1, y2 = a0[1] * size - 0.5, b0[1] * size - 0.5, c0[1] * size - 0.5
            minx = max(0, int(math.floor(min(x0, x1, x2))))
            maxx = min(size - 1, int(math.ceil(max(x0, x1, x2))))
            miny = max(0, int(math.floor(min(y0, y1, y2))))
            maxy = min(size - 1, int(math.ceil(max(y0, y1, y2))))
            if maxx < minx or maxy < miny:
                continue
            det = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
            if abs(det) < 1e-12:
                continue
            xs = np.arange(minx, maxx + 1) + 0.5
            ys = np.arange(miny, maxy + 1) + 0.5
            gx, gy = np.meshgrid(xs, ys)
            w0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / det
            w1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / det
            w2 = 1.0 - w0 - w1
            eps = -1e-9
            inside = (w0 >= eps) & (w1 >= eps) & (w2 >= eps)
            img[miny:maxy + 1, minx:maxx + 1, :3][inside] = col
    bimg = bpy.data.images.new("uv_materials", size, size, alpha=False)
    bimg.colorspace_settings.name = 'Non-Color'
    bimg.pixels.foreach_set(img.ravel())
    bimg.update()
    bimg.filepath_raw = path
    bimg.file_format = 'PNG'
    bimg.save()
    bpy.data.images.remove(bimg)
    return path


def enforce_budget(low, glass_tris, max_tris, bvh, bvh_mats=None, tol=0.002):
    """Force the joined low under max_tris with global collapse steps.

    The per-object collapse ends up a little over the midpoint target (the
    retry/minimum-triangle rules add tris back), which is how pass 5 produced
    15,318 / 16,361 / 7,004 against 15,000 / 15,000 / 7,000.  This final step
    decimates the joined low until low+glass is under the hard max.
    """
    target_low = max(1, int(max_tris) - int(glass_tris))
    info = {"pre_low": tri_count(low), "pre_total": tri_count(low) + glass_tris,
            "max_tris": int(max_tris), "glass_tris": int(glass_tris),
            "target_low": target_low, "tries": []}
    for attempt in range(6):
        now = tri_count(low)
        total = now + glass_tris
        if total <= max_tris:
            break
        ratio = max(0.01, min(0.999, (target_low - 8) / float(max(1, now))))
        vg, bverts = material_boundary_weights(
            low, bvh=bvh, bvh_mats=bvh_mats, tol=tol)
        kw = {}
        if vg is not None:
            kw = {"vertex_group": vg.name, "vertex_group_factor": 1.0}
        mod(low, 'DECIMATE', decimate_type='COLLAPSE', ratio=ratio,
            use_collapse_triangulate=True, **kw)
        g = low.vertex_groups.get("__mat_boundary__")
        if g is not None:
            low.vertex_groups.remove(g)
        info["boundary_verts"] = bverts
        activate(low)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.mesh.remove_doubles(threshold=0.0005)
        bpy.ops.object.mode_set(mode='OBJECT')
        after = tri_count(low)
        info["tries"].append({"try": attempt + 1, "ratio": round(ratio, 6),
                              "low": after, "total": after + glass_tris})
        log("ENFORCE try=%d ratio=%.5f low=%d total=%d max=%d" % (
            attempt + 1, ratio, after, after + glass_tris, max_tris))
        if after >= now:
            log("ENFORCE no progress at %d tris; stopping" % after)
            break
    info["post_low"] = tri_count(low)
    info["post_total"] = tri_count(low) + glass_tris
    info["within_max"] = bool(info["post_total"] <= max_tris)
    info["within_1_3"] = bool(info["post_total"] <= 1.3 * max_tris)
    log("ENFORCE result pre=%d post=%d max=%d within_max=%s" % (
        info["pre_total"], info["post_total"], max_tris, info["within_max"]))
    return info


def _uv_area(uv, polygons):
    total = 0.0
    for p in polygons:
        li = p.loop_indices
        a0 = uv[li[0]]
        for k in range(1, len(li) - 1):
            b0, c0 = uv[li[k]], uv[li[k + 1]]
            total += abs((b0[0] - a0[0]) * (c0[1] - a0[1])
                         - (c0[0] - a0[0]) * (b0[1] - a0[1])) / 2.0
    return total


def _uv_mask(low, uv, size, path):
    counts = np.zeros((size, size), dtype=np.uint16)
    for p in low.data.polygons:
        li = list(p.loop_indices)
        if len(li) < 3:
            continue
        for k in range(1, len(li) - 1):
            a0, b0, c0 = uv[li[0]], uv[li[k]], uv[li[k + 1]]
            x0, x1, x2 = a0[0] * size - 0.5, b0[0] * size - 0.5, c0[0] * size - 0.5
            y0, y1, y2 = a0[1] * size - 0.5, b0[1] * size - 0.5, c0[1] * size - 0.5
            minx = max(0, int(math.floor(min(x0, x1, x2))))
            maxx = min(size - 1, int(math.ceil(max(x0, x1, x2))))
            miny = max(0, int(math.floor(min(y0, y1, y2))))
            maxy = min(size - 1, int(math.ceil(max(y0, y1, y2))))
            if maxx < minx or maxy < miny:
                continue
            det = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
            if abs(det) < 1e-12:
                continue
            xs = np.arange(minx, maxx + 1) + 0.5
            ys = np.arange(miny, maxy + 1) + 0.5
            gx, gy = np.meshgrid(xs, ys)
            w0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / det
            w1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / det
            w2 = 1.0 - w0 - w1
            eps = 1e-9
            inside = (((w0 >= -eps) & (w1 >= -eps) & (w2 >= -eps))
                      | ((w0 <= eps) & (w1 <= eps) & (w2 <= eps)))
            counts[miny:maxy + 1, minx:maxx + 1] += inside.astype(np.uint16)
    mask = counts > 0
    inside_px = int(mask.sum())
    overlap_px = int((counts > 1).sum())
    with open(path, "wb") as f:
        f.write(("P5\n%d %d\n255\n" % (size, size)).encode())
        f.write(np.where(mask[::-1], 255, 0).astype(np.uint8).tobytes())
    return inside_px, overlap_px


def uv_mask_bool(low, size):
    """Bottom-up boolean mask of the low's atlas coverage (image pixel order)."""
    import os
    import tempfile

    uv = np.zeros(len(low.data.loops) * 2, dtype=np.float64)
    low.data.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    path = os.path.join(tempfile.gettempdir(), "uvmask_%d.pgm" % os.getpid())
    _uv_mask(low, uv, size, path)
    data = open(path, "rb").read()
    os.remove(path)
    head = data.split(b"\n", 3)
    w, h = [int(v) for v in head[1].split()]
    arr = np.frombuffer(head[3], dtype=np.uint8).reshape(h, w)
    return arr[::-1] > 0


def write_uv_mask(low, size, out_dir):
    """Re-rasterise the existing UVs at another atlas size (texture retry)."""
    uv = np.zeros(len(low.data.loops) * 2, dtype=np.float64)
    low.data.uv_layers.active.data.foreach_get("uv", uv)
    uv = uv.reshape(-1, 2)
    inside_px, overlap_px = _uv_mask(low, uv, size,
                                     os.path.join(out_dir, "uvmask.pgm"))
    return {"coverage": _uv_area(uv, low.data.polygons),
            "inside_px": inside_px, "overlap_px": overlap_px,
            "overlap_pct": 100.0 * overlap_px / max(1, inside_px),
            "size": size}


def unwrap(low, size, out_dir):
    for uv in list(low.data.uv_layers):
        low.data.uv_layers.remove(uv)
    low.data.uv_layers.new(name="UVMap")
    activate(low)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    margin = 4.0 / size
    log("UV margin=%.8f fraction = %.2f px at %d" % (margin, margin * size, size))
    variants, uv_variants = [], []
    for angle in (89.0, 66.0, 45.0):
        bpy.ops.uv.smart_project(angle_limit=math.radians(angle), island_margin=0.0,
                                 scale_to_bounds=False)
        bpy.ops.uv.pack_islands(rotate=True, margin=margin, margin_method='FRACTION',
                                shape_method='CONCAVE')
        bpy.ops.object.mode_set(mode='OBJECT')
        uv = np.zeros(len(low.data.loops) * 2, dtype=np.float64)
        low.data.uv_layers.active.data.foreach_get("uv", uv)
        uv = uv.reshape(-1, 2)
        area = _uv_area(uv, low.data.polygons)
        variants.append({"angle": angle, "coverage": area})
        uv_variants.append(uv.copy())
        log("UV_VARIANT angle=%.0f area=%.4f" % (angle, area))
        if area >= 0.40:
            break
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.object.mode_set(mode='OBJECT')
    best = max(range(len(variants)), key=lambda i: variants[i]["coverage"])
    if best != len(variants) - 1:
        low.data.uv_layers.active.data.foreach_set("uv", uv_variants[best].ravel())
        low.data.update()
        log("UV_SELECTED angle=%.0f (best of %d)" % (
            variants[best]["angle"], len(variants)))
    uv = uv_variants[best]
    coverage = variants[best]["coverage"]
    inside_px, overlap_px = _uv_mask(low, uv, size, os.path.join(out_dir, "uvmask.pgm"))
    stats = {
        "coverage": coverage,
        "inside_px": inside_px,
        "overlap_px": overlap_px,
        "overlap_pct": 100.0 * overlap_px / max(1, inside_px),
        "margin_px": 4.0,
        "margin_fraction": margin,
        "variants": variants,
        "size": size,
    }
    log("UVCOVER area=%.4f inside=%d overlap=%d margin_px=4.0" % (
        coverage, inside_px, overlap_px))
    if coverage < 0.30:
        log("WARNING UV coverage below 0.30: %.3f" % coverage)
    return stats


def prepare_glass(glass_objs, gmat, stem):
    if not glass_objs:
        return None
    for ob in glass_objs:
        mod(ob, 'TRIANGULATE')
    assign_material(glass_objs, gmat)
    bpy.ops.object.select_all(action='DESELECT')
    for ob in glass_objs:
        ob.select_set(True)
    bpy.context.view_layer.objects.active = glass_objs[0]
    if len(glass_objs) > 1:
        bpy.ops.object.join()
    glass = bpy.context.view_layer.objects.active
    glass.name = "%s_glass" % stem
    while glass.data.uv_layers:
        glass.data.uv_layers.remove(glass.data.uv_layers[0])
    glass.data.uv_layers.new(name="UVMap")
    return glass
