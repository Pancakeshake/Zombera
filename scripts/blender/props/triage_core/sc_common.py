"""Shell cut 10 props: drop invisible pieces, close recesses, reduce to budget.

One argument-driven script, no per-prop code:
  blender -b --factory-startup --python sc10_run.py -- --stem black-toaster-008

Steps per prop: pipeline import+scale -> loose pieces -> outside rays (through
glass) -> generic drop rule -> render-diff safeguard -> welded recess caps ->
per-piece planar+collapse to the catalogue budget (cut and uncut) -> measure ->
renders. Writes everything under shellcut10\<stem>\.
"""
import argparse
import ast
import csv
import json
import math
import os
import sys
import time

import bpy
import bmesh
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

PROPS_DIR = r"A:\Zombera\scripts\blender\props"
if PROPS_DIR not in sys.path:
    sys.path.insert(0, PROPS_DIR)
import pb_import  # noqa: E402
import pass_through  # noqa: E402
from pb_common import tri_count  # noqa: E402

BASE = r"A:\Zombera\artifacts\prop-bake\_pipeline-pilot\shellcut10"
CATALOGUE = r"A:\Zombera\artifacts\asset-library\discovery\catalogue.csv"
STEMMAP = os.path.join(BASE, "stems.json")

DIRS = 192
GRID = 128
DEPTH_LIMIT = 0.015
DIR_LIMIT = 0.35
VIS_LIMIT = 0.02
AREA_MIN = 1.0e-4
SAFEGUARD_FRAC = 0.002
CAP_DEPTH = 0.0175
PLANAR_DEG = 3.0
ID_PX = 512
LEVELS = [0.005, 0.04, 0.11, 0.26, 0.50, 0.80]
WIRE_R = 0.00030
WIRE_LIMIT_TRIS = 40000


def log(m):
    print("[sc10] " + m, flush=True)


