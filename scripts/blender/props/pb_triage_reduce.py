"""Triage reduce strategy for the conversion pipeline (Phase B).

The triage method was developed and frozen in the shellcut10 trial
(`shellcut10/triage/scripts`, code-freeze-r3d).  This module runs that frozen
core as a pinned subprocess (a vendored copy of the two files, with only its
output root patched), then hands its `Final` low-poly to the normal 04-08
stages.  The trial core stays the single source of truth - no fork of the
reduce logic.  The pipeline owns the stage/status integration.

Cards: the triage card materials (`cardmat_*`) keep their baked alpha.  Each is
renamed to the source material of the region it replaces and its name is
returned in `cutout_names`, so 06_bake bakes that alpha through the existing
alpha atlas and `assign_atlas` alpha-clips the result - one atlas per prop, no
extra final material.
"""
import json
import math
import os
import re
import shutil
import subprocess
import time

import bpy
import bmesh
import numpy as np
from mathutils.bvhtree import BVHTree

import pb_import

PROPS = os.path.dirname(os.path.abspath(__file__))
TRIAGE_CORE = os.path.join(PROPS, "triage_core")
BLENDER = bpy.app.binary_path

# card paint state: the bridge records the card faces' old UVs + images on the
# low as mesh attributes; the 06 bake paints them into the single atlas.
CARD_STATE = {"images": [], "low": None}


def log(m):
    print("[triage] " + m, flush=True)


def _vendor(work):
    """Copy the vendored frozen triage core and point its output root at this
    work dir.  This is the only patch applied to the byte-identical core."""
    dst = os.path.join(work, "_triage_core")
    os.makedirs(dst, exist_ok=True)
    for name in ("sc_triage.py", "sc_common.py"):
        src = os.path.join(TRIAGE_CORE, name)
        if not os.path.isfile(src):
            raise RuntimeError("vendored triage core missing: %s" % src)
        shutil.copy2(src, os.path.join(dst, name))
    out_root = os.path.join(work, "_triage_out")
    os.makedirs(out_root, exist_ok=True)
    path = os.path.join(dst, "sc_triage.py")
    text = open(path, encoding="utf-8").read()
    old = 'TRI = os.path.join(BASE, "triage")'
    new = 'TRI = r"%s"' % out_root
    if old not in text:
        raise RuntimeError("triage core TRI line not found - frozen source changed")
    open(path, "w", encoding="utf-8").write(text.replace(old, new))
    return dst, out_root


def run_core(work, stem, single=False, weld_mm=0.0, timeout=1800):
    vendor, out_root = _vendor(work)
    cmd = [BLENDER, "--background", "--factory-startup", "--python",
           os.path.join(vendor, "sc_triage.py"), "--", "--stem", stem]
    if single:
        cmd += ["--single-part", "--weld-mm", str(weld_mm)]
    log("RUN %s" % " ".join(cmd))
    t0 = time.time()
    with open(os.path.join(work, "triage.log"), "wb") as lf:
        try:
            p = subprocess.run(cmd, stdout=lf, stderr=subprocess.STDOUT,
                               timeout=timeout)
            rc = p.returncode
        except subprocess.TimeoutExpired:
            rc = 124
    secs = round(time.time() - t0, 1)
    final = os.path.join(out_root, stem, "final.blend")
    insp = os.path.join(out_root, stem, "inspect.json")
    if rc != 0 or not os.path.isfile(final) or not os.path.isfile(insp):
        tail = ""
        try:
            tail = open(os.path.join(work, "triage.log"), encoding="utf-8",
                        errors="ignore").read()[-2000:]
        except Exception:
            pass
        raise RuntimeError("triage core failed rc=%s (%.1fs)\n%s" % (rc, secs, tail))
    info = json.load(open(insp, encoding="utf-8"))
    log("CORE %s tris=%s gate=%s (%.1fs)" % (
        stem, info.get("final_tris"),
        (info.get("gate") or {}).get("decision"), secs))
    return final, info, secs


