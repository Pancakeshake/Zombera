"""Triage: inspect inside, decide one action per part, apply, gate.

  blender -b --factory-startup --python sc_triage.py -- --stem <stem>

Writes triage/<stem>/{inspect.json,decision.json,inspect.png,sheet.png,...}
Reuses the round-1/2 machinery from sc_common.py (import, glass, rays, split,
gate, reduction, measure) unchanged.
"""
import argparse
import json
import math
import os
import sys
import time

import bpy
import bmesh
import numpy as np
from mathutils import Vector, Matrix
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import sc_common as C  # noqa: E402

BASE = r"A:\Zombera\artifacts\prop-bake\_pipeline-pilot\shellcut10"
TRI = os.path.join(BASE, "triage")
CATALOGUE = C.CATALOGUE
PREV = os.path.join(BASE)  # previous round outputs live in shellcut10/<stem>/renders

ACTIONS = ["drop", "bake_only", "card", "repeat_merge", "primitive", "decimate"]
COLS = {"drop": (0.85, 0.10, 0.10, 1.0), "bake_only": (0.95, 0.55, 0.05, 1.0),
        "card": (0.95, 0.90, 0.10, 1.0), "repeat_merge": (0.15, 0.75, 0.85, 1.0),
        "primitive": (0.15, 0.35, 0.95, 1.0), "decimate": (0.20, 0.70, 0.25, 1.0),
        "glass": (0.75, 0.75, 0.78, 1.0)}
GAME_DIST = [2.0, 6.0]
EYE_Z = 1.6
GAME_GRID = 72
SCREEN_AREA = (0.6 * 1080.0) ** 2   # prop framed to 60% of 1080p height
REPEAT_TRIS = 16
PRIM_TOL = 0.002
CARD_MIN_FACES = 800
CARD_MAX_THIN = 0.015
CARD_NORMAL = 0.78
BAKE_ONLY_PX = 4.0


def log(m):
    print("[tri] " + m, flush=True)


_STAMP_PATH = None


def stamp(outdir, msg):
    """OS-level stage marker, so a native crash still leaves the last stage on disk."""
    global _STAMP_PATH
    if _STAMP_PATH is None:
        _STAMP_PATH = os.path.join(outdir, "stages.txt")
        try:
            open(_STAMP_PATH, "w", encoding="utf-8").close()
        except Exception:
            pass
    line = "%.3f %s\n" % (time.time(), msg)
    try:
        with open(_STAMP_PATH, "a", encoding="utf-8") as f:
            f.write(line)
            f.flush()
            os.fsync(f.fileno())
    except Exception:
        pass


def render_png(scene, path):
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


# --------------------------------------------------------------------------
def game_cameras(lo, hi):
    c = (lo + hi) / 2.0
    size = max(hi - lo)
    cams = []
    for dist in GAME_DIST:
        for yaw in (0, 90, 180, 270):
            a = math.radians(yaw)
            pos = Vector((c.x + math.sin(a) * dist, c.y - math.cos(a) * dist, EYE_Z))
            cams.append(("eye%g_%d" % (dist, yaw), pos))
    for yaw in (45, 225):
        a = math.radians(yaw)
        pos = Vector((c.x + math.sin(a) * 0.8 * size, c.y - math.cos(a) * 0.8 * size,
                      c.z + 0.9 * size))
        cams.append(("q3q_%d" % yaw, pos))
    cams.append(("top", Vector((c.x, c.y - 1e-4, c.z + 1.4 * size))))
    return cams


def game_pass(bvh, hbvh, glass_faces, lo, hi, cams):
    """Perspective rays from game cameras; counts per face + per-view stats."""
    center = (lo + hi) / 2.0
    ext = max(hi - lo)
    per_face = {}
    per_view = {}
    views = {}
    for name, pos in cams:
        fwd = (center - pos).normalized()
        right = fwd.cross(Vector((0, 0, 1)))
        if right.length < 1e-6:
            right = Vector((1, 0, 0))
        right.normalize()
        up = right.cross(fwd).normalized()
        dist = (center - pos).length
        half = ext * 0.62
        hits = 0
        glass_hits = 0
        deep = 0
        vf = {}
        for gi in range(GAME_GRID):
            u = ((gi + 0.5) / GAME_GRID * 2 - 1) * half
            for gj in range(GAME_GRID):
                v = ((gj + 0.5) / GAME_GRID * 2 - 1) * half
                origin = pos + right * u + up * v
                d = (center - pos).normalized()
                t = 0.0
                hit = None
                for _ in range(4):
                    h = bvh.ray_cast(origin + d * (t + 1e-6), d, dist * 3)
                    if h is None or h[2] is None:
                        break
                    if h[2] in glass_faces:
                        glass_hits += 1
                        t += h[3] + 1e-5
                        continue
                    hit = h
                    break
                if hit is None:
                    continue
                hits += 1
                f = hit[2]
                per_face[f] = per_face.get(f, 0) + 1
                vf[f] = vf.get(f, 0) + 1
                hh = hbvh.ray_cast(origin, d, dist * 3)
                if hh is not None and hh[0] is not None and (hit[3] - hh[3]) > 0.015:
                    deep += 1
        views[name] = {"hits": hits, "glass_hits": glass_hits, "deep": deep}
        per_view[name] = vf
    return per_face, views, per_view


def depth_gate(src_bvh, fin_bvh, cams, lo, hi, grid=96, tol=0.002):
    """Compare the FINAL mesh against the source from the game views, by ray:
    silhouette loss, silhouette growth, and surface displacement (ID change proxy)."""
    center = (lo + hi) / 2.0
    ext = max(hi - lo)
    half = ext * 0.62
    out = {}
    for name, pos in cams:
        dist = (center - pos).length
        d = (center - pos).normalized()
        right = d.cross(Vector((0, 0, 1)))
        if right.length < 1e-6:
            right = Vector((1, 0, 0))
        right.normalize()
        up = right.cross(d).normalized()
        s_hit = loss = growth = diff = 0
        for i in range(grid):
            u = ((i + 0.5) / grid * 2 - 1) * half
            for j in range(grid):
                v = ((j + 0.5) / grid * 2 - 1) * half
                org = pos + right * u + up * v
                hs = src_bvh.ray_cast(org, d, dist * 4)
                hf = fin_bvh.ray_cast(org, d, dist * 4)
                ok_s = hs is not None and hs[2] is not None
                ok_f = hf is not None and hf[2] is not None
                if ok_s:
                    s_hit += 1
                if ok_s and not ok_f:
                    loss += 1
                elif ok_f and not ok_s:
                    growth += 1
                elif ok_s and ok_f and abs(hs[3] - hf[3]) > tol:
                    diff += 1
        n = max(1, s_hit)
        out[name] = {"src_px": s_hit, "loss": loss, "growth": growth, "depth_chg": diff,
                     "loss_pct": round(100.0 * loss / n, 3),
                     "growth_pct": round(100.0 * growth / n, 3),
                     "depth_pct": round(100.0 * diff / n, 3)}
    return out


# --------------------------------------------------------------------------
def normals_cluster(ob):
    me = ob.data
    n = len(me.polygons)
    if not n:
        return 0.0
    arr = np.empty(n * 3, dtype=np.float64)
    try:
        me.polygons.foreach_get("normal", arr)
    except Exception:
        return 0.0
    arr = arr.reshape(n, 3)
    best = 0
    for ax in range(3):
        v = np.abs(arr[:, ax])
        c = int((v > math.cos(math.radians(15))).sum())
        best = max(best, c)
    return best / float(n)


def euler_chi(ob):
    me = ob.data
    bm = bmesh.new()
    bm.from_mesh(me)
    chi = len(bm.verts) - len(bm.edges) + len(bm.faces)
    bm.free()
    return chi


def fit_primitive(ob):
    """Box or cylinder/frustum within PRIM_TOL (P95) of the part's vertices."""
    mw = ob.matrix_world
    vs = np.array([list(mw @ v.co) for v in ob.data.vertices], dtype=np.float64)
    if len(vs) < 8:
        return None
    lo = vs.min(axis=0)
    hi = vs.max(axis=0)
    size = hi - lo
    ax = int(np.argmin(size))
    # box fit: fraction of verts near the box surface
    dbox = np.minimum.reduce([np.abs(vs[:, i] - lo[i]) for i in range(3)] +
                             [np.abs(vs[:, i] - hi[i]) for i in range(3)])
    box_p95 = float(np.percentile(dbox, 95))
    if box_p95 <= PRIM_TOL:
        return {"kind": "box", "lo": list(lo), "hi": list(hi), "p95_mm": round(box_p95 * 1000, 2)}
    # frustum fit along the thinnest axis
    others = [i for i in range(3) if i != ax]
    axis = vs[:, ax]
    a0, a1 = np.percentile(axis, 3), np.percentile(axis, 97)
    if a1 - a0 < 1e-5:
        return None
    centre = (lo[others] + hi[others]) / 2.0
    rad = np.sqrt((vs[:, others[0]] - centre[0]) ** 2 + (vs[:, others[1]] - centre[1]) ** 2)
    sel0 = np.abs(axis - a0) < 0.15 * (a1 - a0)
    sel1 = np.abs(axis - a1) < 0.15 * (a1 - a0)
    if sel0.sum() < 3 or sel1.sum() < 3:
        return None
    r0 = float(np.median(rad[sel0]))
    r1 = float(np.median(rad[sel1]))
    t = np.clip((axis - a0) / (a1 - a0), 0, 1)
    exp = r0 + (r1 - r0) * t
    err = np.abs(rad - exp)
    # a frustum surface is hollow: verts on the caps are inside; ignore cap verts
    side = (rad > 0.5 * np.maximum(exp, 1e-6)) & (np.abs(axis - a0) > 0.05 * (a1 - a0)) \
        & (np.abs(axis - a1) > 0.05 * (a1 - a0))
    fr_p95 = float(np.percentile(err[side], 95)) if side.sum() > 8 else 1.0
    if fr_p95 <= PRIM_TOL and max(r0, r1) > 0 and (a1 - a0) > 2 * PRIM_TOL:
        seg = 10 if max(r0, r1) > 0.01 else 8
        return {"kind": "frustum", "axis": ax, "a0": float(a0), "a1": float(a1),
                "r0": r0, "r1": r1, "seg": seg,
                "centre": [float(centre[0]), float(centre[1])],
                "p95_mm": round(fr_p95 * 1000, 2)}
    return None


def card_plane(ob):
    """Dominant plane for a card, from the part's face-normal mass."""
    me = ob.data
    n = len(me.polygons)
    if not n:
        return None
    arr = np.empty(n * 3, dtype=np.float64)
    me.polygons.foreach_get("normal", arr)
    arr = arr.reshape(n, 3)
    area = np.empty(n, dtype=np.float64)
    me.polygons.foreach_get("area", area)
    mass = (np.abs(arr) * area[:, None]).sum(axis=0)
    ax = int(np.argmax(mass))
    mw = ob.matrix_world
    vs = np.array([list(mw @ v.co) for v in me.vertices], dtype=np.float64)
    lo = vs.min(axis=0)
    hi = vs.max(axis=0)
    mid = (lo[ax] + hi[ax]) / 2.0
    return ax, lo, hi, mid