def catalogue():
    out = {}
    with open(CATALOGUE, encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            out[row["stem"]] = row
    return out


# --------------------------------------------------------------------------
def fibonacci(n):
    out = []
    ga = math.pi * (3.0 - math.sqrt(5.0))
    for i in range(n):
        z = 1.0 - 2.0 * (i + 0.5) / n
        r = math.sqrt(max(0.0, 1.0 - z * z))
        th = ga * i
        out.append(Vector((math.cos(th) * r, math.sin(th) * r, z)))
    return out


def bbox_of(objs):
    pts = []
    for ob in objs:
        mw = ob.matrix_world
        pts.extend([mw @ Vector(c) for c in ob.bound_box])
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
    return lo, hi


def world_verts(ob):
    mw = ob.matrix_world
    return [mw @ v.co for v in ob.data.vertices]


def tris_of(ob):
    return sum(len(p.vertices) - 2 for p in ob.data.polygons)


def area_of(ob):
    return sum(p.area for p in ob.data.polygons)


def join_objs(objs, name):
    for o in bpy.data.objects:
        o.select_set(False)
    objs = [o for o in objs if o.name in bpy.data.objects]
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    ob = bpy.context.view_layer.objects.active
    ob.name = name
    ob.data.name = name
    return ob


def split_islands(ob, want_attr=False, remove_src=True, t0=None, force_operator=False):
    """bmesh loose-part split. bpy.ops.mesh.separate(LOOSE) access-violates on
    some imported meshes (black-microwave-015), so pieces are built by hand.
    force_operator uses the C separator for the 500 k bakery working copy, where
    the per-island from_pydata path needs too much memory."""
    me = ob.data
    if want_attr and (force_operator or len(me.polygons) > 1500000):
        a = me.attributes.new("orig_face", 'INT', 'FACE')
        a.data.foreach_set("value", np.arange(len(me.polygons), dtype=np.int32))
        for o in bpy.data.objects:
            o.select_set(False)
        bpy.context.view_layer.objects.active = ob
        ob.select_set(True)
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.select_all(action='SELECT')
        bpy.ops.mesh.separate(type='LOOSE')
        bpy.ops.object.mode_set(mode='OBJECT')
        made = [o for o in bpy.context.selected_objects if o.type == 'MESH']
        log("SPLIT %d islands (operator path) t=%.1f" % (len(made), time.time() - t0))
        return made
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.faces.ensure_lookup_table()
    seen = set()
    groups = []
    for f in bm.faces:
        if f.index in seen:
            continue
        stack = [f]
        seen.add(f.index)
        grp = []
        while stack:
            cur = stack.pop()
            grp.append(cur.index)
            for e in cur.edges:
                for other in e.link_faces:
                    if other.index not in seen:
                        seen.add(other.index)
                        stack.append(other)
        groups.append(grp)
    bm.free()
    groups.sort(key=len, reverse=True)
    polys = me.polygons
    verts = me.vertices
    made = []
    for gi, grp in enumerate(groups):
        vmap = {}
        nv = []
        nf = []
        mats = []
        origs = []
        for fi in grp:
            p = polys[fi]
            idx = []
            for vi in p.vertices:
                if vi not in vmap:
                    vmap[vi] = len(nv)
                    nv.append(verts[vi].co.copy())
                idx.append(vmap[vi])
            nf.append(idx)
            mats.append(p.material_index)
            origs.append(fi)
        nm = bpy.data.meshes.new("piece_%d" % gi)
        nm.from_pydata(nv, [], nf)
        nm.update()
        for m in me.materials:
            nm.materials.append(m)
        for i, p in enumerate(nm.polygons):
            p.material_index = mats[i]
        if want_attr:
            a = nm.attributes.new("orig_face", 'INT', 'FACE')
            a.data.foreach_set("value", np.array(origs, dtype=np.int32))
        o = bpy.data.objects.new("piece_%d" % gi, nm)
        bpy.context.scene.collection.objects.link(o)
        made.append(o)
    if remove_src:
        bpy.data.objects.remove(ob, do_unlink=True)
    log("SPLIT %d islands t=%.1f" % (len(made), (time.time() - t0) if t0 else 0))
    return made


def duplicate_join(objs, name):
    dups = []
    for o in objs:
        d = o.copy()
        d.data = o.data.copy()
        d.name = o.name + "_cut"
        bpy.context.scene.collection.objects.link(d)
        dups.append(d)
    return join_objs(dups, name)


def separate_loose(ob):
    for o in bpy.data.objects:
        o.select_set(False)
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    bpy.ops.object.mode_set(mode='EDIT')
    bpy.ops.mesh.select_all(action='SELECT')
    bpy.ops.mesh.separate(type='LOOSE')
    bpy.ops.object.mode_set(mode='OBJECT')
    return [o for o in bpy.context.selected_objects if o.type == 'MESH']


# --------------------------------------------------------------------------
# --------------------------------------------------------------------------
# Blender 5.1's FBX importer access-violates inside normals_calc_corners on this
# one mesh: 4/4 plain imports of automatic-coffee-machine-018 crashed within
# ~4 s, while 3/3 imports with use_custom_normals=False completed.  The flag
# changes shading normals only (geometry, UVs, material slots are unaffected),
# so the reduction and the ray gate are untouched.
NO_CUSTOM_NORMALS = {"automatic-coffee-machine-018"}


def import_fbx_safe(path, stem):
    if stem not in NO_CUSTOM_NORMALS:
        return pb_import.import_fbx(path)
    log("IMPORT use_custom_normals=False (Blender 5.1 normals crash workaround)")
    bpy.ops.import_scene.fbx(filepath=path, use_custom_normals=False)
    meshes = [ob for ob in bpy.data.objects if ob.type == 'MESH']
    if not meshes:
        raise RuntimeError("FBX contains no mesh objects: %s" % path)
    # The same mesh also access-violates in BM_mesh_bm_from_me (and would again
    # in split_islands) until the invalid loops/custom data are cleaned.
    changed = 0
    for ob in meshes:
        if ob.data.validate(verbose=False, clean_customdata=True):
            changed += 1
        ob.data.update()
    log("IMPORT validate cleaned %d/%d meshes" % (changed, len(meshes)))
    return meshes


def import_prop(row):
    relpath = row["relpath"]
    fbx = os.path.join(r"D:\Condran_Game_Assets\Models", relpath)
    pb_import.clear_scene()
    meshes = import_fbx_safe(fbx, row.get("stem", ""))
    log("IMPORT objects=%d tris=%d" % (len(meshes), sum(tri_count(o) for o in meshes)))
    try:
        irow = pb_import.inventory_row(relpath)
    except Exception as e:
        log("inventory_row failed: %s" % e)
        irow = row
    pb_import.relink_images(meshes, irow)
    helpers = pass_through._parse_helpers(row.get("helper_objects_detail") or "")
    # Helper empties are often the parents carrying the source's pose (the
    # fridge's open door, the condenser's facing). Deleting a parent without
    # preserving the child's world is what made the triage Source differ from
    # the pipeline high; freeze every mesh's world transform before the delete.
    for ob in meshes:
        mw = ob.matrix_world.copy()
        ob.parent = None
        ob.matrix_world = mw
    bpy.context.view_layer.update()
    removed, not_found = pass_through._remove_helpers(helpers)
    meshes = [o for o in bpy.data.objects if o.type == 'MESH']
    mats = []
    for ob in meshes:
        for slot in ob.material_slots:
            if slot.material is not None and slot.material not in mats:
                mats.append(slot.material)
    records = pass_through._classify(mats)
    fixes = pass_through._apply_fixes(mats, records, 0.2)
    pb_import.apply_scale(meshes, float(row["scale_factor"]))
    for ob in meshes:
        ob.data = ob.data.copy()
    pass_through._bake_world_to_mesh(meshes, 1.0)
    joined = pass_through._join(meshes, "Source")
    joined.data.name = "Source"
    lo, hi = pass_through._pivot_bottom_centre(joined)
    log("JOINED tris=%d size=%s helpers_removed=%d not_found=%s" % (
        tri_count(joined), [round(float(x), 5) for x in hi - lo], len(removed), not_found))
    return joined, records, {"import_helpers_removed": removed,
                             "import_helpers_not_found": not_found,
                             "material_fixes": fixes}


def glass_materials(records, row):
    want = int(row.get("glass") or 0) + int(row.get("translucent") or 0)
    scored = []
    for mat in bpy.data.materials:
        if records and mat.name not in records:
            continue
        rec = records.get(mat.name, {})
        p = pass_through._principled(mat)
        score = 0
        if rec.get("kind") == "glass":
            score += 5
        elif rec.get("kind") == "translucent":
            score += 4
        if p is not None:
            for key in ("Transmission Weight", "Transmission"):
                s = p.inputs.get(key)
                if s is not None and float(getattr(s, "default_value", 0.0)) > 0.05:
                    score += 4
        n = mat.name.lower()
        if any(k in n for k in ("glass", "transp", "clear", "acryl", "crystal", "water", "liquid")):
            score += 3
        if score > 0:
            scored.append((score, mat.name))
    scored.sort(reverse=True)
    if want > 0:
        chosen = set(n for s, n in scored[:want])
    else:
        chosen = set(n for s, n in scored if s >= 4)
    log("GLASS want=%d candidates=%s chosen=%s" % (want, scored[:8], sorted(chosen)))
    return chosen


# --------------------------------------------------------------------------
def ray_visibility(bvh, glass_faces, lo, hi):
    size = hi - lo
    center = (lo + hi) / 2.0
    maxdim = max(size)
    radius = maxdim * 2.0 + 0.001
    vis, dirbits = set(), {}
    rays = hits = 0
    corners = [Vector((lo.x if i & 1 else hi.x, lo.y if i & 2 else hi.y,
                       lo.z if i & 4 else hi.z)) for i in range(8)]
    t0 = time.time()
    for di, d in enumerate(fibonacci(DIRS)):
        up = Vector((0.0, 0.0, 1.0)) if abs(d.z) < 0.9 else Vector((0.0, 1.0, 0.0))
        u = d.cross(up).normalized()
        v = d.cross(u).normalized()
        base = center + d * radius
        pu = [(c - base).dot(u) for c in corners]
        pv = [(c - base).dot(v) for c in corners]
        u0, u1 = min(pu), max(pu)
        v0, v1 = min(pv), max(pv)
        su = (u1 - u0) * 0.04 + 1e-5
        sv = (v1 - v0) * 0.04 + 1e-5
        u0 -= su
        u1 += su
        v0 -= sv
        v1 += sv
        bit = 1 << di
        for gi in range(GRID):
            fu = u0 + (u1 - u0) * (gi + 0.5) / GRID
            for gj in range(GRID):
                fv = v0 + (v1 - v0) * (gj + 0.5) / GRID
                origin = base + u * fu + v * fv
                direction = -d
                t = 0.0
                hit = None
                for _ in range(4):
                    h = bvh.ray_cast(origin + direction * (t + 1e-6), direction,
                                     radius * 2.5)
                    if h is None or h[2] is None:
                        break
                    if h[2] in glass_faces:
                        t += h[3] + 1e-5
                        continue
                    hit = h
                    break
                rays += 1
                if hit is not None:
                    f = hit[2]
                    hits += 1
                    vis.add(f)
                    dirbits[f] = dirbits.get(f, 0) | bit
    log("RAYS %d hits=%d vis_faces=%d s=%.1f" % (rays, hits, len(vis), time.time() - t0))
    return vis, dirbits, rays, hits


def hull_bvh(ob, limit=60000):
    me = ob.data
    n = len(me.vertices)
    step = max(1, n // limit)
    bm = bmesh.new()
    for i in range(0, n, step):
        bm.verts.new(ob.matrix_world @ me.vertices[i].co)
    bm.verts.ensure_lookup_table()
    bmesh.ops.convex_hull(bm, input=bm.verts)
    hv, hf, idx = [], [], {}
    for f in bm.faces:
        face = []
        for v in f.verts:
            if v not in idx:
                idx[v] = len(hv)
                hv.append(v.co.copy())
            face.append(idx[v])
        hf.append(face)
    bm.free()
    return BVHTree.FromPolygons(hv, hf, all_triangles=False)


def outer_surface(src, vis):
    me = src.data
    vmap, verts, faces = {}, [], []
    for fi in sorted(vis):
        p = me.polygons[fi]
        idx = []
        for vi in p.vertices:
            if vi not in vmap:
                vmap[vi] = len(verts)
                verts.append(me.vertices[vi].co.copy())
            idx.append(vmap[vi])
        faces.append(idx)
    nm = bpy.data.meshes.new("SourceOuter")
    nm.from_pydata(verts, [], faces)
    nm.update()
    o = bpy.data.objects.new("SourceOuter", nm)
    bpy.context.scene.collection.objects.link(o)
    log("OUTER faces=%d tris=%d" % (len(faces), sum(len(f) - 2 for f in faces)))
    return o


# --------------------------------------------------------------------------
def piece_metrics(pieces, vis, dirbits, hbvh, glass_mats):
    rows = []
    vis_arr = np.zeros(max(1, (max(vis) + 1) if vis else 1), dtype=bool)
    for f in vis:
        vis_arr[f] = True
    for pi, ob in enumerate(pieces):
        me = ob.data
        n = len(me.polygons)
        attr = me.attributes.get("orig_face")
        orig = np.zeros(n, dtype=np.int64)
        if attr is not None:
            attr.data.foreach_get("value", orig)
        lt = np.empty(n, dtype=np.int64)
        me.polygons.foreach_get("loop_total", lt)
        tri = lt - 2
        area = np.empty(n, dtype=np.float64)
        me.polygons.foreach_get("area", area)
        vis_mask = np.zeros(n, dtype=bool)
        ok = orig < len(vis_arr)
        vis_mask[ok] = vis_arr[orig[ok]]
        vf = int(vis_mask.sum())
        vtris = int(tri[vis_mask].sum()) if vf else 0
        tris = int(tri.sum())
        ar = float(area.sum())
        bits = 0
        rel = np.nonzero(vis_mask)[0]
        for i in rel:
            bits |= dirbits.get(int(orig[i]), 0)
        dfrac = bin(bits).count("1") / float(DIRS)
        centers = np.empty(n * 3, dtype=np.float64)
        me.polygons.foreach_get("center", centers)
        centers = centers.reshape(n, 3)
        sel = centers[rel] if vf else centers[::max(1, n // 300)]
        step = max(1, len(sel) // 300)
        ds = []
        for c in sel[::step]:
            h = hbvh.find_nearest(Vector(c))
            if h and h[0] is not None:
                ds.append((h[0] - Vector(c)).length * 1000.0)
        ds.sort()
        dmed = ds[len(ds) // 2] if ds else 999.0
        gcount = 0
        for p in me.polygons:
            mat = ob.material_slots[p.material_index].material if ob.material_slots else None
            if mat is not None and mat.name in glass_mats:
                gcount += 1
        glass = gcount >= max(1, n // 2)
        lo, hi = bbox_of([ob])
        drop = (dmed > DEPTH_LIMIT * 1000.0) or (dfrac < DIR_LIMIT) or \
               (vtris < VIS_LIMIT * max(1, tris)) or (ar < AREA_MIN)
        reasons = []
        if dmed > DEPTH_LIMIT * 1000.0:
            reasons.append("visible surface %.1f mm deep > 15" % dmed)
        if dfrac < DIR_LIMIT:
            reasons.append("seen from %.0f%% of dirs < 35%%" % (100 * dfrac))
        if vtris < VIS_LIMIT * max(1, tris):
            reasons.append("visible tris %.1f%% < 2%%" % (100.0 * vtris / max(1, tris)))
        if ar < AREA_MIN:
            reasons.append("tiny %.2f cm2" % (ar * 1e4))
        rows.append({
            "id": pi, "object": ob.name, "tris": tris, "faces": n,
            "area_cm2": round(ar * 1e4, 3),
            "visible_tris_frac": round(vtris / max(1, tris), 4),
            "dir_frac": round(dfrac, 4), "vis_depth_median_mm": round(dmed, 2),
            "glass": bool(glass),
            "bbox_min_m": [round(float(x), 5) for x in lo],
            "bbox_max_m": [round(float(x), 5) for x in hi],
            "bbox_size_mm": [round(1000.0 * (hi[i] - lo[i]), 2) for i in range(3)],
            "drop": bool(drop and not glass), "reasons": reasons,
        })
    return rows


# --------------------------------------------------------------------------
def setup_id_render(scene, px):
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.render.resolution_x = px
    scene.render.resolution_y = px
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    scene.render.film_transparent = True
    d = scene.display
    d.render_aa = 'OFF'
    sh = d.shading
    sh.light = 'FLAT'
    sh.color_type = 'OBJECT'
    sh.show_shadows = False
    sh.show_cavity = False
    sh.show_specular_highlight = False
    sh.show_xray = False
    sh.background_type = 'VIEWPORT'
    scene.view_settings.view_transform = 'Standard'
    scene.view_settings.look = 'None'
    scene.view_settings.exposure = 0.0
    scene.view_settings.gamma = 1.0


def id_colors(n):
    out = []
    for i in range(max(1, n)):
        out.append((LEVELS[i % 6], LEVELS[(i // 6) % 6], LEVELS[(i // 36) % 6], 1.0))
    return out


def cameras_for(lo, hi):
    center = (lo + hi) / 2.0
    size = hi - lo
    ortho = 1.18 * max(size)
    cams = []
    for yaw in (0, 90, 180, 270):
        a = math.radians(yaw)
        cams.append(("around%d" % yaw,
                     Vector((math.sin(a), -math.cos(a), 0.10)), ortho))
    cams.append(("q3q_a", Vector((1.0, -1.0, 0.85)), ortho))
    cams.append(("q3q_b", Vector((-1.0, 1.0, 0.85)), ortho))
    cams.append(("top", Vector((0.0, 0.0001, 1.0)), ortho))
    cams.append(("closeup", Vector((0.0, -1.0, 0.05)), ortho * 0.55))
    return center, cams


SHEET_VIEWS = [("front3q", Vector((1.0, -1.0, 0.55))),
               ("back", Vector((-0.30, 1.0, 0.45))),
               ("top", Vector((0.0, -0.0001, 1.0)))]


def sheet_views(lo, hi):
    center = (lo + hi) / 2.0
    ortho = 1.18 * max(hi - lo)
    return center, [(n, d, ortho) for n, d in SHEET_VIEWS]


def make_camera(scene, center, direction, ortho):
    cam_data = bpy.data.cameras.new("Cam")
    cam_data.type = 'ORTHO'
    cam_data.ortho_scale = ortho
    cam_data.clip_start = 0.01
    cam_data.clip_end = max(200.0, ortho * 20.0)
    cam = bpy.data.objects.new("Cam", cam_data)
    scene.collection.objects.link(cam)
    d = direction.normalized()
    cam.location = center + d * (max(ortho, 1.0) * 3.0)
    cam.rotation_euler = (center - cam.location).to_track_quat('-Z', 'Y').to_euler()
    scene.camera = cam
    return cam


def read_pixels(path):
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size
    arr = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(arr)
    bpy.data.images.remove(img)
    return arr.reshape(h, w, 4)


def decode_ids(rgba):
    # image.pixels comes back sRGB-encoded for this pass; bring it to linear
    rgb = rgba[:, :, :3].astype(np.float32)
    rgb = np.where(rgb <= 0.04045, rgb / 12.92,
                   np.power((rgb + 0.055) / 1.055, 2.4))
    lv = np.array(LEVELS, dtype=np.float32)
    li = np.abs(rgb[:, :, :, None] - lv[None, None, None, :])
    idx = np.argmin(li, axis=3)
    err = np.min(li, axis=3)
    ok = (rgba[:, :, 3] > 0.5) & (err.max(axis=2) < 0.02)
    ids = idx[:, :, 0] + 6 * idx[:, :, 1] + 36 * idx[:, :, 2]
    return ids, ok


def id_pass(scene, pieces, colors, center, cams, outdir, tag):
    for ob in bpy.data.objects:
        ob.hide_render = True
    for ob, col in zip(pieces, colors):
        ob.hide_render = bool(ob.get("glass", False))
        ob.color = col
        ob.data.materials.clear()
        m = bpy.data.materials.new("ID_%s" % ob.name)
        m.diffuse_color = col
        ob.data.materials.append(m)
    res = {}
    for name, direction, ortho in cams:
        cam = make_camera(scene, center, direction, ortho)
        path = os.path.join(outdir, "id-%s-%s.png" % (tag, name))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        rgba = read_pixels(path)
        ids, ok = decode_ids(rgba)
        counts = {}
        for i, ob in enumerate(pieces):
            if ob.hide_render:
                continue
            counts[ob.name] = int((ids == i)[ok].sum()) if ok.any() else 0
        res[name] = {"counts": counts, "pixels": int(ok.sum()),
                      "mask": (rgba[:, :, 3] > 0.5)}
        bpy.data.objects.remove(cam, do_unlink=True)
        log("ID %s %s pixels=%d" % (tag, name, res[name]["pixels"]))
    return res


def alpha_views(scene, objects, center, cams, outdir, tag, px):
    """Silhouette pass: flat white, transparent film, one mask per camera."""
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.render.resolution_x = px
    scene.render.resolution_y = px
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    scene.render.film_transparent = True
    d = scene.display
    d.render_aa = 'OFF'
    sh = d.shading
    sh.light = 'FLAT'
    sh.color_type = 'MATERIAL'
    sh.show_shadows = False
    sh.show_cavity = False
    sh.show_specular_highlight = False
    sh.show_xray = False
    scene.view_settings.view_transform = 'Standard'
    m = mat_simple("AlphaWhite", (1.0, 1.0, 1.0, 1.0))
    for o in bpy.data.objects:
        if o.type == 'MESH':
            o.hide_render = o not in objects
            if o in objects:
                o.data.materials.clear()
                o.data.materials.append(m)
    out = {}
    for name, direction, ortho in cams:
        cam = make_camera(scene, center, direction, ortho)
        path = os.path.join(outdir, "alpha-%s-%s.png" % (tag, name))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        rgba = read_pixels(path)
        out[name] = rgba[:, :, 3] > 0.5
        bpy.data.objects.remove(cam, do_unlink=True)
    return out

# --------------------------------------------------------------------------
def find_rim_loops(bm, axis, clo, chi, cell_area, opening_plane):
    bm.edges.ensure_lookup_table()
    cand = set()
    for e in bm.edges:
        if len(e.link_faces) != 2:
            continue
        f1, f2 = e.link_faces
        if f1.normal.dot(f2.normal) > 0.3:
            continue
        outer = max(abs(f1.normal.dot(axis)), abs(f2.normal.dot(axis)))
        if outer < 0.55:
            continue
        p0, p1 = e.verts[0].co, e.verts[1].co
        if not all(clo[i] - 0.007 <= p0[i] <= chi[i] + 0.007 for i in range(3)):
            continue
        if not all(clo[i] - 0.007 <= p1[i] <= chi[i] + 0.007 for i in range(3)):
            continue
        cand.add(e)
    seen = set()
    loops = []
    for e in cand:
        if e.index in seen:
            continue
        stack = [e]
        seen.add(e.index)
        grp = []
        while stack:
            cur = stack.pop()
            grp.append(cur)
            for v in cur.verts:
                for e2 in v.link_edges:
                    if e2 in cand and e2.index not in seen:
                        seen.add(e2.index)
                        stack.append(e2)
        loops.append(grp)
    good = []
    ax = max(range(3), key=lambda i: abs(axis[i]))
    ia, ib = [i for i in range(3) if i != ax]
    for grp in loops:
        if len(grp) < 6:
            continue
        deg = {}
        for e in grp:
            for v in e.verts:
                deg[v] = deg.get(v, 0) + 1
        if any(d != 2 for d in deg.values()):
            continue
        vs = [v.co.copy() for e in grp for v in e.verts]
        cen = Vector((sum(p[i] for p in vs) / len(vs) for i in range(3)))
        area = 0.0
        for e in grp:
            a = e.verts[0].co - cen
            b = e.verts[1].co - cen
            area += 0.5 * (a[ia] * b[ib] - b[ia] * a[ib])
        area = abs(area)
        if area < cell_area * 0.25 or area > cell_area * 4.0:
            continue
        depth = (cen[ax] - opening_plane) * (-1.0 if axis[ax] > 0 else 1.0)
        good.append({"edges": grp, "area": area, "depth": depth, "center": cen})
    good.sort(key=lambda g: g["depth"])
    return good


def add_quad(bm, pts, want):
    vs = [bm.verts.new(p) for p in pts]
    try:
        f = bm.faces.new(vs)
    except ValueError:
        return None
    if f.normal.dot(want) < 0.0:
        f.normal_flip()
    return f


def add_face_v(bm, verts, want):
    try:
        f = bm.faces.new(verts)
    except ValueError:
        return None
    if f.normal.dot(want) < 0.0:
        f.normal_flip()
    return f


def cap_box(bm, d, ax, ia, ib, clo, chi, rim_coord):
    """Welded box cap: a 17.5 mm recess whose top ring snaps onto the rim verts."""
    from mathutils.kdtree import KDTree
    kd = KDTree(len(bm.verts))
    nv = 0
    bm.verts.ensure_lookup_table()
    vlist = []
    for v in bm.verts:
        kd.insert(v.co, nv)
        vlist.append(v)
        nv += 1
    kd.balance()
    a0, a1 = clo[ia] - 0.0004, chi[ia] + 0.0004
    b0, b1 = clo[ib] - 0.0004, chi[ib] + 0.0004
    out = 1.0 if d[ax] < 0 else -1.0
    top = rim_coord + 0.0004 * out
    bot = rim_coord - CAP_DEPTH * out

    def P(a, b, c):
        v = Vector((0.0, 0.0, 0.0))
        v[ia] = a
        v[ib] = b
        v[ax] = c
        return v

    vt = [bm.verts.new(P(a0, b0, top)), bm.verts.new(P(a1, b0, top)),
          bm.verts.new(P(a1, b1, top)), bm.verts.new(P(a0, b1, top))]
    vb = [bm.verts.new(P(a0, b0, bot)), bm.verts.new(P(a1, b0, bot)),
          bm.verts.new(P(a1, b1, bot)), bm.verts.new(P(a0, b1, bot))]
    ei = Vector((0.0, 0.0, 0.0))
    ei[ia] = 1.0
    ej = Vector((0.0, 0.0, 0.0))
    ej[ib] = 1.0
    add_face_v(bm, [vt[0], vt[1], vb[1], vb[0]], ei)
    add_face_v(bm, [vt[2], vt[3], vb[3], vb[2]], -ei)
    add_face_v(bm, [vt[1], vt[2], vb[2], vb[1]], ej)
    add_face_v(bm, [vt[3], vt[0], vb[0], vb[3]], -ej)
    add_face_v(bm, [vb[0], vb[1], vb[2], vb[3]], -d)
    pairs = []
    welded = 0
    for v in vt:
        co, idx, dist = kd.find(v.co)
        if co is not None and dist < 0.004:
            v.co = co.copy()
            other = vlist[idx]
            pairs.extend([v, other])
            welded += 1
    if pairs:
        bmesh.ops.remove_doubles(bm, verts=list(set(pairs)), dist=1e-6)
    return {"verts": 8, "welded_top_verts": welded,
            "extrude_mm": round(1000.0 * CAP_DEPTH, 2),
            "rim_coord": round(rim_coord, 5)}


def detect_recesses(ob, hbvh):
    """Seed deep cells against the hull, then measure the rim from the ring around
    each cluster (a local window fails on openings wider than the window)."""
    lo, hi = bbox_of([ob])
    maxdim = max(hi - lo)
    step = max(0.0015, maxdim / 400.0)
    axis_dirs = [Vector((1, 0, 0)), Vector((-1, 0, 0)), Vector((0, 1, 0)),
                 Vector((0, -1, 0)), Vector((0, 0, 1)), Vector((0, 0, -1))]
    bvh = BVHTree.FromObject(ob, bpy.context.evaluated_depsgraph_get())
    report = []
    for d in axis_dirs:
        ax = max(range(3), key=lambda i: abs(d[i]))
        ia, ib = [i for i in range(3) if i != ax]
        exta, extb = (hi[ia] - lo[ia]), (hi[ib] - lo[ib])
        if exta <= 0 or extb <= 0:
            continue
        silhouette = exta * extb
        na, nb = int(exta / step) + 1, int(extb / step) + 1
        start = lo - d * 0.05
        deep, shallow = {}, {}
        for i in range(na):
            a = lo[ia] + (i + 0.5) * step
            for j in range(nb):
                b = lo[ib] + (j + 0.5) * step
                org = Vector((0.0, 0.0, 0.0))
                org[ia] = a
                org[ib] = b
                org[ax] = start[ax]
                h = bvh.ray_cast(org, d, maxdim * 3.0)
                if h is None or h[2] is None:
                    continue
                hh = hbvh.ray_cast(org, d, maxdim * 3.0)
                if hh is None or hh[0] is None:
                    continue
                if (h[3] - hh[3]) > 0.006:
                    deep[(i, j)] = (h[3], h[0].copy())
                else:
                    shallow[(i, j)] = h[0].copy()
        if not deep:
            continue
        seen = set()
        for c0 in list(deep):
            if c0 in seen:
                continue
            stack = [c0]
            seen.add(c0)
            grp = []
            while stack:
                cur = stack.pop()
                grp.append(cur)
                for di in (-1, 0, 1):
                    for dj in (-1, 0, 1):
                        n = (cur[0] + di, cur[1] + dj)
                        if n in deep and n not in seen:
                            seen.add(n)
                            stack.append(n)
            area = len(grp) * step * step
            if area < 1.0e-4:
                continue
            ring = []
            rs = set()
            for c in grp:
                for di in range(-2, 3):
                    for dj in range(-2, 3):
                        rs.add((c[0] + di, c[1] + dj))
            for c in rs:
                if c in shallow:
                    ring.append(shallow[c][ax])
            if not ring:
                continue
            ring.sort()
            rim_coord = ring[len(ring) // 2]
            depths = [(rim_coord - coord_v) * d[ax] for _, coord_v in
                      [(k, deep[k][0]) for k in grp]]
            # hit distance grows along d; convert to a positive depth below the rim
            depths = [abs(rim_coord - deep[k][1][ax]) for k in grp]
            pts = [deep[k][1] for k in grp]
            clo = Vector((min(p[0] for p in pts), min(p[1] for p in pts),
                          min(p[2] for p in pts)))
            chi = Vector((max(p[0] for p in pts), max(p[1] for p in pts),
                          max(p[2] for p in pts)))
            entry = {"axis": [int(x) for x in d], "area_cm2": round(area * 1e4, 2),
                     "silhouette_cm2": round(silhouette * 1e4, 2),
                     "area_frac": round(area / silhouette, 3),
                     "max_depth_mm": round(1000.0 * max(depths), 1),
                     "rim_coord": round(rim_coord, 5),
                     "ring_cells": len(ring),
                     "bbox": [[round(float(x), 5) for x in clo],
                              [round(float(x), 5) for x in chi]],
                     "recess": bool(area < 0.30 * silhouette and max(depths) > 0.020)}
            report.append(entry)
            log("RECESS axis=%s area=%.2fcm2 frac=%.3f depth=%.1f rim=%.4f ring=%d recess=%s"
                % (entry["axis"], entry["area_cm2"], entry["area_frac"],
                   entry["max_depth_mm"], rim_coord, len(ring), entry["recess"]))
    return report

def cap_recesses(cut, recesses, kept_objs):
    """Carve each recess column in the cut and drop a welded 17.5 mm cap in it."""
    bm = bmesh.new()
    bm.from_mesh(cut.data)
    bm.faces.ensure_lookup_table()
    out = []
    for r in recesses:
        if not r.get("recess"):
            out.append(r)
            continue
        d = Vector(r["axis"])
        ax = max(range(3), key=lambda i: abs(d[i]))
        ia, ib = [i for i in range(3) if i != ax]
        clo = Vector(r["bbox"][0])
        chi = Vector(r["bbox"][1])
        inside = None
        for kp in kept_objs:
            if kp is cut:
                continue
            klo, khi = bbox_of([kp])
            kc = (klo + khi) / 2.0
            if all(clo[i] - 0.002 <= kc[i] <= chi[i] + 0.002 for i in (ia, ib)):
                inside = kp.name
                break
        if inside:
            r["veto"] = inside
            out.append(r)
            continue
        rim = r["rim_coord"]
        doomed = []
        for f in bm.faces:
            c = f.calc_center_median()
            if all(clo[i] - 0.0005 <= c[i] <= chi[i] + 0.0005 for i in (ia, ib)):
                if (c[ax] - rim) * d[ax] > 0.004:
                    doomed.append(f)
        if doomed:
            bmesh.ops.delete(bm, geom=doomed, context='FACES')
        r["carved_faces"] = len(doomed)
        r["cap"] = cap_box(bm, d, ax, ia, ib, clo, chi, rim)
        log("CAP axis=%s area=%.2f carved=%d welded=%d" % (
            r["axis"], r["area_cm2"], len(doomed), r["cap"]["welded_top_verts"]))
        out.append(r)
    bm.to_mesh(cut.data)
    bm.free()
    cut.data.update()
    return out

def planar_collapse(ob, target):
    bpy.context.view_layer.objects.active = ob
    ob.select_set(True)
    m = ob.modifiers.new("Planar", 'DECIMATE')
    m.decimate_type = 'DISSOLVE'
    m.angle_limit = math.radians(PLANAR_DEG)
    m.use_dissolve_boundaries = False
    bpy.ops.object.modifier_apply(modifier=m.name)
    for tag in ("Tri", "Tri2"):
        m = ob.modifiers.new(tag, 'TRIANGULATE')
        m.quad_method = 'BEAUTY'
        m.ngon_method = 'BEAUTY'
        if tag == "Tri":
            now = max(1, tris_of(ob))
            ratio = min(1.0, float(target) / now)
            if ratio < 1.0:
                md = ob.modifiers.new("Dec", 'DECIMATE')
                md.decimate_type = 'COLLAPSE'
                md.ratio = ratio
                md.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=m.name)
        if tag == "Tri":
            md = ob.modifiers.get("Dec")
            if md is not None:
                bpy.ops.object.modifier_apply(modifier=md.name)
    return tris_of(ob)


def reduce_mesh(ob, target, floor, name):
    units = split_islands(ob, want_attr=False, remove_src=True)
    units = [o for o in units if o.type == 'MESH' and len(o.data.polygons)]
    areas = [max(1e-9, area_of(o)) for o in units]
    total = sum(areas)
    alloc = [max(floor, int(round(target * a / total))) for a in areas]
    s = sum(alloc)
    if s > target:
        excess = s - target
        free = [i for i in range(len(alloc)) if alloc[i] > floor + 1]
        pool = sum(alloc[i] - floor for i in free)
        for i in free:
            alloc[i] = max(floor, alloc[i] - int(round(excess * (alloc[i] - floor) / max(1, pool))))
    alloc = [min(a, tris_of(o)) for a, o in zip(alloc, units)]
    per = []
    for o, a in zip(units, alloc):
        before = tris_of(o)
        real = planar_collapse(o, a)
        per.append({"object": o.name, "tris_before": before, "alloc": a, "tris": real})
    joined = join_objs(units, name)
    log("REDUCE %s units=%d alloc=%d real=%d" % (name, len(units), sum(alloc), tris_of(joined)))
    return joined, per


# --------------------------------------------------------------------------
def measure(ob, outer_bvh, outer_pts, src_size):
    mw = ob.matrix_world
    verts = [mw @ v.co for v in ob.data.vertices]
    polys = [list(p.vertices) for p in ob.data.polygons]
    bvh = BVHTree.FromPolygons(verts, polys, all_triangles=False)
    me = ob.data
    me.calc_loop_triangles()
    step = max(1, len(me.loop_triangles) // 25000)
    cen = []
    for i, lt in enumerate(me.loop_triangles):
        if i % step:
            continue
        a, b, c = (mw @ me.vertices[vi].co for vi in lt.vertices)
        cen.append((a + b + c) / 3.0)
    rpts = verts + cen
    if len(rpts) > 40000:
        rpts = rpts[::max(1, len(rpts) // 40000)]
    r2s, s2r = [], []
    for p in rpts:
        h = outer_bvh.find_nearest(p)
        if h and h[0] is not None:
            r2s.append((h[0] - p).length)
    for p in outer_pts:
        h = bvh.find_nearest(p)
        if h and h[0] is not None:
            s2r.append((h[0] - p).length)
    lo = [min(v[i] for v in verts) for i in range(3)]
    hi = [max(v[i] for v in verts) for i in range(3)]
    size = [hi[i] - lo[i] for i in range(3)]
    pct = [100.0 * (size[i] - src_size[i]) / src_size[i] for i in range(3)]

    def st(ds):
        if not ds:
            return {"n": 0}
        ds.sort()
        n = len(ds)
        return {"n": n, "mean_mm": round(1000.0 * sum(ds) / n, 3),
                "p95_mm": round(1000.0 * ds[int(0.95 * (n - 1))], 3),
                "max_mm": round(1000.0 * ds[-1], 3)}

    bm = bmesh.new()
    bm.from_mesh(me)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    nonman = sum(1 for e in bm.edges if len(e.link_faces) != 2)
    bm.free()
    mins = []
    for lt in me.loop_triangles:
        p = [mw @ me.vertices[vi].co for vi in lt.vertices]
        ang = []
        for i in range(3):
            a = p[i] - p[(i + 1) % 3]
            b = p[i] - p[(i + 2) % 3]
            ang.append(0.0 if a.length < 1e-12 or b.length < 1e-12
                       else math.degrees(a.angle(b)))
        mins.append(min(ang))
    mins.sort()
    n = len(mins)
    return {
        "tris": sum(len(p) - 2 for p in polys), "polys": len(polys),
        "bbox_size_m": [round(x, 6) for x in size],
        "bbox_pct": [round(x, 3) for x in pct],
        "source_to_variant": st(s2r), "variant_to_source": st(r2s),
        "boundary_edges": boundary, "non_manifold_edges": nonman,
        "slivers_under_5deg": sum(1 for m in mins if m < 5.0),
        "min_angle_median_deg": round(mins[n // 2], 2) if n else None,
        "min_angle_p05_deg": round(mins[int(0.05 * (n - 1))], 2) if n else None,
    }


# --------------------------------------------------------------------------
def wire_object(ob):
    me = ob.data
    cu = bpy.data.curves.new("Wire", 'CURVE')
    cu.dimensions = '3D'
    cu.resolution_u = 1
    cu.bevel_depth = WIRE_R
    cu.bevel_resolution = 0
    cu.fill_mode = 'FULL'
    n = 0
    for e in me.edges:
        a = me.vertices[e.vertices[0]].co
        b = me.vertices[e.vertices[1]].co
        if (a - b).length < 1e-7:
            continue
        sp = cu.splines.new('POLY')
        sp.points.add(1)
        sp.points[0].co = (a.x, a.y, a.z, 1.0)
        sp.points[1].co = (b.x, b.y, b.z, 1.0)
        n += 1
    wob = bpy.data.objects.new("Wire", cu)
    bpy.context.scene.collection.objects.link(wob)
    wob.data.materials.append(mat_simple("WireMat", (0.01, 0.01, 0.012, 1.0)))
    return wob, n


def mat_simple(name, rgba):
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
        m.use_nodes = False
    m.diffuse_color = rgba
    return m


def setup_shaded(scene, px, ghost=False):
    scene.render.engine = 'BLENDER_WORKBENCH'
    scene.render.resolution_x = px
    scene.render.resolution_y = px
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    scene.render.image_settings.color_mode = 'RGBA'
    scene.render.film_transparent = True
    d = scene.display
    d.render_aa = '8'
    sh = d.shading
    sh.light = 'STUDIO'
    sh.color_type = 'MATERIAL'
    sh.show_shadows = True
    sh.shadow_intensity = 0.3
    sh.show_cavity = True
    sh.cavity_type = 'BOTH'
    sh.show_specular_highlight = True
    sh.show_xray = ghost
    sh.xray_alpha = 0.22
    sh.background_type = 'VIEWPORT'
    sh.background_color = (0.9, 0.91, 0.92)
    scene.view_settings.view_transform = 'Standard'


def render_views(scene, objects, center, views, outdir, tag, px, wire, ghost=False):
    setup_shaded(scene, px, ghost)
    for o in bpy.data.objects:
        if o.type == 'MESH':
            o.hide_render = o not in objects
    out = []
    wob = None
    if wire:
        parts = [o for o in objects if o.type == 'MESH']
        if parts:
            wob, ne = wire_object(parts[0])
            if ne == 0:
                bpy.data.objects.remove(wob, do_unlink=True)
                wob = None
    for name, direction, ortho in views:
        cam = make_camera(scene, center, direction, ortho)
        if wob is not None:
            wob.location = direction.normalized() * 0.0004
        path = os.path.join(outdir, "%s-%s.png" % (tag, name))
        scene.render.filepath = path
        bpy.ops.render.render(write_still=True)
        out.append(path)
        bpy.data.objects.remove(cam, do_unlink=True)
    if wob is not None:
        bpy.data.objects.remove(wob, do_unlink=True)
    return out


# --------------------------------------------------------------------------
def main():
    argv = sys.argv
    a = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--stem", required=True)
    p.add_argument("--views", type=int, default=ID_PX)
    p.add_argument("--sheet-px", type=int, default=760)
    p.add_argument("--skip-render", action="store_true")
    p.add_argument("--skip-uncut", action="store_true")
    p.add_argument("--caps", action="store_true")
    p.add_argument("--no-source-save", action="store_true")
    p.add_argument("--no-copy", action="store_true")
    args = p.parse_args(a)

    t_start = time.time()
    stem = args.stem
    row = catalogue()[stem]
    outdir = os.path.join(BASE, stem)
    rens = os.path.join(outdir, "renders")
    os.makedirs(rens, exist_ok=True)
    target = int(row["target_tris_max"])
    result = {"stem": stem, "relpath": row["relpath"], "target_tris_max": target,
              "accept_tris": int(round(target * 1.3)), "steps": {}}

    t = time.time()
    src, records, imp = import_prop(row)
    result["steps"]["import_s"] = round(time.time() - t, 2)
    result.update(imp)
    src_tris = tris_of(src)
    lo, hi = bbox_of([src])
    size = hi - lo
    result["source"] = {"tris": src_tris,
                        "bbox_size_m": [round(float(x), 6) for x in size],
                        "objects": len([o for o in bpy.data.objects if o.type == 'MESH'])}
    log("SOURCE %s tris=%d size=%s" % (stem, src_tris, [round(float(x), 5) for x in size]))

    glass_mats = glass_materials(records, row)
    with open(os.path.join(outdir, "glass.json"), "w", encoding="utf-8") as f:
        json.dump(sorted(glass_mats), f, indent=2)

    t = time.time()
    me = src.data
    nfaces = len(me.polygons)
    glass_idx = set(i for i, slot in enumerate(src.material_slots)
                    if slot.material is not None and slot.material.name in glass_mats)
    glass_faces = set()
    if glass_idx:
        mi = np.empty(nfaces, dtype=np.int32)
        me.polygons.foreach_get("material_index", mi)
        glass_faces = set(int(x) for x in np.nonzero(np.isin(mi, list(glass_idx)))[0])
    hb = hull_bvh(src)
    bvh = BVHTree.FromObject(src, bpy.context.evaluated_depsgraph_get())
    vis, dirbits, rays, hits = ray_visibility(bvh, glass_faces, lo, hi)
    outer = outer_surface(src, vis)
    recesses = detect_recesses(src, hb) if args.caps else []
    result["recesses"] = recesses
    result["steps"]["visibility_s"] = round(time.time() - t, 2)
    result["rays"] = {"dirs": DIRS, "grid": GRID, "rays": rays, "hits": hits,
                      "glass_faces": len(glass_faces), "glass_materials": sorted(glass_mats)}
    bpy.context.preferences.filepaths.file_preview_type = 'NONE'
    src_copy = None
    if args.no_source_save:
        if not args.no_copy:
            src_copy = src.copy()
            src_copy.data = src.data.copy()
            src_copy.name = "SourceCopy"
            bpy.context.scene.collection.objects.link(src_copy)
            src_copy.hide_render = True
        log("SKIP source.blend save (SourceCopy in memory=%s)" % (src_copy is not None))
    else:
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, "source.blend"))

    t = time.time()
    attr = me.attributes.new("orig_face", 'INT', 'FACE')
    attr.data.foreach_set("value", np.arange(nfaces, dtype=np.int32))
    pieces = split_islands(src, want_attr=True, remove_src=True, t0=t)
    for ob in pieces:
        ob["glass"] = False
    result["steps"]["split_s"] = round(time.time() - t, 2)
    log("PIECES %d" % len(pieces))

    t = time.time()
    pm = piece_metrics(pieces, vis, dirbits, hb, glass_mats)
    result["steps"]["metrics_s"] = round(time.time() - t, 2)
    byname = {o.name: o for o in pieces}
    for r in pm:
        byname[r["object"]]["glass"] = r["glass"]
    kept = [r for r in pm if not r["drop"]]
    dropped = [r for r in pm if r["drop"]]
    log("CLASSIFY kept=%d (%d tris) dropped=%d (%d tris)" % (
        len(kept), sum(r["tris"] for r in kept), len(dropped),
        sum(r["tris"] for r in dropped)))

    center8, cams8 = cameras_for(lo, hi)
    scene = bpy.context.scene
    scenter, sviews = sheet_views(lo, hi)

    # --- ghost render (all pieces, dropped in red) before any join
    if not args.skip_render:
        t = time.time()
        keptnames = set(r["object"] for r in kept)
        grey = mat_simple("GhostGrey", (0.55, 0.56, 0.58, 1.0))
        red = mat_simple("GhostRed", (0.75, 0.06, 0.06, 1.0))
        for ob in pieces:
            ob.hide_render = False
            ob.data.materials.clear()
            ob.data.materials.append(grey if ob.name in keptnames else red)
        render_views(scene, pieces, scenter, sviews, rens, "dropped",
                     args.sheet_px, wire=False, ghost=True)
        result["steps"]["ghost_render_s"] = round(time.time() - t, 2)

    # --- cut + caps (duplicates, so the originals stay for the safeguard pass)
    t = time.time()
    keep_objs = [byname[r["object"]] for r in kept]
    drop_objs = [byname[r["object"]] for r in dropped]
    cut = duplicate_join(keep_objs, "Cut")
    caps = cap_recesses(cut, recesses, keep_objs)
    result["caps"] = caps
    bpy.context.preferences.filepaths.file_preview_type = 'NONE'
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, "cut.blend"))
    result["steps"]["cut_cap_s"] = round(time.time() - t, 2)
    log("CUT tris=%d caps=%d" % (tris_of(cut), sum(1 for c in caps if c.get("cap"))))

    # --- whole-prop accept gate: silhouette lost between the full source and the cut
    if not args.skip_render:
        t = time.time()
        colors = id_colors(len(pieces))
        setup_id_render(scene, args.views)
        src_ids = id_pass(scene, pieces, colors, center8, cams8, rens, "src")
        cut_masks = alpha_views(scene, [cut], center8, cams8, rens, "cut", args.views)
        dropped_all = list(dropped)
        view_info = {}
        for name, _, _ in cams8:
            sm = src_ids[name]["mask"]
            cm = cut_masks[name]
            prop = max(1, int(sm.sum()))
            lost = int((sm & ~cm).sum())
            idchg = sum(src_ids[name]["counts"].get(r["object"], 0) for r in dropped_all)
            view_info[name] = {"prop_px": prop, "lost_px": lost,
                               "lost_pct": round(100.0 * lost / prop, 3),
                               "id_change_pct": round(100.0 * idchg / prop, 3)}
        worst = max(v["lost_pct"] for v in view_info.values())
        gate = {"meter": "silhouette lost (alpha), all views",
                "limit_pct": 0.3, "worst_pct": round(worst, 3),
                "views": view_info, "decision": None, "restored": [],
                "restored_tris": 0, "dropped_tris": sum(r["tris"] for r in dropped_all),
                "id_change_pct": round(max(v["id_change_pct"] for v in view_info.values()), 3)}
        restored = []
        if worst <= 0.3:
            gate["decision"] = "accepted"
            # secondary: restore any single piece that owns >0.5% of a view, largest first
            order = sorted(dropped_all, key=lambda r: -max(
                src_ids[n]["counts"].get(r["object"], 0) / float(max(1, src_ids[n]["pixels"]))
                for n, _, _ in cams8))
            for r in order:
                share = max(src_ids[n]["counts"].get(r["object"], 0) /
                            float(max(1, src_ids[n]["pixels"])) for n, _, _ in cams8)
                if share > 0.005:
                    restored.append(r)
            if restored:
                gate["decision"] = "partial"
        else:
            gate["decision"] = "rejected"
            restored = list(dropped_all)
            gate["restored_tris"] = sum(r["tris"] for r in restored)
        for r in restored:
            r["drop"] = False
            r["restored"] = True
            r["reasons"].append("RESTORED by whole-prop gate (%s)" % gate["decision"])
        if gate["decision"] == "rejected":
            for r in dropped_all:
                r["drop"] = False
                r["restored"] = True
        gate["restored"] = [r["object"] for r in restored]
        if gate["decision"] != "rejected":
            gate["restored_tris"] = sum(r["tris"] for r in restored)
        result["gate"] = gate
        result["restored"] = gate["restored"]
        result["pixel_diff_pct"] = {n: v["id_change_pct"] for n, v in view_info.items()}
        log("GATE %s silhouette_lost=%.3f%% id_change=%.3f%% restored=%d (%.0f tris)" % (
            gate["decision"], worst, gate["id_change_pct"], len(restored),
            gate["restored_tris"]))
        kept = [r for r in pm if not r["drop"]]
        dropped = [r for r in pm if r["drop"]]
        if gate["decision"] == "partial" and restored:
            cut = join_objs([cut] + [byname[r["object"]] for r in restored], "Cut")
        result["pieces"] = pm
        result["steps"]["gate_s"] = round(time.time() - t, 2)
    else:
        result["pieces"] = pm
        result["restored"] = []
        result["gate"] = {"decision": "accepted", "worst_pct": None, "note": "renders skipped"}
    # originals are no longer needed (the cut holds copies)
    for o in list(bpy.data.objects):
        if o.type == 'MESH' and o.name.startswith("Source") and o.name not in ("SourceOuter", "SourceCopy"):
            bpy.data.objects.remove(o, do_unlink=True)
    result["kept_pieces"] = len(kept)
    result["dropped_pieces"] = len(dropped)
    result["cut_tris"] = sum(r["tris"] for r in kept)
    result["dropped_tris"] = sum(r["tris"] for r in dropped)
    result["cut_tris_capped"] = tris_of(cut)
    # --- render cut (pre-reduction) + reduce
    scene = bpy.context.scene
    scenter, sviews = sheet_views(lo, hi)
    if not args.skip_render:
        t = time.time()
        cut_mat = mat_simple("CutGrey", (0.52, 0.54, 0.56, 1.0))
        cut.data.materials.clear()
        cut.data.materials.append(cut_mat)
        render_views(scene, [cut], scenter, sviews, rens, "cut", args.sheet_px,
                     wire=tris_of(cut) <= WIRE_LIMIT_TRIS)
        result["steps"]["cut_render_s"] = round(time.time() - t, 2)

    # --- cut reduction (skipped when the gate rejected the cut)
    gate_rejected = (result.get("gate") or {}).get("decision") == "rejected"
    if not gate_rejected:
        t = time.time()
        cut_floor = 8 if len(kept) <= 40 else max(4, int(0.35 * target / max(1, len(kept))))
        cut_red, cut_per = reduce_mesh(cut, target, cut_floor, "CutReduced")
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, "cut-reduced.blend"))
        result["cut_per_piece"] = cut_per
        result["steps"]["cut_reduce_s"] = round(time.time() - t, 2)
    else:
        cut_red = None
        log("GATE rejected the cut: cut reduction skipped, final = uncut")

    # --- measurements
    t = time.time()
    ov = world_verts(outer)
    opolys = [list(p.vertices) for p in outer.data.polygons]
    outer_bvh = BVHTree.FromPolygons(ov, opolys, all_triangles=False)
    outer_pts = list(ov)
    ocent = [sum((ov[vi] for vi in p), Vector()) / len(p) for p in opolys]
    outer_pts += ocent[::max(1, len(ocent) // 20000)]
    if cut_red is not None:
        result["cut_reduced"] = measure(cut_red, outer_bvh, outer_pts, size)
    result["outer_tris"] = sum(len(p) - 2 for p in opolys)
    result["steps"]["measure_cut_s"] = round(time.time() - t, 2)

    if not args.skip_render and cut_red is not None:
        t = time.time()
        cut_red.data.materials.clear()
        cut_red.data.materials.append(mat_simple("CutGrey", (0.52, 0.54, 0.56, 1.0)))
        render_views(scene, [cut_red], scenter, sviews, rens, "cut-reduced",
                     args.sheet_px, wire=True)
        result["steps"]["cut_red_render_s"] = round(time.time() - t, 2)

    # --- source sheet render (in-memory copy when the save was skipped)
    src2 = None
    if not args.skip_render:
        t = time.time()
        if src_copy is not None:
            src2 = src_copy
            src2.hide_render = False
        else:
            bpy.ops.wm.open_mainfile(filepath=os.path.join(outdir, "source.blend"))
            src2 = bpy.data.objects["Source"]
        src2.data.materials.clear()
        src2.data.materials.append(mat_simple("SrcGrey", (0.52, 0.54, 0.56, 1.0)))
        render_views(bpy.context.scene, [src2], scenter, sviews, rens, "source",
                     args.sheet_px, wire=False)
        result["steps"]["source_render_s"] = round(time.time() - t, 2)

    # --- uncut reduction
    if not args.skip_uncut:
        t = time.time()
        if src2 is None:
            bpy.ops.wm.open_mainfile(filepath=os.path.join(outdir, "source.blend"))
            src2 = bpy.data.objects["Source"]
        uncut, uncut_per = reduce_mesh(src2, target, 4, "UncutReduced")
        bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, "uncut-reduced.blend"))
        result["uncut_per_piece"] = uncut_per
        result["steps"]["uncut_reduce_s"] = round(time.time() - t, 2)
        t = time.time()
        lo2, hi2 = bbox_of([uncut])
        ob2 = BVHTree.FromPolygons(ov, opolys, all_triangles=False)
        opts = list(ov) + ocent[::40]
        result["uncut_reduced"] = measure(uncut, ob2, opts, size)
        result["steps"]["measure_uncut_s"] = round(time.time() - t, 2)
        result["final"] = "uncut" if gate_rejected else "cut"
        if not args.skip_render:
            t = time.time()
            sc, sv = sheet_views(lo2, hi2)
            uncut.data.materials.clear()
            uncut.data.materials.append(mat_simple("CutGrey", (0.52, 0.54, 0.56, 1.0)))
            render_views(bpy.context.scene, [uncut], sc, sv, rens, "uncut-reduced",
                         args.sheet_px, wire=True)
            result["steps"]["uncut_render_s"] = round(time.time() - t, 2)
    result["total_seconds"] = round(time.time() - t_start, 2)
    with open(os.path.join(outdir, "prop.json"), "w", encoding="utf-8") as f:
        json.dump(result, f, indent=2)
    log("DONE %s %.1fs cut=%s/%s uncut=%s" % (
        stem, time.time() - t_start,
        result.get("cut_reduced", {}).get("tris"),
        result.get("cut_tris_capped"),
        result.get("uncut_reduced", {}).get("tris")))