def append_final(path):
    with bpy.data.libraries.load(path, link=False) as (df, dt):
        dt.objects = ["Final"]
    ob = dt.objects[0]
    if ob is None:
        raise RuntimeError("triage final has no Final object")
    if not ob.users_collection:
        bpy.context.scene.collection.objects.link(ob)
    ob.name = "TriageFinal"
    ob.data.name = "TriageFinal"
    log("APPEND %s tris=%d mats=%s" % (
        ob.name, sum(len(p.vertices) - 2 for p in ob.data.polygons),
        [s.material.name if s.material else None for s in ob.material_slots]))
    return ob


def split_glass(low, info=None, delta=None):
    """The triage already reduced the glass inside its budget (TriageGlass).
    Move those faces out of the low into the pipeline's glass object - never
    re-add the full source glass.  The collapse loses material indices on some
    parts, so the glass is also recovered from the triage's inspect rows and
    their bboxes."""
    slots = [i for i, s in enumerate(low.material_slots)
             if s.material is not None and s.material.name.startswith("TriageGlass")]
    bm = bmesh.new()
    bm.from_mesh(low.data)
    uvl_src = bm.loops.layers.uv.active
    gfaces = [f for f in bm.faces if (slots and f.material_index in slots)]
    if not gfaces and info:
        dob = delta or (0.0, 0.0, 0.0)
        boxes = []
        for p in info.get("parts", []):
            if not p.get("glass"):
                continue
            lo = [float(p["bbox_min"][i]) + dob[i] for i in range(3)]
            hi = [float(p["bbox_max"][i]) + dob[i] for i in range(3)]
            boxes.append((lo, hi))
        if boxes:
            tol = 0.001
            for f in bm.faces:
                c = low.matrix_world @ f.calc_center_median()
                for lo, hi in boxes:
                    if (lo[0] - tol <= c.x <= hi[0] + tol
                            and lo[1] - tol <= c.y <= hi[1] + tol
                            and lo[2] - tol <= c.z <= hi[2] + tol):
                        gfaces.append(f)
                        break
    if not gfaces:
        bm.free()
        log("GLASS none in the low")
        return None
    gbm = bmesh.new()
    uvl = gbm.loops.layers.uv.new("UVMap")
    for f in gfaces:
        nv = [gbm.verts.new(v.co.copy()) for v in f.verts]
        nf = gbm.faces.new(nv)
        nf.material_index = 0
        if uvl_src is not None:
            for li, loop in enumerate(f.loops):
                nf.loops[li][uvl].uv = loop[uvl_src].uv
    gme = bpy.data.meshes.new("TriageGlassMesh")
    gbm.to_mesh(gme)
    gbm.free()
    glass = bpy.data.objects.new("TriageGlass", gme)
    bpy.context.scene.collection.objects.link(glass)
    glass.matrix_world = low.matrix_world.copy()
    slot_mat = low.material_slots[slots[0]].material if slots else None
    if slot_mat is not None:
        gme.materials.append(slot_mat)
    bmesh.ops.delete(bm, geom=gfaces, context='FACES')
    bm.to_mesh(low.data)
    low.data.update()
    bm.free()
    log("GLASS split low=%d tris glass=%d tris" % (
        sum(len(p.vertices) - 2 for p in low.data.polygons),
        sum(len(p.vertices) - 2 for p in gme.polygons)))
    return glass