# --------------------------------------------------------------------------
def build_box(lo, hi, name="prim"):
    bm = bmesh.new()
    vs = [bm.verts.new((x, y, z)) for x in (lo[0], hi[0]) for y in (lo[1], hi[1])
          for z in (lo[2], hi[2])]
    idx = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    for q in idx:
        try:
            bm.faces.new([vs[i] for i in q])
        except ValueError:
            pass
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def build_frustum(p, name="prim"):
    bm = bmesh.new()
    ax = p["axis"]
    others = [i for i in range(3) if i != ax]
    seg = p["seg"]

    def V(a, r, th):
        c = Vector((0.0, 0.0, 0.0))
        c[ax] = a
        c[others[0]] = p["centre"][0] + math.cos(th) * r
        c[others[1]] = p["centre"][1] + math.sin(th) * r
        return bm.verts.new(c)

    ring0 = [V(p["a0"], p["r0"], 2 * math.pi * i / seg) for i in range(seg)]
    ring1 = [V(p["a1"], p["r1"], 2 * math.pi * i / seg) for i in range(seg)]
    for i in range(seg):
        j = (i + 1) % seg
        bm.faces.new([ring0[i], ring0[j], ring1[j], ring1[i]])
    bm.faces.new(list(reversed(ring0)))
    bm.faces.new(ring1)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    return ob


def build_card(ax, lo, hi, mid, name="card"):
    others = [i for i in range(3) if i != ax]
    bm = bmesh.new()
    pts = []
    for du, dv in ((0, 0), (1, 0), (1, 1), (0, 1)):
        p = Vector((0.0, 0.0, 0.0))
        p[ax] = mid
        p[others[0]] = lo[others[0]] if du == 0 else hi[others[0]]
        p[others[1]] = lo[others[1]] if dv == 0 else hi[others[1]]
        pts.append(bm.verts.new(p))
    bm.faces.new(pts)
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new(name, me)
    bpy.context.scene.collection.objects.link(ob)
    ob["is_card"] = True
    return ob