def capture_cards(low):
    """Remember each triage card's faces (centre), old UVs and baked image before
    the 05 unwrap removes the UV layer.  The 06 card paint samples them into the
    single atlas (colour + alpha).  Stored in module state, not as mesh
    attributes: the 03 cleanup rebuilds the mesh and drops custom attributes."""
    slots = [i for i, s in enumerate(low.material_slots)
             if s.material is not None and s.material.name.lower().startswith("cardmat")]
    if not slots:
        return 0
    uv = low.data.uv_layers.active
    if uv is None:
        log("CARD no UV layer - skipped")
        return 0
    images, id_by_slot = [], {}
    for si in slots:
        m = low.material_slots[si].material
        img = None
        if m.use_nodes and m.node_tree is not None:
            for n in m.node_tree.nodes:
                if n.type == 'TEX_IMAGE' and n.image is not None:
                    if img is None or "albedo" in n.image.name.lower():
                        img = n.image
        id_by_slot[si] = len(images)
        images.append(img.name if img is not None else None)
    CARD_STATE["images"] = images
    CARD_STATE["low"] = low.name
    CARD_STATE["zmin"] = min((low.matrix_world @ v.co).z for v in low.data.vertices) if low.data.vertices else 0.0
    faces = []
    for p in low.data.polygons:
        cid = id_by_slot.get(p.material_index, -1)
        if cid < 0:
            continue
        center = low.matrix_world @ p.center
        uvs = [tuple(uv.data[li].uv) for li in range(p.loop_start, p.loop_start + p.loop_total)]
        faces.append({"c": (center.x, center.y, center.z), "uv": uvs, "id": cid})
    CARD_STATE["faces"] = faces
    log("CARD capture %d cards, %d faces, images=%s" % (len(images), len(faces), images))
    return len(faces)


def budget_status(d):
    b = max(1, int(d.get("target") or 1))
    f = int(d.get("final_tris") or 0)
    ratio = f / float(b)
    gp = (d.get("gate") or {}).get("decision") == "pass"
    if ratio > 3.0:
        return "budget_unreachable"
    if gp:
        return "PASS" if ratio <= 1.3 else "PASS_stretch"
    return "REVIEW"


def remap_card_materials(low, bvh, bvh_mats):
    """Point the low's source-material slots at the pipeline's own source
    materials (the append duplicates them as name.001).  A triage card
    (`cardmat_*`) keeps its material + baked alpha and is returned so 06 adds it
    to the cutout alpha list.  repgrey (the repeat base) takes the material of
    the nearest source face."""
    src_names = set(n for n in bvh_mats if n)
    src_mats = {m.name: m for m in bpy.data.materials if m.name in src_names}
    card_names = []
    for si, slot in enumerate(low.material_slots):
        m = slot.material
        if m is None:
            continue
        base = re.sub(r"\.\d{3}$", "", m.name)
        if m.name.lower().startswith("cardmat"):
            card_names.append(m.name)
            continue
        if m.name in src_names:
            continue
        if base in src_mats:
            slot.material = src_mats[base]
            log("MATSLOT %s -> %s" % (m.name, base))
            continue
        poly = next((p for p in low.data.polygons if p.material_index == si), None)
        if poly is None:
            continue
        c = low.matrix_world @ poly.center
        h = bvh.find_nearest(c)
        if h is not None and h[2] is not None and h[2] < len(bvh_mats):
            name = bvh_mats[h[2]]
            if name in src_mats:
                slot.material = src_mats[name]
                log("MATSLOT %s -> %s (nearest %s)" % (
                    m.name, name, "%.1f mm" % (h[3] * 1000.0)))
    return sorted(set(card_names))


def align_to_source(low, box):
    """The triage import pivots the joined source at its bottom centre; the
    pipeline's high is still at the imported world position.  Translate the low
    so its bbox min matches the high's bbox min (the only difference is the
    pivot shift; no rotation/scale is applied)."""
    from mathutils import Vector
    pts = [low.matrix_world @ Vector(c) for c in low.bound_box]
    lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
    tgt = Vector(tuple(box["min"]))
    delta = tgt - lo
    if delta.length > 1e-5:
        mw = low.matrix_world.copy()
        mw.translation = mw.translation + delta
        low.matrix_world = mw
        bpy.context.view_layer.update()
        log("ALIGN low by (%.1f, %.1f, %.1f) mm" % (
            delta.x * 1000, delta.y * 1000, delta.z * 1000))
    return delta


def assign_source_materials(low, bvh, bvh_mats):
    """The triage collapse loses the low's per-face material indices (all faces
    land on slot 0), which breaks the grouped bake.  Re-assign every low face
    from the nearest OPAQUE source triangle (the pipeline's low_sources, with the
    glass already separated), using the pipeline's own source material
    datablocks.  Cards keep their proxy geometry but take the source material of
    the surface they replace; a source cutout therefore bakes/clips through the
    round-4 alpha atlas."""
    names = []
    seen = set()
    for n in bvh_mats:
        if n and n not in seen:
            seen.add(n)
            names.append(n)
    mats = [bpy.data.materials.get(n) for n in names]
    mats = [m for m in mats if m is not None]
    names = [m.name for m in mats]
    idx = {n: i for i, n in enumerate(names)}
    low.data.materials.clear()
    for m in mats:
        low.data.materials.append(m)
    for p in low.data.polygons:
        c = low.matrix_world @ p.center
        h = bvh.find_nearest(c)
        if h is None or h[2] is None or h[2] >= len(bvh_mats):
            continue
        n = bvh_mats[h[2]]
        if n in idx:
            p.material_index = idx[n]
    log("MATASSIGN faces=%d materials=%d" % (len(low.data.polygons), len(names)))


def paint_cards(low, atlas, size):
    """Sample each triage card's own baked colour+alpha into the single atlas at
    the card faces' pipeline UVs.  The card faces are matched by their stored
    centres (the 03 cleanup rebuilds the mesh and drops custom attributes)."""
    imgs = CARD_STATE.get("images") or []
    stored = CARD_STATE.get("faces") or []
    if not imgs or not stored or atlas is None:
        return 0
    uv = low.data.uv_layers.active
    if uv is None:
        log("CARD paint skipped (UV missing)")
        return 0
    znow = min((low.matrix_world @ v.co).z for v in low.data.vertices) if low.data.vertices else 0.0
    dz = znow - float(CARD_STATE.get("zmin") or 0.0)
    base = atlas["imgs"]["basecolor"][0]
    bp = np.empty(size * size * 4, dtype=np.float32)
    base.pixels.foreach_get(bp)
    bp = bp.reshape(size, size, 4)
    cards = {}
    for name in imgs:
        img = bpy.data.images.get(name) if name else None
        if img is None or img.size[0] == 0:
            cards[name] = None
            continue
        w, h = img.size
        px = np.empty(w * h * 4, dtype=np.float32)
        img.pixels.foreach_get(px)
        cards[name] = (w, h, px.reshape(h, w, 4))
    low.data.calc_loop_triangles()
    painted = 0
    for tri in low.data.loop_triangles:
        p = low.data.polygons[tri.polygon_index]
        c = low.matrix_world @ p.center
        best, bd = None, 1e9
        for ent in stored:
            sx, sy, sz = ent["c"]
            d = (c.x - sx) ** 2 + (c.y - sy) ** 2 + (c.z - (sz + dz)) ** 2
            if d < bd:
                bd, best = d, ent
        if best is None or bd > 0.003 ** 2:
            continue
        ent = cards.get(imgs[best["id"]])
        if ent is None:
            continue
        old = best["uv"]
        if len(old) != p.loop_total:
            continue
        w, h, cpx = ent
        nuv = [tuple(uv.data[li].uv) for li in tri.loops]
        ouv = [old[li - p.loop_start] for li in tri.loops]
        xs = [q[0] * size for q in nuv]
        ys = [q[1] * size for q in nuv]
        x0 = max(0, int(math.floor(min(xs))))
        x1 = min(size - 1, int(math.ceil(max(xs))))
        y0 = max(0, int(math.floor(min(ys))))
        y1 = min(size - 1, int(math.ceil(max(ys))))
        if x1 < x0 or y1 < y0:
            continue
        gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5,
                             np.arange(y0, y1 + 1) + 0.5)
        ax, ay = nuv[0][0] * size, nuv[0][1] * size
        bx, by = nuv[1][0] * size, nuv[1][1] * size
        cx, cy = nuv[2][0] * size, nuv[2][1] * size
        den = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if abs(den) < 1e-12:
            continue
        l1 = ((by - cy) * (gx - cx) + (cx - bx) * (gy - cy)) / den
        l2 = ((cy - ay) * (gx - cx) + (ax - cx) * (gy - cy)) / den
        l3 = 1.0 - l1 - l2
        mask = (l1 >= -1e-4) & (l2 >= -1e-4) & (l3 >= -1e-4)
        if not mask.any():
            continue
        ou = l1 * ouv[0][0] + l2 * ouv[1][0] + l3 * ouv[2][0]
        ov = l1 * ouv[0][1] + l2 * ouv[1][1] + l3 * ouv[2][1]
        xi = np.clip((ou * w).astype(np.int64) % max(1, w), 0, w - 1)
        yi = np.clip((ov * h).astype(np.int64) % max(1, h), 0, h - 1)
        rgb = cpx[yi[mask], xi[mask]]
        iy = (gy[mask] - 0.5).astype(np.int64)
        ix = (gx[mask] - 0.5).astype(np.int64)
        bp[iy, ix, :3] = rgb[:, :3]
        bp[iy, ix, 3] = rgb[:, 3]
        painted += int(mask.sum())
    base.pixels.foreach_set(bp.ravel())
    base.update()
    log("CARD paint %d texels, cards=%s" % (painted, imgs))
    return painted