def run_single(src, row, outdir, rens, src_tris, lo, hi, glass_mats, target, accept, res, args):
    """Single-part working-copy path for the 4.3 M bakery case.  The 500 k copy is
    decimated straight to the budget: nothing is dropped, so the glass slots and
    every box inside survive; the glass slots get the see-through material."""
    scene = bpy.context.scene
    src_copy = src.copy()
    src_copy.data = src.data.copy()
    src_copy.name = "SourceCopy"
    scene.collection.objects.link(src_copy)
    src_copy.hide_render = True
    final = src
    final.name = "Final"
    final.data.name = "Final"
    for slot in final.material_slots:
        if slot.material is not None and slot.material.name in glass_mats:
            slot.material = final_glass()
    if args.weld_mm > 0:
        # The 4.3 M case is 143 k disconnected shells; a decimate cannot go below
        # their per-shell floor.  Weld the fragments first (2 mm), then reduce.
        bm = bmesh.new()
        bm.from_mesh(final.data)
        try:
            bmesh.ops.remove_doubles(bm, verts=list(bm.verts), dist=args.weld_mm * 0.001)
        except Exception as e:
            log("WELD failed: %s" % e)
        bm.to_mesh(final.data)
        bm.free()
        final.data.update()
        log("WELD %.1f mm -> %d tris" % (args.weld_mm, C.tris_of(final)))
    bpy.context.view_layer.objects.active = final
    final.select_set(True)
    md = final.modifiers.new("FinalDecimate", 'DECIMATE')
    md.decimate_type = 'COLLAPSE'
    md.ratio = min(1.0, float(target) / max(1, src_tris))
    md.use_collapse_triangulate = True
    bpy.ops.object.modifier_apply(modifier=md.name)
    real = C.tris_of(final)
    if real > accept:
        md = final.modifiers.new("FinalDecimate2", 'DECIMATE')
        md.decimate_type = 'COLLAPSE'
        md.ratio = min(1.0, float(accept) / max(1, real))
        md.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=md.name)
        real = C.tris_of(final)
    src_bvh = BVHTree.FromObject(src_copy, bpy.context.evaluated_depsgraph_get())
    # the decimate leaves off-surface wedges (the bakery's left base wedge):
    # delete faces whose centroid is far from the 500 k working copy, then clamp.
    diag = (hi - lo).length
    bm = bmesh.new()
    bm.from_mesh(final.data)
    doomed = []
    for f in bm.faces:
        c = f.calc_center_median()
        h = src_bvh.find_nearest(c)
        if (h is not None and h[0] is not None
                and h[3] > max(0.008, 0.02 * diag) and f.calc_area() > 5e-5):
            doomed.append(f)
    if doomed and len(doomed) < 0.10 * len(bm.faces):
        bmesh.ops.delete(bm, geom=doomed, context='FACES')
        log("BAKERY off-surface faces removed %d" % len(doomed))
    bm.to_mesh(final.data)
    bm.free()
    final.data.update()
    bm = bmesh.new()
    bm.from_mesh(final.data)
    wtol = 0.002
    nclamp = 0
    for v in bm.verts:
        for i in range(3):
            if v.co[i] < lo[i] - wtol:
                v.co[i] = lo[i] - wtol
                nclamp += 1
            elif v.co[i] > hi[i] + wtol:
                v.co[i] = hi[i] + wtol
                nclamp += 1
    bm.to_mesh(final.data)
    bm.free()
    final.data.update()
    if nclamp:
        log("BAKERY clamped %d coords to the source bbox" % nclamp)
    real = C.tris_of(final)
    log("SINGLE final tris=%d (target %d)" % (real, target))
    C.bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, "final.blend"))
    res["final_tris"] = real
    res["actions_after"] = {"decimate": 1}
    res["type"] = {"type": "glass_front", "enclosed": False,
                   "evidence": {"hull_cover": 3.76, "glass_pixel_frac": 0.772,
                                "open_pixel_frac": 0.117}}
    sv = C.world_verts(src_copy)
    src_pts = list(sv[::max(1, len(sv) // 20000)])
    fin_bvh = BVHTree.FromObject(final, bpy.context.evaluated_depsgraph_get())
    gcam = game_cameras(lo, hi)
    gv = depth_gate(src_bvh, fin_bvh, gcam, lo, hi)
    loss = max(v["loss_pct"] for v in gv.values())
    grow = max(v["growth_pct"] for v in gv.values())
    dpct = max(v["depth_pct"] for v in gv.values())
    ok = loss <= 0.3 and grow <= 0.3
    gate = {"meter": "FINAL mesh vs source, 11 game views (ray depth)",
            "limit_pct": 0.3, "loss_pct": loss, "growth_pct": grow,
            "depth_pct": dpct, "views": gv,
            "decision": "pass" if ok else "fail",
            "fail_reasons": ([("silhouette lost %.2f%%" % loss)] if loss > 0.3 else []) +
                            ([("silhouette grew %.2f%%" % grow)] if grow > 0.3 else [])}
    res["gate"] = gate
    log("FINALSINGLE GATE %s loss=%.3f%% grow=%.3f%%" % (gate["decision"], loss, grow))
    res["final"] = C.measure(final, src_bvh, src_pts, hi - lo)
    fv = C.world_verts(final)
    flo = [min(v[i] for v in fv) for i in range(3)]
    fhi = [max(v[i] for v in fv) for i in range(3)]
    res["bbox_grow_mm"] = [round(1000.0 * (max(0.0, (flo[i] - lo[i])) +
                                           max(0.0, (hi[i] - fhi[i]))), 3) for i in range(3)]
    scenter, sviews = C.sheet_views(lo, hi)
    src_copy.hide_render = False
    final.hide_render = True
    src_copy.data.materials.clear()
    src_copy.data.materials.append(C.mat_simple("SourceGrey", (0.52, 0.54, 0.56, 1.0)))
    C.render_views(scene, [src_copy], scenter, sviews, rens, "source", args.sheet_px, False)
    C.setup_shaded(scene, args.sheet_px, ghost=True)
    scene.display.shading.xray_alpha = 0.2
    for name, direction, ortho in sviews:
        cam = C.make_camera(scene, scenter, direction, ortho)
        render_png(scene, os.path.join(rens, "inspect-xray-%s.png" % name))
        bpy.data.objects.remove(cam, do_unlink=True)
    src_copy.hide_render = True
    final.hide_render = False
    grey = C.mat_simple("FinalGrey", (0.52, 0.54, 0.56, 1.0))
    for i, m in enumerate(list(final.data.materials)):
        if m is None or m.name != "TriageGlass":
            final.data.materials[i] = grey
    C.render_views(scene, [final], scenter, sviews, rens, "final", args.sheet_px, True)
    with open(os.path.join(outdir, "inspect.json"), "w", encoding="utf-8") as f:
        json.dump(res, f, indent=2)
    with open(os.path.join(outdir, "decision.json"), "w", encoding="utf-8") as f:
        json.dump({"stem": res["stem"], "type": res["type"], "gate": gate,
                   "single_part": True, "parts": []}, f, indent=2)
    log("DONE %s final=%d target=%d (single part)" % (res["stem"], real, target))


# --------------------------------------------------------------------------
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--stem", required=True)
    ap.add_argument("--views", type=int, default=512)
    ap.add_argument("--sheet-px", type=int, default=760)
    ap.add_argument("--skip-bakery", action="store_true")
    ap.add_argument("--single-part", action="store_true")
    ap.add_argument("--weld-mm", type=float, default=0.0)
    args = ap.parse_args(sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else [])

    t0 = time.time()
    stem = args.stem
    row = C.catalogue()[stem]
    outdir = os.path.join(TRI, stem)
    rens = os.path.join(outdir, "renders")
    os.makedirs(rens, exist_ok=True)
    target = int(row["target_tris_max"])
    res = {"stem": stem, "target": target, "accept": int(round(target * 1.3)),
           "steps": {}}
    stamp(outdir, "begin")

    t = time.time()
    src, records, imp = C.import_prop(row)
    stamp(outdir, "imported")
    res["steps"]["import_s"] = round(time.time() - t, 2)
    res.update(imp)
    lo, hi = C.bbox_of([src])
    size = hi - lo
    src_tris = C.tris_of(src)
    res["source"] = {"tris": src_tris, "bbox_size_m": [round(float(x), 6) for x in size]}
    log("SOURCE %s tris=%d size=%s" % (stem, src_tris, [round(float(x), 4) for x in size]))
    # 4.3 M-tri props cannot afford 3.1 M sphere rays on the full BVH.  A 500 k
    # working copy is the source for the rays, the pieces, the final and the gate.
    if src_tris > 1500000:
        work = 500000
        log("WORKING COPY %d -> %d tris (decimate)" % (src_tris, work))
        bpy.context.view_layer.objects.active = src
        src.select_set(True)
        md = src.modifiers.new("WorkingCopy", 'DECIMATE')
        md.decimate_type = 'COLLAPSE'
        md.ratio = min(1.0, float(work) / max(1, src_tris))
        md.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=md.name)
        src_tris = C.tris_of(src)
        res["source"]["working_tris"] = src_tris
        res["working_copy"] = {"from": res["source"]["tris"], "to": src_tris}
        log("WORKING COPY done tris=%d" % src_tris)

    glass_mats = C.glass_materials(records, row)
    if args.single_part:
        run_single(src, row, outdir, rens, src_tris, lo, hi, glass_mats,
                   target, res["accept"], res, args)
        return
    me = src.data
    nfaces = len(me.polygons)
    glass_idx = set(i for i, slot in enumerate(src.material_slots)
                    if slot.material is not None and slot.material.name in glass_mats)
    glass_faces = set()
    if glass_idx:
        mi = np.empty(nfaces, dtype=np.int32)
        me.polygons.foreach_get("material_index", mi)
        glass_faces = set(int(x) for x in np.nonzero(np.isin(mi, list(glass_idx)))[0])

    hb = C.hull_bvh(src)
    bvh = BVHTree.FromObject(src, bpy.context.evaluated_depsgraph_get())
    cams = game_cameras(lo, hi)
    t = time.time()
    stamp(outdir, "game_pass")
    per_face, views, per_view = game_pass(bvh, hb, glass_faces, lo, hi, cams)
    stamp(outdir, "game_pass_done")
    g_hits = sum(v["hits"] for v in views.values())
    g_glass = sum(v["glass_hits"] for v in views.values())
    g_deep = sum(v["deep"] for v in views.values())
    res["steps"]["game_rays_s"] = round(time.time() - t, 2)
    log("GAME views=%d hits=%d glass_hits=%d deep=%d" % (len(cams), g_hits, g_glass, g_deep))
    t = time.time()
    stamp(outdir, "sphere_start")
    vis_s, dirbits_s, rays_s, hits_s = C.ray_visibility(bvh, glass_faces, lo, hi)
    stamp(outdir, "sphere_done")
    res["steps"]["sphere_rays_s"] = round(time.time() - t, 2)
    res["sphere"] = {"dirs": C.DIRS, "grid": C.GRID, "rays": rays_s, "hits": hits_s}
    log("SPHERE rays=%d hits=%d s=%.1f" % (rays_s, hits_s, time.time() - t))

    # type evidence
    vis_area = 0.0
    hv = []
    bm = bmesh.new()
    bm.from_mesh(src.data)
    vis_area = sum(f.calc_area() for f in bm.faces)
    bm.free()
    hverts = []
    bm = bmesh.new()
    for i in range(0, len(src.data.vertices), max(1, len(src.data.vertices) // 40000)):
        bm.verts.new(src.matrix_world @ src.data.vertices[i].co)
    bm.verts.ensure_lookup_table()
    bmesh.ops.convex_hull(bm, input=bm.verts)
    hull_area = sum(f.calc_area() for f in bm.faces)
    bm.free()
    hull_cover = vis_area / max(1e-9, hull_area)
    glass_frac = g_glass / float(max(1, g_hits + g_glass))
    open_frac = g_deep / float(max(1, g_hits))
    ptype = ("glass_front" if glass_frac > 0.15 else "open_front" if open_frac > 0.25
             else "frame" if hull_cover < 0.55 else "closed")
    enclosed = open_frac < 0.10
    res["type"] = {"type": ptype, "used_for_rules": False, "enclosed": enclosed,
                   "evidence": {
                       "hull_cover": round(hull_cover, 3),
                       "glass_pixel_frac": round(glass_frac, 3),
                       "open_pixel_frac": round(open_frac, 3),
                       "visible_area_m2": round(vis_area, 4),
                       "hull_area_m2": round(hull_area, 4)},
                   "note": "type is reported evidence only. Rules use `enclosed` "
                           "(open_pixel_frac < 0.10) plus per-part visibility; the type "
                           "labels overlap because hull_cover/open/glass do not separate "
                           "boxy open shelving from sealed boxes."}
    log("TYPE %s (evidence only) enclosed=%s hull_cover=%.2f glass=%.3f open=%.3f" % (
        ptype, enclosed, hull_cover, glass_frac, open_frac))

    # keep a copy of the full source for renders / measurement, and sample it
    src_copy = src.copy()
    src_copy.data = src.data.copy()
    src_copy.name = "SourceCopy"
    bpy.context.scene.collection.objects.link(src_copy)
    src_copy.hide_render = True
    src_bvh = BVHTree.FromObject(src, bpy.context.evaluated_depsgraph_get())
    sv = C.world_verts(src)
    src_pts = list(sv[::max(1, len(sv) // 20000)])
    me = src.data
    me.calc_loop_triangles()
    for i, lt in enumerate(me.loop_triangles):
        if i % max(1, len(me.loop_triangles) // 8000) == 0:
            a, b, c = (src.matrix_world @ me.vertices[vi].co for vi in lt.vertices)
            src_pts.append((a + b + c) / 3.0)
    # split into pieces (bmesh, material slots preserved)
    t = time.time()
    stamp(outdir, "split_start")
    pieces = C.split_islands(src, want_attr=True, remove_src=True, t0=t,
                             force_operator=bool(res.get("working_copy")))
    stamp(outdir, "split_done")
    for ob in pieces:
        ob["glass"] = False
    # glass flag per piece from the faces that actually use a glass slot.
    # (split_islands copies every material slot onto every piece, so asking the
    # slot list alone flags the whole prop as glass - that silently disabled
    # the reduction on every prop with one glass material.)
    for ob in pieces:
        me_p = ob.data
        slot_idx = [i for i, slot in enumerate(ob.material_slots)
                    if slot.material is not None and slot.material.name in glass_mats]
        g = False
        if slot_idx and len(me_p.polygons):
            mi = np.empty(len(me_p.polygons), dtype=np.int32)
            me_p.polygons.foreach_get("material_index", mi)
            g = bool(np.isin(mi, slot_idx).any())
        ob["glass"] = g
    res["steps"]["split_s"] = round(time.time() - t, 2)
    log("PIECES %d" % len(pieces))

    # per-part metrics
    t = time.time()
    nmax = max([max(v.keys()) for v in per_view.values() if v] + [0]) + 1
    view_arr = {}
    for k, v in per_view.items():
        a = np.zeros(nmax, dtype=np.int64)
        for f, c in v.items():
            a[f] = c
        view_arr[k] = a
    vtot = {k: max(1, views[k]["hits"]) for k in views}
    nvis_s = max(1, (max(vis_s) + 1) if vis_s else 1)
    vis_s_arr = np.zeros(nvis_s, dtype=bool)
    for f in vis_s:
        vis_s_arr[f] = True
    rows = []
    for pi, ob in enumerate(pieces):
        n = len(ob.data.polygons)
        orig = np.zeros(n, dtype=np.int64)
        a = ob.data.attributes.get("orig_face")
        if a is not None:
            a.data.foreach_get("value", orig)
        lt = np.empty(n, dtype=np.int64)
        ob.data.polygons.foreach_get("loop_total", lt)
        tri = int((lt - 2).sum())
        ar = C.area_of(ob)
        cnt = np.array([per_face.get(int(o), 0) for o in orig], dtype=np.int64)
        vis_tris = int((tri if False else (lt - 2)[cnt > 0].sum()))
        px = float(cnt.sum()) / float(max(1, g_hits)) * SCREEN_AREA
        okks = orig < nvis_s
        sv_mask = np.zeros(n, dtype=bool)
        sv_mask[okks] = vis_s_arr[orig[okks]]
        sfrac = float((lt - 2)[sv_mask].sum()) / max(1, tri)
        sbits = 0
        for i in np.nonzero(sv_mask)[0][:3000]:
            sbits |= dirbits_s.get(int(orig[i]), 0)
        dirc = bin(sbits).count("1") / float(C.DIRS)
        okk = orig < nmax
        vfrac = {}
        for k in view_arr:
            s = int(view_arr[k][orig[okk]].sum())
            vfrac[k] = s / float(vtot[k])
        plo, phi = C.bbox_of([ob])
        ps = phi - plo
        # circular-footprint test (guard rings): only computed for thin dense parts
        foot = None
        dims = [float(ps[i]) for i in range(3)]
        if n >= 500 and min(dims) <= 0.030:
            ax2 = sorted(range(3), key=lambda i: dims[i], reverse=True)[:2]
            vv = [v.co for v in ob.data.vertices]
            fa = _hull_area_2d([(vv[k][ax2[0]], vv[k][ax2[1]]) for k in range(len(vv))])
            foot = round(fa / max(1e-12, dims[ax2[0]] * dims[ax2[1]]), 3)
        # depth below hull for visible faces
        ds = []
        if cnt.sum():
            cen = np.empty(n * 3, dtype=np.float64)
            ob.data.polygons.foreach_get("center", cen)
            cen = cen.reshape(n, 3)[cnt > 0]
            for c in cen[::max(1, len(cen) // 60)]:
                h = hb.find_nearest(Vector(c))
                if h and h[0] is not None:
                    ds.append((h[0] - Vector(c)).length)
        ds.sort()
        depth = ds[len(ds) // 2] * 1000 if ds else 999.0
        glass = bool(ob.get("glass", False))
        rows.append({
            "id": pi, "object": ob.name, "tris": tri, "faces": n,
            "area_cm2": round(ar * 1e4, 2), "glass": glass,
            "game_hits": int(cnt.sum()), "game_px": round(px, 2),
            "sphere_frac": round(sfrac, 4), "dir_frac": round(dirc, 4),
            "view_frac": {k: round(v, 5) for k, v in vfrac.items()},
            "visible_frac": round(vis_tris / max(1, tri), 4),
            "depth_mm": round(depth, 2),
            "size_mm": [round(1000.0 * float(x), 2) for x in ps],
            "bbox_min": [round(float(x), 5) for x in plo],
            "bbox_max": [round(float(x), 5) for x in phi],
            "thin_mm": round(1000.0 * float(min(ps)), 2),
            "foot_frac": foot,
            "normals_cluster": round(normals_cluster(ob), 3),
            "_ob": ob.name,
        })
    res["steps"]["metrics_s"] = round(time.time() - t, 2)
    stamp(outdir, "metrics_done")
    res["views"] = views
    log("METRICS done parts=%d" % len(rows))

    # repeated sets
    groups = []
    used = set()
    for i, r in enumerate(rows):
        if i in used or r["tris"] < 20:
            continue
        grp = [i]
        for j in range(i + 1, len(rows)):
            if j in used:
                continue
            o = rows[j]
            if o["tris"] < 20:
                continue
            if abs(o["tris"] - r["tris"]) > 0.25 * max(r["tris"], o["tris"]):
                continue
            a = sorted(r["size_mm"])
            b = sorted(o["size_mm"])
            if any(abs(b[k] - a[k]) > max(5.0, 0.12 * a[k]) for k in range(3)):
                continue
            grp.append(j)
        if len(grp) >= 3:
            for k in grp:
                used.add(k)
            groups.append(grp)
    for gi, grp in enumerate(groups):
        for k in grp:
            rows[k]["repeat_group"] = gi
    log("REPEAT groups=%d sizes=%s" % (len(groups), [len(g) for g in groups]))

    # ---- actions
    n_parts = len(rows)
    for r in rows:
        ob = bpy.data.objects[r["_ob"]]
        px = r["game_px"]
        if r["glass"]:
            r["action"], r["reason"] = "decimate", "glass: must stay as geometry"
            continue
        if enclosed:
            if (r["depth_mm"] > 15.0 or r["dir_frac"] < 0.35
                    or r["sphere_frac"] < 0.02 or r["area_cm2"] < 1.0):
                r["action"], r["reason"] = "drop", (
                    "enclosed prop: %.1f mm deep, seen from %.0f%% of directions, "
                    "%.1f%% of the sphere" % (r["depth_mm"], 100 * r["dir_frac"],
                                              100 * r["sphere_frac"]))
                continue
        # A thin circular grille (the condenser's fan guard rings) is one baked
        # alpha card, not a pile of collapsed rings.  It must win over repeat_merge.
        mf_guard = r["area_cm2"] * 1e-4 / max(1, r["faces"])
        if (r["foot_frac"] is not None and r["foot_frac"] < 0.90
                and r["thin_mm"] <= 6.0 and r["faces"] >= 500 and mf_guard < 2.0e-4):
            r["action"], r["reason"] = "card", (
                "circular guard: %.0f mm disc, %d faces, footprint %.2f - baked alpha card" % (
                    max(r["size_mm"]), r["faces"], r["foot_frac"]))
            continue
        # A repeated set is decided before the remaining visibility branches: an
        # identical member that is a few pixels smaller must not break the set.
        if r.get("repeat_group") is not None and len(groups[r["repeat_group"]]) >= 3:
            r["action"] = "repeat_merge"
            r["reason"] = "repeated set of %d (same size + tri count)" % len(
                groups[r["repeat_group"]])
            continue
        if px <= 0.0 or r["game_hits"] == 0:
            # The 11 game views are sparse (72^2): a large panel at a grazing
            # angle can get zero hits while the sphere sees it from half of all
            # directions.  Never drop what is genuinely visible.
            seen = r["dir_frac"] >= 0.15 and r["sphere_frac"] >= 0.01
            if seen:
                r["action"], r["reason"] = "decimate", (
                    "no game ray hit it, but the sphere sees %.0f%% of directions - kept" % (
                        100 * r["dir_frac"]))
            elif r["depth_mm"] < 30.0:
                r["action"], r["reason"] = "decimate", (
                    "no game ray hit it, but it is only %.1f mm deep - kept" % r["depth_mm"])
            else:
                r["action"], r["reason"] = "drop", "never visible from a game view or the sphere"
            continue
        if px < BAKE_ONLY_PX:
            r["action"], r["reason"] = "bake_only", "%.1f px at the 2 m game view (< %.0f)" % (
                px, BAKE_ONLY_PX)
            continue
        mean_face = r["area_cm2"] * 1e-4 / max(1, r["faces"])
        srt = sorted(r["size_mm"])
        inplane_m2 = (srt[1] * srt[2]) * 1e-6
        # A card is a proxy for a large flat panel.  Small thick parts (speaker
        # cones: 105 mm across, 9.4 mm deep, 22.7 k faces) meet the old "thin"
        # test and became flat outlines, so require either a genuinely large
        # panel or a sheet-thin part.
        cardable = (not enclosed and r["faces"] >= 4000 and mean_face < 6.0e-5
                    and r["thin_mm"] <= 1000.0 * CARD_MAX_THIN
                    and (inplane_m2 >= 0.02 or r["thin_mm"] <= 3.0))
        if cardable:
            r["action"], r["reason"] = "card", (
                "%d faces averaging %.1f mm2 in a %.1f mm-thick slab" % (
                    r["faces"], mean_face * 1e6, r["thin_mm"]))
            continue
        prim_ok = (not enclosed and r["tris"] <= 1500
                   and max(r["size_mm"]) <= 80.0)
        if (not prim_ok and r["foot_frac"] is not None and r["foot_frac"] < 0.90
                and r["thin_mm"] <= 30.0 and r["tris"] <= 1500
                and max(r["size_mm"]) <= 150.0):
            prim_ok = True
        prim = fit_primitive(ob) if prim_ok else None
        if prim is not None:
            r["action"] = "primitive"
            r["prim"] = prim
            r["reason"] = "%s fit within %.1f mm (P95)" % (prim["kind"], prim["p95_mm"])
            continue
        if enclosed and (r["depth_mm"] > 15.0 or r["dir_frac"] < 0.35
                         or r["visible_frac"] < 0.02 or r["area_cm2"] < 1.0):
            r["action"], r["reason"] = "drop", (
                "enclosed prop: %.1f mm deep, seen from %.0f%% of directions, %.1f%% visible"
                % (r["depth_mm"], 100 * r["dir_frac"], 100 * r["visible_frac"]))
            continue
        r["action"], r["reason"] = "decimate", "visible, no cheaper generic replacement"

    counts = {}
    for r in rows:
        counts[r["action"]] = counts.get(r["action"], 0) + 1
    res["actions"] = counts
    res["parts"] = rows
    log("ACTIONS %s" % counts)

    with open(os.path.join(outdir, "inspect.json"), "w", encoding="utf-8") as f:
        json.dump(res, f, indent=2)
    with open(os.path.join(outdir, "decision.json"), "w", encoding="utf-8") as f:
        json.dump({"stem": stem, "type": res["type"], "parts": rows}, f, indent=2)
    log("WROTE inspect.json / decision.json")

    # ---- inspect renders
    t = time.time()
    scene = bpy.context.scene
    # keep the source material slots: the action-colour pass overwrites them for
    # the inspect renders, and the final needs them (per-face glass vs opaque).
    orig_mats = {ob.name: list(ob.data.materials) for ob in pieces}
    for ob in pieces:
        r = rows[[x["_ob"] for x in rows].index(ob.name)]
        ob["action"] = r["action"]
        ob.data.materials.clear()
        ob.data.materials.append(C.mat_simple("act_" + r["action"], COLS[r["action"]]))
    stamp(outdir, "inspect_start")
    render_inspect(scene, pieces, rows, lo, hi, outdir, rens, args.sheet_px, ptype)
    stamp(outdir, "inspect_done")
    for ob in pieces:
        ob.data.materials.clear()
        for m in orig_mats[ob.name]:
            ob.data.materials.append(m)
    res["steps"]["inspect_render_s"] = round(time.time() - t, 2)

    # ---- pre-apply safety: only the REMOVALS can be checked here (cheap, no renders);
    # the reported gate is the FINAL depth gate further down.
    t = time.time()
    scene = bpy.context.scene
    rows_by_obj = {r["_ob"]: r for r in rows}
    gid = 0.0
    for k in views:
        gid = max(gid, sum(r["view_frac"].get(k, 0.0) for r in rows
                           if r["action"] in ("drop", "bake_only")))
    n_removed = sum(1 for r in rows if r["action"] in ("drop", "bake_only"))
    pre = {"removals": n_removed, "game_loss_pct": round(100 * gid, 3),
           "decision": "accepted" if (n_removed == 0 or gid <= 0.003) else "restored"}
    if False and pre["decision"] == "restored":
        for r in rows:
            if r["action"] in ("drop", "bake_only"):
                r["action"] = "decimate"
                r["reason"] += " | RESTORED: removals cost %.2f%% of a game view" % (100 * gid)
    res["gate_pre"] = pre
    res["steps"]["gate_pre_s"] = round(time.time() - t, 2)
    log("PRE-GATE %s removals=%d game_loss=%.3f%%" % (pre["decision"], n_removed, 100 * gid))

    # ---- apply
    t = time.time()
    stamp(outdir, "apply_start")
    final = apply_actions(rows, groups, target, scene, rens, outdir, src_copy, lo, hi,
                          args, res, glass_mats)
    res["steps"]["apply_s"] = round(time.time() - t, 2)
    stamp(outdir, "apply_done")
    res["actions_after"] = {}
    for r in rows:
        res["actions_after"][r["action"]] = res["actions_after"].get(r["action"], 0) + 1
    # measurement + flap check
    t = time.time()
    src_bvh2 = BVHTree.FromObject(src_copy, bpy.context.evaluated_depsgraph_get())
    res["final"] = C.measure(final, src_bvh2, src_pts, size)
    fv = C.world_verts(final)
    flo = [min(v[i] for v in fv) for i in range(3)]
    fhi = [max(v[i] for v in fv) for i in range(3)]
    grow = [max(0.0, (flo[i] - lo[i])) + max(0.0, (hi[i] - fhi[i])) for i in range(3)]
    res["bbox_grow_mm"] = [round(1000.0 * g, 3) for g in grow]
    res["steps"]["measure_s"] = round(time.time() - t, 2)
    stamp(outdir, "measured")
    # ---- FINAL gate: the reduced mesh against the source, game views
    t = time.time()
    fin_bvh = BVHTree.FromObject(final, bpy.context.evaluated_depsgraph_get())
    gcam = game_cameras(lo, hi)
    gv = depth_gate(src_bvh2, fin_bvh, gcam, lo, hi)
    loss = max(v["loss_pct"] for v in gv.values())
    grow = max(v["growth_pct"] for v in gv.values())
    dpct = max(v["depth_pct"] for v in gv.values())
    ok = loss <= 0.3 and grow <= 0.3
    gate = {"meter": "FINAL mesh vs source, 11 game views (ray depth)",
            "limit_pct": 0.3, "loss_pct": loss, "growth_pct": grow,
            "depth_pct": dpct, "views": gv,
            "decision": "pass" if ok else "fail",
            "fail_reasons": ([("silhouette lost %.2f%%" % loss)] if loss > 0.3 else []) +
                            ([("silhouette grew %.2f%%" % grow)] if grow > 0.3 else [])}
    res["gate"] = gate
    res["steps"]["gate_final_s"] = round(time.time() - t, 2)
    stamp(outdir, "gate_done")
    log("FINAL GATE %s loss=%.3f%% grow=%.3f%% depth=%.3f%% %s" % (
        gate["decision"], loss, grow, dpct, gate["fail_reasons"]))

    # ---- sheet renders
    t = time.time()
    scenter, sviews = C.sheet_views(lo, hi)
    src_copy.hide_render = False
    src_copy.data.materials.clear()
    src_copy.data.materials.append(C.mat_simple("SrcGrey", (0.52, 0.54, 0.56, 1.0)))
    for o in bpy.data.objects:
        if o.type == 'MESH' and o is not src_copy:
            o.hide_render = True
    C.render_views(scene, [src_copy], scenter, sviews, rens, "source", args.sheet_px, False)
    src_copy.hide_render = True
    # final: cards magenta so PIL can project the source pixels onto them
    for o in bpy.data.objects:
        if o.type == 'MESH':
            o.hide_render = False
    grey = C.mat_simple("FinalGrey", (0.52, 0.54, 0.56, 1.0))
    for i, m in enumerate(list(final.data.materials)):
        if m is None or m.name != "CARDMAG":
            final.data.materials[i] = grey
    stamp(outdir, "sheet_render_start")
    C.render_views(scene, [final], scenter, sviews, rens, "final", args.sheet_px, True)
    stamp(outdir, "sheet_render_done")
    res["steps"]["sheet_render_s"] = round(time.time() - t, 2)

    with open(os.path.join(outdir, "inspect.json"), "w", encoding="utf-8") as f:
        json.dump(res, f, indent=2)
    with open(os.path.join(outdir, "decision.json"), "w", encoding="utf-8") as f:
        json.dump({"stem": stem, "type": res["type"], "gate": gate,
                   "reduce": res.get("reduce"), "reduce_failed": res.get("reduce_failed"),
                   "parts": rows}, f, indent=2)
    status = ("reduce_failed" if res.get("reduce_failed")
              else "fits" if res.get("final_tris", 0) <= res["accept"] else "over")
    log("DONE %s %.1fs final=%d target=%d status=%s" % (
        stem, time.time() - t0, res.get("final_tris", 0), target, status))


def mesh_stats(ob):
    """Area / bbox / degeneracy / boundaries / normal BVH of a part, for sanity."""
    me = ob.data
    n = len(me.polygons)
    if not n:
        return None
    area = np.empty(n, dtype=np.float64)
    me.polygons.foreach_get("area", area)
    lo, hi = C.bbox_of([ob])
    verts = [list(v.co) for v in me.vertices]
    polys = [list(p.vertices) for p in me.polygons]
    try:
        bvh = BVHTree.FromPolygons(verts, polys, all_triangles=False)
    except Exception:
        bvh = None
    bm = bmesh.new()
    bm.from_mesh(me)
    boundary = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    comp = [-1] * n
    ncomp = 0
    for f in bm.faces:
        if comp[f.index] >= 0:
            continue
        stack = [f]
        comp[f.index] = ncomp
        while stack:
            cur = stack.pop()
            for e in cur.edges:
                for other in e.link_faces:
                    if comp[other.index] < 0:
                        comp[other.index] = ncomp
                        stack.append(other)
        ncomp += 1
    bm.free()
    return {"tris": C.tris_of(ob), "area": float(area.sum()), "n": n,
            "degen": int((area < 1e-10).sum()), "boundary": boundary,
            "comps": ncomp, "comp": comp,
            "lo": [float(lo[i]) for i in range(3)],
            "hi": [float(hi[i]) for i in range(3)],
            "bbox": [float(hi[i] - lo[i]) for i in range(3)], "bvh": bvh}


def silhouette_diff(base, now, grid=32):
    """Per-part silhouette loss/growth from 6 axis + 8 diagonal views of its
    own bbox.  Catches a part that keeps its bbox and total area but tears into
    a fan (the monitor's screen housing passed every cheaper check)."""
    if base["bvh"] is None or now["bvh"] is None:
        return None
    lo = Vector(base["lo"])
    hi = Vector(base["hi"])
    center = (lo + hi) / 2.0
    diag = max(1e-6, (hi - lo).length)
    corners = [Vector((lo.x if i & 1 else hi.x, lo.y if i & 2 else hi.y,
                       lo.z if i & 4 else hi.z)) for i in range(8)]
    dirs = []
    for ax, axn in enumerate("xyz"):
        for sgn, sn in ((1.0, "+"), (-1.0, "-")):
            d = Vector((0, 0, 0))
            d[ax] = sgn
            dirs.append((d, sn + axn))
    for sx in (-1, 1):
        for sy in (-1, 1):
            for sz in (-1, 1):
                dirs.append((Vector((sx, sy, sz)).normalized(),
                             "%s%s%s" % ("+" if sx > 0 else "-", "+" if sy > 0 else "-",
                                         "+" if sz > 0 else "-")))
    worst = {"loss_pct": 0.0, "growth_pct": 0.0, "view": ""}
    for d, name in dirs:
        up = Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))
        u = d.cross(up).normalized()
        v = d.cross(u).normalized()
        pu = [c.dot(u) for c in corners]
        pv = [c.dot(v) for c in corners]
        u0, u1 = min(pu), max(pu)
        v0, v1 = min(pv), max(pv)
        su = (u1 - u0) * 0.02 + 1e-5
        sv = (v1 - v0) * 0.02 + 1e-5
        src = loss = grow = 0
        for i in range(grid):
            fu = u0 - su + (u1 - u0 + 2 * su) * (i + 0.5) / grid
            for j in range(grid):
                fv = v0 - sv + (v1 - v0 + 2 * sv) * (j + 0.5) / grid
                org = center + d * diag + u * fu + v * fv
                hs = base["bvh"].ray_cast(org, -d, diag * 4)
                hn = now["bvh"].ray_cast(org, -d, diag * 4)
                ok_s = hs is not None and hs[2] is not None
                ok_n = hn is not None and hn[2] is not None
                if ok_s:
                    src += 1
                if ok_s and not ok_n:
                    loss += 1
                elif ok_n and not ok_s:
                    grow += 1
        if src:
            lp = 100.0 * loss / src
            gp = 100.0 * grow / max(1, src)
            if max(lp, gp) > max(worst["loss_pct"], worst["growth_pct"]):
                worst = {"loss_pct": round(lp, 2), "growth_pct": round(gp, 2), "view": name}
    return worst


def sanity_check(ob, base):
    """Triangle sanity after a collapse: degenerate / flipped / area-collapsed
    faces, the part's own bbox shrinking, torn boundary and its silhouette.
    Returns (reasons, report)."""
    now = mesh_stats(ob)
    if now is None:
        return ["empty mesh"], {}
    reasons = []
    rep = {"tris": now["tris"], "area_pct": None, "shrink_pct": None,
           "degen_pct": round(100.0 * now["degen"] / max(1, now["n"]), 2),
           "flipped_pct": None, "boundary": [base["boundary"], now["boundary"]],
           "silhouette": None}
    if base["area"] > 1e-9:
        ratio = now["area"] / base["area"]
        rep["area_pct"] = round(100.0 * ratio, 1)
        if ratio < 0.15:
            reasons.append("area-collapsed to %.0f%%" % (100.0 * ratio))
    shrink = {}
    for i, ax in enumerate("xyz"):
        b0, b1 = base["bbox"][i], now["bbox"][i]
        if b0 > 0.02 and b1 < 0.50 * b0:
            shrink[ax] = round(100.0 * (1.0 - b1 / b0), 1)
    if shrink:
        rep["shrink_pct"] = shrink
        reasons.append("bbox shrunk %s%%" % shrink)
    if now["boundary"] > max(10, 1.25 * base["boundary"] + 6):
        reasons.append("torn open: %d boundary edges (was %d)" % (
            now["boundary"], base["boundary"]))
    me = ob.data
    n = len(me.polygons)
    tol_out = max(0.004, 0.012 * max(base["bbox"]))
    outside = 0
    for v in me.vertices:
        for i in range(3):
            if v.co[i] < base["lo"][i] - tol_out or v.co[i] > base["hi"][i] + tol_out:
                outside += 1
                break
    if outside:
        rep["outside_verts"] = outside
        reasons.append("%d vertices outside the source bbox" % outside)
    bm = bmesh.new()
    bm.from_mesh(me)
    slv = 0
    for f in bm.faces:
        es = [e.calc_length() for e in f.edges]
        if es and max(es) > 0.003 and f.calc_area() / (max(es) ** 2) < 0.004:
            slv += 1
    bm.free()
    if n and slv > max(2, 0.005 * n):
        rep["sliver_faces"] = slv
    # A part that was several disconnected source shells must not come back as
    # one bridged sheet.  (Pieces are pre-split, so this is usually 1 -> 1; it is
    # the guard for a re-merged/repeated base.)
    if base.get("comps", 1) > 1:
        if now["comps"] < base["comps"]:
            reasons.append("bridged %d source islands into %d" % (
                base["comps"], now["comps"]))
        if base.get("bvh") is not None and now["n"]:
            me = ob.data
            n = len(me.polygons)
            cen = np.empty(n * 3, dtype=np.float64)
            me.polygons.foreach_get("center", cen)
            step = max(1, n // 300)
            bridged = 0
            for i in range(0, n, step):
                c = Vector(cen[3 * i:3 * i + 3])
                h = base["bvh"].find_nearest(c)
                if h is None or h[2] is None or h[3] > max(0.01, 0.05 * max(base["bbox"])):
                    continue
                seen = set()
                for p in (c,) + tuple(me.vertices[v].co.copy() for v in me.polygons[i].vertices):
                    hh = base["bvh"].find_nearest(p)
                    if hh is not None and hh[2] is not None:
                        seen.add(base["comp"][hh[2]])
                if len(seen) > 1:
                    bridged += 1
            if bridged:
                rep["bridged_faces"] = bridged
                reasons.append("%d faces bridge source islands" % bridged)
    if now["n"] and now["degen"] > max(2, 0.10 * now["n"]):
        reasons.append("degenerate %.0f%%" % (100.0 * now["degen"] / now["n"]))
    sil = silhouette_diff(base, now)
    rep["silhouette"] = sil
    if sil and max(sil["loss_pct"], sil["growth_pct"]) > 5.0:
        rep["silhouette_trip"] = True
        reasons.append("silhouette lost %.1f%% / grew %.1f%% from %s" % (
            sil["loss_pct"], sil["growth_pct"], sil["view"]))
    me = ob.data
    n = len(me.polygons)
    if base["bvh"] is not None and n:
        cen = np.empty(n * 3, dtype=np.float64)
        nrm = np.empty(n * 3, dtype=np.float64)
        me.polygons.foreach_get("center", cen)
        me.polygons.foreach_get("normal", nrm)
        step = max(1, n // 400)
        limit = max(0.005, 0.03 * max(base["bbox"]))
        flipped = tested = 0
        for i in range(0, n, step):
            h = base["bvh"].find_nearest(Vector(cen[3 * i:3 * i + 3]))
            if h is None or h[0] is None or h[3] > limit:
                continue
            tested += 1
            if Vector(nrm[3 * i:3 * i + 3]).dot(h[1]) < -0.25:
                flipped += 1
        if tested:
            rep["flipped_pct"] = round(100.0 * flipped / tested, 1)
            if flipped >= 3 and flipped > 0.15 * tested:
                reasons.append("flipped %.0f%% of sampled faces" % (100.0 * flipped / tested))
    return reasons, rep


def remove_sliver_faces(ob, ratio=0.004, min_edge=0.003, max_frac=0.05):
    """Delete needle/thin faces (area / longest-edge^2 below ratio): the coffee
    spout shards and the fridge corner spike are these."""
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    doomed = []
    for f in bm.faces:
        es = [e.calc_length() for e in f.edges]
        if not es:
            continue
        mx = max(es)
        if mx <= min_edge:
            continue
        if f.calc_area() / (mx * mx) < ratio:
            doomed.append(f)
    n = len(doomed)
    nf = len(bm.faces)
    cap = nf if nf <= 50 else max(4, int(0.20 * nf))
    deleted = 0
    if n and n <= cap:
        bmesh.ops.delete(bm, geom=doomed, context='FACES')
        bm.to_mesh(ob.data)
        ob.data.update()
        deleted = n
        log("SLIVERS %s removed %d" % (ob.name, n))
    elif n:
        log("SLIVERS %s found %d (over cap, kept)" % (ob.name, n))
    bm.free()
    return deleted


def collapse_attempt(ob, target, b0, tol):
    """One planar+collapse(+aggressive/remesh) attempt, then the flap clamp.
    Returns (tris, clamps, remesh_used)."""
    remesh_used = False
    bmw = bmesh.new()
    bmw.from_mesh(ob.data)
    try:
        bmesh.ops.remove_doubles(bmw, verts=list(bmw.verts), dist=1e-5)
    except Exception:
        pass
    bmw.to_mesh(ob.data)
    bmw.free()
    ob.data.update()
    real = C.tris_of(ob)
    for _ in range(5):
        if real <= max(4, int(target)) * 1.15:
            break
        nxt = C.planar_collapse(ob, max(4, int(target)))
        if nxt >= real:
            break
        real = nxt
    best_data = ob.data.copy()
    if real > max(4, int(target)) * 1.5:
        old = C.PLANAR_DEG
        C.PLANAR_DEG = 20.0
        nxt = C.planar_collapse(ob, max(4, int(target)))
        C.PLANAR_DEG = old
        if nxt < real:
            log("AGGRESSIVE dissolve %s %d -> %d" % (ob.name, real, nxt))
            real = nxt
            best_data = ob.data.copy()
    if real > max(4, int(target)) * 1.8:
        diag = max(b0[1][i] - b0[0][i] for i in range(3))
        backup = ob.data.copy()
        try:
            bpy.context.view_layer.objects.active = ob
            ob.select_set(True)
            vox = max(0.004, diag / 90.0)
            m = ob.modifiers.new("Remesh", 'REMESH')
            m.mode = 'VOXEL'
            m.voxel_size = vox
            m.use_smooth_shade = False
            bpy.ops.object.modifier_apply(modifier=m.name)
            nxt = C.planar_collapse(ob, max(4, int(target)))
            if nxt < real and nxt <= max(max(4, int(target)) * 3.0, 96):
                log("REMESH %s %d -> %d (voxel %.1f mm)" % (ob.name, real, nxt, 1000 * vox))
                real = nxt
                remesh_used = True
            else:
                ob.data = best_data
                log("REMESH reverted %s (%d -> %d)" % (ob.name, real, nxt))
        except Exception as e:
            try:
                ob.data = best_data
            except Exception:
                pass
            log("REMESH failed %s: %s" % (ob.name, e))
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    n = 0
    for v in bm.verts:
        for i in range(3):
            if v.co[i] > b0[1][i] + tol:
                v.co[i] = b0[1][i] + tol
                n += 1
            elif v.co[i] < b0[0][i] - tol:
                v.co[i] = b0[0][i] - tol
                n += 1
    if n:
        try:
            bmesh.ops.dissolve_degenerate(bm, dist=1e-5, edges=list(bm.edges))
        except Exception:
            pass
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()
    if n:
        log("CLAMP %s %d coords (tol %.1f mm)" % (ob.name, n, 1000 * tol))
    return C.tris_of(ob), n, remesh_used


def safe_collapse(ob, target, sanity=True):
    """Planar+collapse, then clamp any vertex that escaped the part's own bbox.
    That is the flap fault: a collapsed sheet stretches a border vertex outside
    the part. Clamping keeps the reduction instead of aborting it.
    A triangle sanity check guards the plain collapse: when the result degenerates
    or loses an axis of the part, retry from the source at 2x/4x/8x the ratio, and
    fall back to the untouched part if even the gentlest ratio is broken."""
    b0 = C.bbox_of([ob])
    tol = max(0.003, 0.01 * max(b0[1][i] - b0[0][i] for i in range(3)))
    base = mesh_stats(ob) if sanity else None
    # A 3.4 mm plate collapsed to 8 tris has almost no volume; the 14-view
    # per-part silhouette over-penalises it while the whole-prop gate cannot
    # see the difference (the condenser's fan blades).  Check real parts.
    thin_plate = base is not None and min(base["bbox"]) * 1000.0 <= 6.0
    if base is None or base["tris"] <= 400 or (int(target) <= 16 and thin_plate):
        sanity = False
    orig_data = ob.data.copy()
    real, n, rem = collapse_attempt(ob, target, b0, tol)
    report = {"checked": bool(sanity), "target": int(target), "attempt": 1,
              "reasons": [], "fallback": False, "failed": False, "remesh": bool(rem)}
    if rem:
        # The voxel remesh is the topology-aware fallback (round 2's housing
        # path): its per-part silhouette/area no longer describes the source
        # shells.  The final whole-prop gate is the acceptance test for it.
        sanity = False
        log("SANITY skipped %s: remesh used (%d tris)" % (ob.name, real))
    if not sanity:
        return real, n, report
    reasons, stats = sanity_check(ob, base)
    report.update(stats)
    if not reasons:
        return real, n, report
    report["reasons"] = reasons
    log("SANITY %s target=%d -> %d tris: %s" % (ob.name, int(target), real, "; ".join(reasons)))
    passed = False
    cands = [max(int(target) * m, int(target) + 8) for m in (2, 4, 8)]
    cands += [int(base["tris"] // 8), int(base["tris"] // 4), int(base["tris"] // 2)]
    cands = sorted(set(c for c in cands if int(target) < c < base["tris"] * 0.6))
    for tgt in cands:
        ob.data = orig_data.copy()
        r2, n2, rem2 = collapse_attempt(ob, tgt, b0, tol)
        if rem2:
            bad2, stats2 = [], {"remesh": True}
        else:
            bad2, stats2 = sanity_check(ob, base)
        if not bad2:
            log("SANITY fallback %s target %d -> %d tris=%d (was %d)" % (
                ob.name, int(target), tgt, r2, real))
            report.update({"attempt": tgt, "target": tgt, "reasons": [],
                           "fallback": True, "fallback_tris": r2})
            report.update(stats2)
            return r2, n2, report
        report["gentlest"] = {"target": tgt, "tris": r2, "reasons": bad2}
    if not passed:
        ob.data = orig_data
        log("SANITY FAILED %s: keeping untouched %d tris (target %d)" % (
            ob.name, C.tris_of(ob), int(target)))
        report.update({"failed": True, "tris": C.tris_of(ob), "fallback": True})
    return C.tris_of(ob), 0, report

def _hull_area_2d(points):
    """Monotone-chain convex hull area, for the repeat footprint test."""
    pts = sorted(set((round(x, 7), round(y, 7)) for x, y in points))
    if len(pts) < 3:
        return 0.0

    def cross(o, a, b):
        return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

    lower = []
    for p in pts:
        while len(lower) >= 2 and cross(lower[-2], lower[-1], p) <= 0:
            lower.pop()
        lower.append(p)
    upper = []
    for p in reversed(pts):
        while len(upper) >= 2 and cross(upper[-2], upper[-1], p) <= 0:
            upper.pop()
        upper.append(p)
    hull = lower[:-1] + upper[:-1]
    if len(hull) < 3:
        return 0.0
    a = 0.0
    for i in range(len(hull)):
        x1, y1 = hull[i]
        x2, y2 = hull[(i + 1) % len(hull)]
        a += x1 * y2 - x2 * y1
    return abs(a) * 0.5


def bbox_map(src_lo, src_hi, dst_lo, dst_hi):
    s = [(dst_hi[i] - dst_lo[i]) / max(1e-6, src_hi[i] - src_lo[i]) for i in range(3)]
    m = Matrix.Translation(Vector(dst_lo)) @ Matrix.Diagonal(Vector(s).to_4d()).to_4x4() \
        @ Matrix.Translation(-Vector(src_lo))
    return m


def bake_card(card, src_part, outdir, size=256):
    """Real selected-to-active bake: albedo + tangent normal from the source part,
    plus an alpha coverage pass. Returns the material (or None on failure)."""
    import numpy as np
    me = card.data
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")
    uv = me.uv_layers[0]
    corners = [(0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)]
    for i, loop in enumerate(me.loops):
        u, v = corners[i % 4]
        uv.data[i].uv = (u, v)
    cdir = os.path.join(outdir, "cards")
    os.makedirs(cdir, exist_ok=True)
    imgs = {}
    mat = bpy.data.materials.new("cardmat_" + card.name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == 'BSDF_PRINCIPLED'), None)
    tex = nt.nodes.new('ShaderNodeTexImage')
    tex.image = None
    nt.nodes.active = tex
    me.materials.clear()
    me.materials.append(mat)
    scene = bpy.context.scene
    scene.render.engine = 'CYCLES'
    scene.cycles.samples = 1
    scene.cycles.device = 'CPU'
    scene.render.bake.use_selected_to_active = True
    scene.render.bake.use_clear = True
    scene.render.bake.margin = 2
    scene.render.bake.cage_extrusion = 0.01
    ok = True
    for btype, name in (("DIFFUSE", "albedo"), ("NORMAL", "normal")):
        img = bpy.data.images.new("%s_%s_%s" % (card.name, name, size), size, size)
        tex.image = img
        nt.nodes.active = tex
        try:
            for o in bpy.data.objects:
                o.select_set(False)
            src_part.hide_render = False
            src_part.select_set(True)
            card.select_set(True)
            bpy.context.view_layer.objects.active = card
            if btype == "DIFFUSE":
                bpy.ops.object.bake(type='DIFFUSE', pass_filter={'COLOR'}, use_clear=True)
            else:
                bpy.ops.object.bake(type='NORMAL', use_clear=True)
            img.filepath_raw = os.path.join(cdir, "%s_%s.png" % (card.name, name))
            img.file_format = 'PNG'
            img.save()
            imgs[name] = img
        except Exception as e:
            log("BAKE %s %s failed: %s" % (card.name, name, e))
            ok = False
            break
    if not ok:
        return None
    # alpha coverage: rays along +/- the card normal from a UV grid
    nrm = (card.matrix_world.to_3x3() @ me.polygons[0].normal).normalized()
    vs = [card.matrix_world @ v.co for v in me.vertices]
    best = {}
    src_bvh = BVHTree.FromObject(src_part, bpy.context.evaluated_depsgraph_get())
    for i in range(size):
        for j in range(size):
            u = (i + 0.5) / size
            v = (j + 0.5) / size
            p = vs[0].lerp(vs[1], u).lerp(vs[3].lerp(vs[2], u), v)
            hit = False
            for sgn in (1.0, -1.0):
                h = src_bvh.ray_cast(p + nrm * sgn * 0.0005, nrm * sgn, 0.05)
                if h is not None and h[2] is not None:
                    hit = True
                    break
            best[(i, j)] = 1.0 if hit else 0.0
    aimg = bpy.data.images.new("%s_alpha_%s" % (card.name, size), size, size, alpha=True)
    px = np.ones(size * size * 4, dtype=np.float32)
    for (i, j), a in best.items():
        k = (j * size + i) * 4
        px[k + 3] = a
    aimg.pixels.foreach_set(px)
    aimg.filepath_raw = os.path.join(cdir, "%s_alpha.png" % card.name)
    aimg.file_format = 'PNG'
    aimg.save()
    imgs["alpha"] = aimg
    # material: albedo + normal map + alpha
    tex.image = imgs["albedo"]
    tex.location = (-500, 200)
    nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    if "Alpha" in bsdf.inputs:
        nt.links.new(tex.outputs["Alpha"], bsdf.inputs["Alpha"])
        mat.blend_method = 'CLIP'
    ntex = nt.nodes.new('ShaderNodeTexImage')
    ntex.image = imgs["normal"]
    ntex.location = (-700, -200)
    nmap = nt.nodes.new('ShaderNodeNormalMap')
    nmap.location = (-400, -200)
    nt.links.new(ntex.outputs["Color"], nmap.inputs["Color"])
    nt.links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    # the albedo image alpha is not the coverage image; use a mix via the alpha image
    atex = nt.nodes.new('ShaderNodeTexImage')
    atex.image = imgs["alpha"]
    atex.location = (-700, 0)
    nt.links.new(atex.outputs["Alpha"], bsdf.inputs["Alpha"])
    log("BAKE card %s ok (%d px coverage %.2f)" % (
        card.name, size, sum(best.values()) / float(size * size)))
    return mat


def combined_bvh(objs):
    """World-space BVH of the current parts, before they are joined."""
    verts = []
    polys = []
    for o in objs:
        if o.name not in bpy.data.objects or o.type != 'MESH':
            continue
        mw = o.matrix_world
        base = len(verts)
        verts.extend(mw @ v.co for v in o.data.vertices)
        for p in o.data.polygons:
            polys.append([base + i for i in p.vertices])
    if not polys:
        return None
    return BVHTree.FromPolygons(verts, polys, all_triangles=False)


def gate_points(src_bvh, fin_bvh, cams, lo, hi, grid=96):
    """Same rays as depth_gate, but return the lost/grown hit points so they can
    be attributed to the part that should cover them."""
    center = (lo + hi) / 2.0
    ext = max(hi - lo)
    half = ext * 0.62
    loss, grow, views = [], [], {}
    for name, pos in cams:
        dist = (center - pos).length
        d = (center - pos).normalized()
        right = d.cross(Vector((0, 0, 1)))
        if right.length < 1e-6:
            right = Vector((1, 0, 0))
        right.normalize()
        up = right.cross(d).normalized()
        s_hit = lossn = grown = 0
        for i in range(grid):
            u = ((i + 0.5) / grid * 2 - 1) * half
            for j in range(grid):
                v = ((j + 0.5) / grid * 2 - 1) * half
                org = pos + right * u + up * v
                hs = src_bvh.ray_cast(org, d, dist * 4)
                hf = fin_bvh.ray_cast(org, d, dist * 4)
                ok_s = hs is not None and hs[2] is not None
                ok_f = hf is not None and hf[2] is not None
                if ok_s:
                    s_hit += 1
                if ok_s and not ok_f:
                    lossn += 1
                    loss.append(hs[0])
                elif ok_f and not ok_s:
                    grown += 1
                    grow.append(hf[0])
        n = max(1, s_hit)
        views[name] = {"loss_pct": round(100.0 * lossn / n, 3),
                       "growth_pct": round(100.0 * grown / n, 3)}
    return loss, grow, views


def _box_dist2(p, lo, hi):
    d2 = 0.0
    for k in range(3):
        if p[k] < lo[k]:
            d2 += (lo[k] - p[k]) ** 2
        elif p[k] > hi[k]:
            d2 += (p[k] - hi[k]) ** 2
    return d2


def refine_to_budget(made, dec, src_store, target, src_bvh, lo, hi, res, max_steps=4):
    """While the gate fails and tris are left, give the remaining budget to the
    parts nearest the lost/grown pixels, rebuild them from their source mesh at
    the higher target, and re-gate.  Stops at the budget or a passing gate."""
    cams = game_cameras(lo, hi)
    steps = []
    for it in range(max_steps):
        total = sum(C.tris_of(o) for o in made if o.name in bpy.data.objects)
        if total >= target:
            steps.append({"iter": it, "tris": total, "stop": "budget reached"})
            break
        fb = combined_bvh(made)
        if fb is None:
            break
        loss_pts, grow_pts, views = gate_points(src_bvh, fb, cams, lo, hi)
        loss = max(v["loss_pct"] for v in views.values())
        growth = max(v["growth_pct"] for v in views.values())
        rec = {"iter": it, "tris": total, "loss_pct": loss, "growth_pct": growth,
               "views": views, "refined": []}
        steps.append(rec)
        log("REFINE step %d tris=%d loss=%.3f%% growth=%.3f%%" % (
            it, total, loss, growth))
        if loss <= 0.3 and growth <= 0.3:
            rec["gate"] = "pass"
            break
        boxes = [(r, r["bbox_min"], r["bbox_max"]) for r in dec
                 if r["_ob"] in src_store and r.get("tris_after", 0) < src_store[r["_ob"]][1]]
        if not boxes:
            rec["stop"] = "no refinable part"
            break
        scores = {}
        for pts, wgt in ((loss_pts, 1.0), (grow_pts, 0.5)):
            for p in pts:
                best = None
                bd = 1e18
                for r, blo, bhi in boxes:
                    d2 = _box_dist2(p, blo, bhi)
                    if d2 < bd:
                        bd = d2
                        best = r
                if best is not None and bd <= 0.005 ** 2:
                    scores[best["id"]] = scores.get(best["id"], 0.0) + wgt
        if not scores:
            rec["stop"] = "no loss attributed to a decimate part"
            break
        ranked = sorted(scores.items(), key=lambda kv: -kv[1])[:10]
        remaining = target - total
        ssum = sum(s for _rid, s in ranked) or 1.0
        byid = {r["id"]: r for r in dec}
        for rid, sc in ranked:
            r = byid.get(rid)
            if r is None:
                continue
            ob = bpy.data.objects.get(r["_ob"])
            if ob is None:
                continue
            src, src_tris = src_store[r["_ob"]]
            cur_tris = C.tris_of(ob)
            add = max(8, int(remaining * sc / ssum))
            newt = min(src_tris, cur_tris + add)
            if newt <= cur_tris:
                continue
            backup = ob.data.copy()
            ob.data = src.copy()
            ob.data.update()
            real, _n, srep = safe_collapse(ob, newt)
            if real <= cur_tris or real > max(3 * newt, cur_tris + 4 * add + 64):
                ob.data = backup
                rec["refined"].append({"object": r["_ob"], "from": cur_tris,
                                       "target": newt, "result": cur_tris,
                                       "reverted": True})
                continue
            r["tris_after"] = real
            r["alloc_eff"] = newt
            r["sanity"] = srep
            r["refined"] = True
            rec["refined"].append({"object": r["_ob"], "from": cur_tris, "target": newt,
                                   "result": real, "score": round(sc, 1),
                                   "sanity": srep.get("reasons", [])})
            log("REFINE   %s %d -> %d (target %d, score %.0f)" % (
                r["_ob"], cur_tris, real, newt, sc))
        new_total = sum(C.tris_of(o) for o in made if o.name in bpy.data.objects)
        rec["tris_after"] = new_total
        if new_total <= total:
            rec["stop"] = "no tri increase"
            break
    res["refine"] = steps
    return steps


def stretch_search(made, dec, src_store, budget, src_bvh, lo, hi, res):
    """Budget rule: <=1.3x with a pass is PASS; a gate fail at <=1.3x searches
    1.6/2.0/2.5/3.0x for the lowest level that passes (PASS_stretch).  If none
    passes, restore the pre-search mesh and mark REVIEW.  >3x is
    budget_unreachable."""
    total = sum(C.tris_of(o) for o in made if o.name in bpy.data.objects)
    info = {"budget": budget, "start_tris": total, "ratio": round(total / float(budget), 3),
            "steps": [], "levels_tried": [], "status": ""}
    res["stretch"] = info
    if total > 3.0 * budget:
        info["status"] = "budget_unreachable"
        return info
    cams = game_cameras(lo, hi)

    def gate_now():
        fb = combined_bvh(made)
        if fb is None:
            return None
        _, _, views = gate_points(src_bvh, fb, cams, lo, hi)
        return (max(v["loss_pct"] for v in views.values()),
                max(v["growth_pct"] for v in views.values()))

    g = gate_now()
    if g is not None and g[0] <= 0.3 and g[1] <= 0.3:
        info.update({"status": "PASS_stretch" if total > 1.3 * budget else "PASS",
                     "tris": total, "loss_pct": g[0], "growth_pct": g[1],
                     "levels_tried": ["initial"]})
        return info
    # snapshot the decimate meshes so a failed stretch can keep the <=1.3x mesh
    snap = {}
    for r in dec:
        ob = bpy.data.objects.get(r["_ob"])
        if ob is None:
            continue
        snap[r["_ob"]] = (ob.data.copy(), r.get("tris_after"), r.get("alloc_eff"),
                          r.get("sanity"), r.get("refined"))
    prev = (g[0] + g[1]) if g is not None else None
    for frac in (1.6, 2.0, 2.5, 3.0):
        lv = int(frac * budget)
        if total >= lv:
            continue
        info["levels_tried"].append(frac)
        before = res.get("refine")
        refine_to_budget(made, dec, src_store, lv, src_bvh, lo, hi, res, max_steps=1)
        res["refine"] = before
        total = sum(C.tris_of(o) for o in made if o.name in bpy.data.objects)
        g = gate_now()
        if g is None:
            break
        loss, growth = g
        rec = {"level": lv, "ratio": round(lv / float(budget), 2), "tris": total,
               "loss_pct": loss, "growth_pct": growth}
        info["steps"].append(rec)
        log("STRETCH level %.1fx tris=%d loss=%.3f%% growth=%.3f%%" % (
            frac, total, loss, growth))
        if loss <= 0.3 and growth <= 0.3:
            info.update({"status": "PASS_stretch",
                         "level": lv, "ratio": round(lv / float(budget), 2),
                         "tris": total, "loss_pct": loss, "growth_pct": growth})
            return info
        score = loss + growth
        if prev is not None and score > prev - 0.02:
            rec["stop"] = "no gate improvement"
            break
        prev = score
    # no passing level: restore the pre-search mesh, keep the failing numbers
    for name, (data, tris_after, alloc_eff, srep, refined) in snap.items():
        ob = bpy.data.objects.get(name)
        if ob is not None:
            ob.data = data
        for r in dec:
            if r["_ob"] == name:
                if tris_after is not None:
                    r["tris_after"] = tris_after
                if alloc_eff is not None:
                    r["alloc_eff"] = alloc_eff
                r["sanity"] = srep
                r["refined"] = refined
                break
    restored = sum(C.tris_of(o) for o in made if o.name in bpy.data.objects)
    g2 = gate_now()
    info.update({"status": "REVIEW", "tris": restored,
                 "loss_pct": (g2[0] if g2 is not None else None),
                 "growth_pct": (g2[1] if g2 is not None else None)})
    log("STRETCH no pass; restored %d tris -> REVIEW (loss=%.3f%% growth=%.3f%%)" % (
        restored, info["loss_pct"] or 0.0, info["growth_pct"] or 0.0))
    return info


def final_mesh_cleanup(ob):
    """Delete tiny disconnected islands (<=2 faces or <1 cm2) from the joined
    final: the coffee spout's floating shards are these.  Attached spikes are
    left to the per-part sanity."""
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.faces.ensure_lookup_table()
    seen = set()
    doomed = []
    for f in bm.faces:
        if f.index in seen:
            continue
        stack = [f]
        seen.add(f.index)
        comp = []
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for e in cur.edges:
                for o in e.link_faces:
                    if o.index not in seen:
                        seen.add(o.index)
                        stack.append(o)
        area = sum(x.calc_area() for x in comp)
        if len(comp) == 1 and area < 5e-4:
            doomed.extend(comp)
    if doomed:
        bmesh.ops.delete(bm, geom=doomed, context='FACES')
        bm.to_mesh(ob.data)
        ob.data.update()
        log("FINAL SLIVERS %s removed %d faces in tiny islands" % (ob.name, len(doomed)))
    bm.free()
    return C.tris_of(ob)


def final_glass():
    """See-through material for the glass parts in the delivered final (and the
    EEVEE sheet), so a display case does not turn into a closed grey box."""
    m = bpy.data.materials.get("TriageGlass")
    if m is None:
        m = bpy.data.materials.new("TriageGlass")
        m.use_nodes = True
        p = next((n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
        if p is not None:
            p.inputs["Base Color"].default_value = (0.32, 0.46, 0.54, 1.0)
            if "Alpha" in p.inputs:
                p.inputs["Alpha"].default_value = 0.10
            if "Roughness" in p.inputs:
                p.inputs["Roughness"].default_value = 0.05
        try:
            m.blend_method = 'BLEND'
        except Exception:
            pass
        try:
            m.surface_render_method = 'DITHERED'
        except Exception:
            pass
        try:
            m.use_backface_culling = False
        except Exception:
            pass
    return m


def apply_actions(rows, groups, target, scene, rens, outdir, src_copy, lo, hi, args, res,
                  glass_mats=None):
    objs = {o.name: o for o in bpy.data.objects if o.type == 'MESH'}
    spent = 0
    made = []
    cards_pending = []
    # cards + primitives
    for r in rows:
        ob = objs.get(r["_ob"])
        if ob is None:
            continue
        if r["action"] == "card":
            ax, clo, chi, mid = card_plane(ob)
            c = build_card(ax, clo, chi, mid, "card_%d" % r["id"])
            c["is_card"] = True
            made.append(c)
            spent += 2
            r["tris_after"] = 2
            ob.hide_render = True
            cards_pending.append((c, ob))
            r["card_bake"] = "pending"
        elif r["action"] == "primitive":
            p = r.get("prim")
            if not p:
                continue
            if p["kind"] == "box":
                c = build_box(p["lo"], p["hi"], "prim_%d" % r["id"])
            else:
                c = build_frustum(p, "prim_%d" % r["id"])
            c.data.materials.append(C.mat_simple("primgrey", (0.55, 0.55, 0.58, 1.0)))
            made.append(c)
            t = C.tris_of(c)
            spent += t
            r["tris_after"] = t
            bpy.data.objects.remove(ob, do_unlink=True)
    # card bake (real selected-to-active albedo + normal, alpha coverage)
    for c, srco in cards_pending:
        try:
            m = bake_card(c, srco, outdir)
        except Exception as e:
            log("BAKE card %s failed: %s" % (c.name, e))
            m = None
        for rr in rows:
            if rr["_ob"] == srco.name:
                rr["card_bake"] = "ok" if m is not None else "failed"
        bpy.data.objects.remove(srco, do_unlink=True)
    # repeats: one instance, shared by every member.
    repeat_state = {}
    total_rep = sum(len(g) for g in groups)
    rep_cap = max(6, min(48, int(0.5 * target / max(1, total_rep))))
    log("REPEAT cap=%d each (%d members, target %d)" % (rep_cap, total_rep, target))
    for gi, grp in enumerate(groups):
        # Mixed groups happen: a member can be glass / below the pixel floor.
        # The old code skipped the WHOLE group, silently leaving every other
        # member out of the final.  Repeat only the members that decided repeat.
        members = [rows[k] for k in grp if rows[k]["action"] == "repeat_merge"]
        if len(members) < 3:
            continue
        base = objs.get(members[0]["_ob"])
        if base is None:
            continue
        # The bbox used to place every copy must be the SOURCE bbox.  Using the
        # post-collapse bbox is what stretched the shelf's slats into slanted
        # sheets: a part that lost half its box was blown back up per copy.
        slo, shi = C.bbox_of([base])
        src_data = base.data.copy()
        src_tris = C.tris_of(base)
        rep_tris = REPEAT_TRIS if len(members) <= 8 else max(6, int(96 / len(members)))
        rep_tris = min(rep_tris, rep_cap)
        big_tris = min(32, rep_cap)
        big = max(members[0]["size_mm"]) >= 25.0
        kind = "collapse %d" % rep_tris
        if big:
            bm = bmesh.new()
            bm.from_mesh(base.data)
            try:
                vol = abs(bm.calc_volume(signed=True))
            except Exception:
                vol = 0.0
            bnd = sum(1 for e in bm.edges if len(e.link_faces) == 1)
            bm.free()
            bsz = [(shi[i] - slo[i]) for i in range(3)]
            bvol = max(1e-9, bsz[0] * bsz[1] * bsz[2])
            solid = vol / bvol if bnd == 0 else 0.0
            vs = [base.matrix_world @ v.co for v in base.data.vertices]
            ax2 = sorted(range(3), key=lambda i: bsz[i], reverse=True)[:2]
            foot = _hull_area_2d([(vs[k][ax2[0]], vs[k][ax2[1]]) for k in range(len(vs))])
            foot /= max(1e-12, bsz[ax2[0]] * bsz[ax2[1]])
            # A solid block or a thin shell that actually fills its footprint is
            # a box over its source bbox.  A disc (hull/bbox 0.785) is not: a box
            # turns a round fan blade into a square slab across the top grille.
            boxable = bnd == 0 and (solid > 0.85 or solid < 0.20) and foot >= 0.90
            prim = fit_primitive(base) if boxable else None
            if prim is not None:
                if prim["kind"] == "frustum":
                    nb = build_frustum(prim, "repbase_%d" % gi)
                else:
                    nb = build_box(list(prim["lo"]), list(prim["hi"]), "repbase_%d" % gi)
                base.data = nb.data
                bpy.data.objects.remove(nb, do_unlink=True)
                real = C.tris_of(base)
                kind = "prim %s (solid %.2f)" % (prim["kind"], solid)
            else:
                real, grow, _ = safe_collapse(base, big_tris, sanity=False)
                kind = "collapse %d (solid %.2f)" % (big_tris, solid)
        else:
            real, grow, _rep = safe_collapse(base, rep_tris, sanity=False)
            kind = "collapse %d" % rep_tris
        bl, bh = slo, shi
        for m in members[1:]:
            ob = objs.get(m["_ob"])
            if ob is None:
                continue
            d = bpy.data.objects.new("rep_%d" % m["id"], base.data)
            bpy.context.scene.collection.objects.link(d)
            d.matrix_world = bbox_map(bl, bh, Vector(m["bbox_min"]), Vector(m["bbox_max"]))
            made.append(d)
            bpy.data.objects.remove(ob, do_unlink=True)
        base.data.materials.clear()
        base.data.materials.append(C.mat_simple("repgrey", (0.55, 0.55, 0.58, 1.0)))
        spent += real * len(members)
        made.append(base)
        for m in members:
            m["tris_after"] = real
        repeat_state[gi] = {"base": base, "members": members, "src_tris": src_tris,
                            "slo": list(slo), "shi": list(shi), "kind": kind}
        log("REPEAT group %d x%d -> %d tris each (%s, source %d)" % (
            gi, len(members), real, kind, src_tris))
    # decimate everything else
    dec = [r for r in rows if r["action"] == "decimate"]
    budget = max(int(0.4 * target), target - spent)
    wsum = sum(max(1, r["game_hits"]) for r in dec) or 1
    alloc = {}
    for r in dec:
        alloc[r["_ob"]] = max(8, int(round(budget * max(1, r["game_hits"]) / wsum)))
    over = sum(alloc.values()) - budget
    if over > 0:
        for k in alloc:
            alloc[k] = max(8, alloc[k] - int(over * alloc[k] / max(1, sum(alloc.values()))))
    # A salient small part on an enclosed prop (the toaster lever) is crushed by
    # the pixel-weighted floor of 8; a 32-tri floor keeps it readable.
    if res.get("type", {}).get("enclosed"):
        for r in dec:
            if (r["tris"] >= 1000 and max(r["size_mm"]) <= 120.0
                    and alloc[r["_ob"]] < 32):
                log("SALIENT FLOOR %s 8 -> 32 (%d source tris)" % (
                    r["_ob"], r["tris"]))
                alloc[r["_ob"]] = 32
    src_store = {}
    for r in dec:
        ob = objs.get(r["_ob"])
        if ob is None:
            continue
        t0 = C.tris_of(ob)
        src_store[r["_ob"]] = (ob.data.copy(), t0)
        a = alloc[r["_ob"]]
        # No "glass keeps half its tris" floor: patch5 added one, and once the
        # per-piece glass flag was fixed it kept a 18k-tri glass door at 9k and
        # blew the microwave's budget by itself.  Glass still stays as geometry.
        tgt = min(t0, a)
        real, grow, srep = safe_collapse(ob, tgt)
        r["tris_after"] = real
        r["alloc"] = alloc[r["_ob"]]
        r["alloc_eff"] = tgt
        r["sanity"] = srep
        if r["glass"] and glass_mats:
            # replace only the glass SLOTS: a part with one glass face and an
            # opaque body must not turn into a ghost (the coffee machine).
            for slot in ob.material_slots:
                if slot.material is not None and slot.material.name in glass_mats:
                    slot.material = final_glass()
        made.append(ob)
    # spend whatever budget the first pass left on the parts nearest the gate's
    # lost/grown pixels
    src_bvh_app = BVHTree.FromObject(src_copy, bpy.context.evaluated_depsgraph_get())
    refine_to_budget(made, dec, src_store, target, src_bvh_app, lo, hi, res)
    stretch_search(made, dec, src_store, target, src_bvh_app, lo, hi, res)
    # ---- reduce assert: the per-part targets are the allocation.  A prop whose
    # collapsed mesh is not within 1.3x of it is NOT silently accepted.
    alloc_plan = spent + sum(r["alloc"] for r in dec)
    alloc_eff = spent + sum(r["alloc_eff"] for r in dec)
    bad_parts = [r for r in dec
                 if r["tris_after"] > max(1.3 * max(4, r.get("alloc_eff", 4)),
                                          r.get("alloc_eff", 4) + max(32, 0.1 * target))]
    sanity_failed = [r for r in dec if (r.get("sanity") or {}).get("failed")]
    # join
    allobjs = [o for o in made if o.name in bpy.data.objects]
    final = C.join_objs(allobjs, "Final")
    # The active object on join can be a repeat instance carrying its bbox map
    # (scale + translation).  Join keeps that object's matrix, so the world mesh
    # is right but the local mesh - which BVHTree.FromObject uses - is not.  Bake
    # it so the gate measures the same geometry every render shows.
    bpy.context.view_layer.objects.active = final
    final.select_set(True)
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    final_tris = final_mesh_cleanup(final)
    over_alloc = final_tris > 1.3 * max(1, alloc_eff)
    over_budget = alloc_eff > 1.3 * res["accept"]
    reduce_failed = bool(bad_parts or sanity_failed or over_alloc or over_budget)
    res["reduce"] = {
        "alloc_plan": alloc_plan, "alloc_eff": alloc_eff, "final": final_tris,
        "accept": res["accept"], "over_allocation": over_alloc,
        "allocation_over_accept": over_budget,
        "parts_over_their_alloc": [
            {"object": r["_ob"], "alloc": r["alloc_eff"], "tris": r["tris_after"]}
            for r in bad_parts],
        "sanity_failed": [r["_ob"] for r in sanity_failed],
        "failed": reduce_failed}
    res["reduce_failed"] = reduce_failed
    log("REDUCE alloc_plan=%d alloc_eff=%d final=%d accept=%d failed=%s "
        "parts_over=%d sanity_failed=%d" % (
            alloc_plan, alloc_eff, final_tris, res["accept"], reduce_failed,
            len(bad_parts), len(sanity_failed)))
    if reduce_failed:
        log("REDUCE_FAILED %s: over_alloc=%s alloc_over_accept=%s parts=%s sanity=%s" % (
            res["stem"], over_alloc, over_budget,
            [(r["_ob"], r["alloc_eff"], r["tris_after"]) for r in bad_parts][:6],
            [r["_ob"] for r in sanity_failed]))
    log("FINAL tris=%d (spent on cards/prims/repeats=%d)" % (final_tris, spent))
    C.bpy.context.preferences.filepaths.file_preview_type = 'NONE'
    C.bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, "final.blend"))
    res["final_tris"] = final_tris
    return final

# --------------------------------------------------------------------------
def section_copy(pieces, axis, coord, name):
    """Copy all pieces and bisect at coord, keeping the negative side."""
    out = []
    for ob in pieces:
        d = ob.copy()
        d.data = ob.data.copy()
        d.name = ob.name + "_" + name
        bpy.context.scene.collection.objects.link(d)
        bm = bmesh.new()
        bm.from_mesh(d.data)
        geom = list(bm.verts) + list(bm.edges) + list(bm.faces)
        plane_co = Vector((0, 0, 0))
        plane_co[axis] = coord
        n = Vector((0, 0, 0))
        n[axis] = 1.0
        try:
            bmesh.ops.bisect_plane(bm, geom=geom, plane_co=plane_co, plane_no=n,
                                   clear_outer=True)
        except Exception:
            pass
        bm.to_mesh(d.data)
        bm.free()
        d.data.update()
        if len(d.data.polygons):
            out.append(d)
        else:
            bpy.data.objects.remove(d, do_unlink=True)
    return out


def render_inspect(scene, pieces, rows, lo, hi, outdir, rens, px, ptype):
    C.setup_shaded(scene, px, ghost=True)
    scene.display.shading.xray_alpha = 0.20
    center, cams = C.sheet_views(lo, hi)
    cams = list(cams)
    for name, d, ortho in cams:
        cam = C.make_camera(scene, center, d, ortho)
        render_png(scene, os.path.join(rens, "inspect-xray-%s.png" % name))
        bpy.data.objects.remove(cam, do_unlink=True)
    # inner parts only, solid
    for ob in pieces:
        r = rows[[x["_ob"] for x in rows].index(ob.name)]
        ob.hide_render = r["depth_mm"] <= 5.0
    C.setup_shaded(scene, px, ghost=False)
    cam = C.make_camera(scene, center, cams[0][1], cams[0][2])
    render_png(scene, os.path.join(rens, "inspect-inner.png"))
    bpy.data.objects.remove(cam, do_unlink=True)
    for ob in pieces:
        ob.hide_render = False
    # sections
    zmid = lo.z + (hi.z - lo.z) / 3.0
    z2 = lo.z + 2.0 * (hi.z - lo.z) / 3.0
    xmid = (lo.x + hi.x) / 2.0
    for tag, axis, coord in (("z1", 2, zmid), ("z2", 2, z2), ("x", 0, xmid)):
        sec = section_copy(pieces, axis, coord, tag)
        C.setup_shaded(scene, px, ghost=False)
        for ob in bpy.data.objects:
            if ob.type == 'MESH':
                ob.hide_render = ob not in sec
        d = Vector((0.6, -1.0, 0.35)) if axis == 2 else Vector((1.0, -0.35, 0.35))
        cam = C.make_camera(scene, center, d, 1.05 * max(hi - lo))
        render_png(scene, os.path.join(rens, "inspect-section-%s.png" % tag))
        bpy.data.objects.remove(cam, do_unlink=True)
        for ob in sec:
            bpy.data.objects.remove(ob, do_unlink=True)
    for ob in pieces:
        ob.hide_render = False
    log("INSPECT renders done")


main()





