def build(work, stem, source_tris, bvh, bvh_mats, opaque_box=None, full_box=None,
          glass_names=None):
    single = source_tris > 1500000
    final, info, secs = run_core(work, stem, single=single, weld_mm=2.0)
    low = append_final(final)
    delta = (0.0, 0.0, 0.0)
    if opaque_box is not None:
        delta = align_to_source(low, opaque_box)
    glass = split_glass(low, info, delta)
    cards = capture_cards(low)
    assign_source_materials(low, bvh, bvh_mats)
    card_names = []
    status = budget_status(info)
    gate = info.get("gate") or {}
    stretch = info.get("stretch") or {}
    low_tris = sum(len(p.vertices) - 2 for p in low.data.polygons)
    glass_tris = (sum(len(p.vertices) - 2 for p in glass.data.polygons)
                  if glass is not None else 0)
    tri = {
        "core": "scripts/blender/props/triage_core (frozen r3d, byte-identical)",
        "final_tris": int(info.get("final_tris") or 0),
        "target": int(info.get("target") or 0),
        "ratio": round(float(info.get("final_tris") or 0) / max(1, int(info.get("target") or 1)), 3),
        "gate_loss": gate.get("loss_pct"),
        "gate_growth": gate.get("growth_pct"),
        "gate_pass": gate.get("decision") == "pass",
        "budget_status": status,
        "levels_tried": stretch.get("levels_tried") or [],
        "single_part": bool(info.get("working_copy")),
        "core_seconds": secs,
        "card_cutouts": card_names,
        "cards": cards,
        "low_tris": low_tris,
        "glass_tris": glass_tris,
        "pipeline_tris": low_tris + glass_tris,
    }
    json.dump(tri, open(os.path.join(work, "triage.json"), "w"), indent=2)
    log("TRIAGE %s %s %d/%d %.2fx gate=%s/%s low=%d glass=%d cards=%d" % (
        stem, status, tri["final_tris"], tri["target"], tri["ratio"],
        tri["gate_loss"], tri["gate_growth"], low_tris, glass_tris, cards))
    return low, glass, tri
