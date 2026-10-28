"""FURPIPE build stages 1-4: Brown template, fur rims, cuff extension, FurUV, olive tile.

The geometry/skinning is Brown_Leather_Jacket's fitted build-347 cell (one pinned cell per race).
Fur's authored atlas supplies the rims, the collar and the tile.  No stage reads a t5_* output.
"""
import json
import math
import os
import time
from collections import defaultdict

import bmesh
import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

from furpipe_common import RACES, boundary_loops, components, deselect_all, log, weights_of, set_weights

# Fur-only windows in the authored 2048 atlas, measured once by the T5 rule (bright / low-sat
# clusters of the trim faces).  Constants, not a read of any earlier output.
TRIM_WINDOW = {"M": (1795, 1805, 96), "F": (1795, 1805, 96)}
CUFF_WINDOW = {"M": (1040, 1710, 96), "F": (1766, 1899, 96)}
TILE_SCALE = {"M": 6.5167, "F": 5.3389}


def ordered_loops(me):
    """Boundary loops in the mesh's own edge order (basis of the T5 trim ring layout)."""
    cnt = {}
    for p in me.polygons:
        vs = list(p.vertices)
        for i in range(len(vs)):
            a, b = vs[i], vs[(i + 1) % len(vs)]
            k = (a, b) if a < b else (b, a)
            cnt[k] = cnt.get(k, 0) + 1
    bnd = [e for e, c in cnt.items() if c == 1]
    adj = {}
    for a, b in bnd:
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    seen, loops = set(), []
    for start in adj:
        if start in seen:
            continue
        loop = [start]
        seen.add(start)
        prev, cur = None, start
        while True:
            nxts = [n for n in adj[cur] if n != prev]
            if not nxts:
                break
            nxt = nxts[0]
            if nxt == start or nxt in seen:
                break
            loop.append(nxt)
            seen.add(nxt)
            prev, cur = cur, nxt
        if len(loop) >= 8:
            loops.append(loop)
    return loops


def build_template(body, rig, brown_cell, race, report):
    names = RACES[race]
    garment_name, brown_name = names[2], names[3]
    with bpy.data.libraries.load(brown_cell, link=False) as (src, dst):
        dst.objects = [brown_name]
    appended = [o for o in dst.objects if o is not None]
    assert len(appended) == 1, appended
    garment = appended[0]
    bpy.context.scene.collection.objects.link(garment)
    garment.name = garment_name
    garment.data.name = garment_name + "_MESH"
    for m in garment.modifiers:
        if m.type == "ARMATURE":
            m.object = rig
    if not [m for m in garment.modifiers if m.type == "ARMATURE"]:
        garment.modifiers.new("Armature", "ARMATURE").object = rig
    garment.parent = None
    garment.matrix_world = rig.matrix_world.copy()
    fur_mat = bpy.data.materials.get("Fur_Rimmed_Jacket_baked")
    if fur_mat is None:
        raise SystemExit("FURPIPE: authored Fur material missing from the source blend")
    body_mat = bpy.data.materials.new("Fur_Rimmed_Jacket_Body_%s" % race)
    garment.data.materials.clear()
    garment.data.materials.append(body_mat)
    garment.data.materials.append(fur_mat)
    for p in garment.data.polygons:
        p.material_index = 0
    me_faces = len(garment.data.polygons)
    report["template"] = {"cell": brown_cell, "verts": len(garment.data.vertices),
                          "faces": me_faces, "uv_layers": [l.name for l in garment.data.uv_layers]}
    log(race, "Brown template", len(garment.data.vertices), "verts", me_faces, "faces")

    mw = garment.matrix_world
    mwi = mw.inverted()
    me = garment.data
    loops = ordered_loops(me)
    gco = [mw @ v.co for v in me.vertices]
    gnrm = [mw.to_3x3().inverted().transposed() @ v.normal for v in me.vertices]

    def loop_info(loop):
        pts = [gco[i] for i in loop]
        c = sum(pts, Vector()) / len(pts)
        per = sum((pts[(k + 1) % len(pts)] - pts[k]).length for k in range(len(pts)))
        return pts, c, per

    infos = []
    for loop in loops:
        pts, c, per = loop_info(loop)
        infos.append({"ids": loop, "pts": pts, "c": c, "per": per})
    gcx = sum((p.x for p in gco), 0.0) / len(gco)
    cuffs = sorted(infos, key=lambda d: -abs(d["c"].x - gcx))[:2]
    rest = [d for d in infos if d not in cuffs]
    collar = max(rest, key=lambda d: d["c"].z)
    hem = max([d for d in rest if d is not collar], key=lambda d: d["per"])
    openings = [("collar", collar), ("hem", hem)] + [
        ("cuff_%s" % ("L" if d["c"].x > gcx else "R"), d) for d in cuffs]
    wx, wy, win = TRIM_WINDOW[race]

    trim_me = bpy.data.meshes.new(garment_name + "_TRIM_MESH")
    trim = bpy.data.objects.new(garment_name + "_TRIM", trim_me)
    bpy.context.scene.collection.objects.link(trim)
    trim.matrix_world = mw
    vco, vuv, vgroups, trim_info = [], [], [], []
    for name, d in openings:
        ids = d["ids"]
        pts = d["pts"]
        c = d["c"]
        cov_mat = np.zeros((3, 3))
        for p in pts:
            q = np.array(p - c)
            cov_mat += np.outer(q, q)
        _, vec = np.linalg.eigh(cov_mat)
        axis = Vector(vec[:, 0]).normalized()
        radial = []
        for p in pts:
            q = p - c
            r = q - axis * q.dot(axis)
            radial.append(r.normalized() if r.length > 1e-9 else Vector((1, 0, 0)))
        n = len(pts)
        s_par = [0.0]
        for k in range(1, n):
            s_par.append(s_par[-1] + (pts[k] - pts[k - 1]).length)
        total = s_par[-1] + (pts[0] - pts[-1]).length
        base0 = len(vco)
        for ri, (off_n, off_r) in enumerate([(0.004, 0.0), (0.014, 0.016), (0.006, 0.030)]):
            for k, p in enumerate(pts):
                pos = p + gnrm[ids[k]].normalized() * off_n + radial[k] * off_r
                vco.append(mwi @ pos)
                s = s_par[k] / max(total, 1e-9)
                u = (wx + 12 + ((s * 7.0) % 1.0) * 72) / 2048.0
                vv = (wy + 10 + (0.25 + 0.5 * (ri / 2.0)) * 76) / 2048.0
                vuv.append((u, vv))
                vgroups.append(ids[k])
        trim_info.append({"name": name, "loop_n": n, "perimeter_m": round(d["per"], 4),
                          "centre": [round(x, 4) for x in c], "ring_verts": 3 * n, "start": base0})
    faces = []
    for name, d in openings:
        n = len(d["ids"])
        base0 = [t for t in trim_info if t["name"] == name][0]["start"]
        for ri in range(2):
            r0 = base0 + ri * n
            r1 = base0 + (ri + 1) * n
            for k in range(n):
                k2 = (k + 1) % n
                faces.append((r0 + k, r0 + k2, r1 + k2, r1 + k))
    trim_me.from_pydata([tuple(v) for v in vco], [], faces)
    trim_me.update()
    uvl = trim_me.uv_layers.new(name="UVMap")
    for li, loop in enumerate(trim_me.loops):
        uvl.data[li].uv = vuv[loop.vertex_index]
    trim_me.materials.append(fur_mat)
    for i, vi in enumerate(vgroups):
        src = me.vertices[vi]
        for g in src.groups:
            gname = garment.vertex_groups[g.group].name
            vg = trim.vertex_groups.get(gname) or trim.vertex_groups.new(name=gname)
            vg.add([i], g.weight, "REPLACE")
    trim.modifiers.new("Armature", "ARMATURE").object = rig
    trim_me.validate(verbose=False)
    trim_me.update()
    report["rims"] = trim_info

    deselect_all()
    log(race, "pre-join v0", [round(x, 6) for x in (garment.matrix_world @ garment.data.vertices[0].co)],
        "trim v0", [round(x, 6) for x in (trim.matrix_world @ trim.data.vertices[0].co)])
    garment.select_set(True)
    trim.select_set(True)
    bpy.context.view_layer.objects.active = garment
    bpy.ops.object.join()
    garment = bpy.context.view_layer.objects.active
    garment.name = garment_name
    garment.data.name = garment_name + "_MESH"
    bpy.context.view_layer.update()
    log(race, "post-join v0", [round(x, 6) for x in (garment.matrix_world @ garment.data.vertices[0].co)])
    log(race, "joined rims ->", len(garment.data.vertices), "verts", len(garment.data.polygons), "faces")
    return garment


def polish_boundary_loops(me):
    """T5_POLISH's own loop walk (length >= 6, dict order); its vertex order is part of the cuff rims."""
    cnt = {}
    for p in me.polygons:
        vs = list(p.vertices)
        for i in range(len(vs)):
            a, b = vs[i], vs[(i + 1) % len(vs)]
            k = (a, b) if a < b else (b, a)
            cnt[k] = cnt.get(k, 0) + 1
    bnd = [e for e, c in cnt.items() if c == 1]
    adj = defaultdict(list)
    for a, b in bnd:
        adj[a].append(b)
        adj[b].append(a)
    seen, loops = set(), []
    for start in adj:
        if start in seen:
            continue
        loop, cur, prev = [start], start, None
        seen.add(start)
        while True:
            nx = [n for n in adj[cur] if n != prev]
            if not nx or nx[0] == start or nx[0] in seen:
                break
            loop.append(nx[0])
            seen.add(nx[0])
            prev, cur = cur, nx[0]
        if len(loop) >= 6:
            loops.append(loop)
    return loops


def _arm_seg_dist(rig, side, p):
    b = rig.data.bones
    pts = [rig.matrix_world @ b[side + "Arm"].head_local,
           rig.matrix_world @ b[side + "ForeArm"].head_local,
           rig.matrix_world @ b[side + "Hand"].head]
    best = 9.9
    for a, c in zip(pts[:-1], pts[1:]):
        ab = c - a
        t = max(0.0, min(1.0, (p - a).dot(ab) / max(ab.length_squared, 1e-9)))
        best = min(best, (p - (a + ab * t)).length)
    return best


def _remove_verts(ob, ids):
    bm = bmesh.new()
    bm.from_mesh(ob.data)
    bm.verts.ensure_lookup_table()
    bmesh.ops.delete(bm, geom=[bm.verts[i] for i in ids], context="VERTS")
    bm.to_mesh(ob.data)
    bm.free()
    ob.data.update()


def polish_cuffs(rig, garment, race, report):
    """Extend each short sleeve to the wrist and re-seat its fur cuff ring (T5_POLISH)."""
    me = garment.data
    mw = garment.matrix_world
    mwi = mw.inverted()
    comps = components(me)
    main_ids = set(comps[0])
    wrists = {s: rig.matrix_world @ rig.data.bones[s + "Hand"].head_local for s in ("Left", "Right")}
    cuff_trim_ids = set()
    for comp in comps[1:]:
        c = sum((mw @ me.vertices[i].co for i in comp), Vector()) / len(comp)
        dmin = min((c - w).length for w in wrists.values())
        if dmin < 0.15 and len(comp) < 120:
            cuff_trim_ids |= set(comp)
    if cuff_trim_ids:
        _remove_verts(garment, sorted(cuff_trim_ids))
    log(race, "removed old cuff trims", len(cuff_trim_ids), "->", len(garment.data.vertices))

    snap_co = [mw @ v.co for v in garment.data.vertices]
    snap_w = [weights_of(garment, i) for i in range(len(garment.data.vertices))]
    kd_snap = KDTree(len(snap_co))
    for i, p in enumerate(snap_co):
        kd_snap.insert(p, i)
    kd_snap.balance()

    def nearest_weights(p, k=3):
        acc = defaultdict(float)
        for co, idx, dist in kd_snap.find_n(p, k):
            w = 1.0 / max(dist, 1e-4)
            for name, val in snap_w[idx].items():
                acc[name] += val * w
        tot = sum(acc.values())
        return {n: v / tot for n, v in acc.items()} if tot > 0 else {}

    gco = [mw @ v.co for v in garment.data.vertices]
    gcx = sum(p.x for p in gco) / len(gco)

    def find_cuff(side, sign):
        wrist = wrists[side]
        best = None
        for lp in polish_boundary_loops(garment.data):
            if any(i not in main_ids for i in lp):
                continue
            pts = [mw @ garment.data.vertices[i].co for i in lp]
            c = sum(pts, Vector()) / len(pts)
            if (c.x - gcx) * sign <= 0:
                continue
            d = (c - wrist).length
            if best is None or d < best[0]:
                best = (d, lp, c)
        return best

    def geo_from(seed_ids, maxd):
        import heapq
        adj = defaultdict(list)
        for e in garment.data.edges:
            a, b = e.vertices
            d = (garment.data.vertices[a].co - garment.data.vertices[b].co).length
            adj[a].append((b, d))
            adj[b].append((a, d))
        dist, heap = {}, []
        for s in seed_ids:
            dist[s] = 0.0
            heap.append((0.0, s))
        heapq.heapify(heap)
        while heap:
            d, i = heapq.heappop(heap)
            if d > dist.get(i, 1e9) or d > maxd:
                continue
            for j, w in adj[i]:
                nd = d + w
                if nd < dist.get(j, 1e9) and nd <= maxd:
                    dist[j] = nd
                    heapq.heappush(heap, (nd, j))
        return dist

    trim_before, trim_after = {}, {}
    for side in ("Left", "Right"):
        sign = 1.0 if side == "Left" else -1.0
        wrist = wrists[side]
        elbow = rig.matrix_world @ rig.data.bones[side + "ForeArm"].head_local
        axis = (wrist - elbow).normalized()
        found = find_cuff(side, sign)
        if not found:
            raise SystemExit("FURPIPE: no cuff loop on %s" % side)
        _, cuff, c0 = found
        sleeve_geo = set(geo_from(cuff, 0.34).keys())
        d0 = (c0 - wrist).dot(axis)
        trim_before[side] = {"cuff_n": len(cuff), "centre": [round(x, 4) for x in c0],
                             "dist3_mm": round(1000 * (c0 - wrist).length, 1),
                             "dist_axis_mm": round(1000 * d0, 1)}
        if d0 > 0.008:
            raise SystemExit("FURPIPE: sleeve runs past the wrist on %s (%0.1f mm); the recorded "
                             "recipe only extends a short sleeve" % (side, 1000 * d0))
        if d0 < -0.008:
            delta = -d0 - 0.002
            band = 0.12
            for v in garment.data.vertices:
                wp = mw @ v.co
                if v.index not in sleeve_geo:
                    continue
                if _arm_seg_dist(rig, side, wp) > 0.20:
                    continue
                proj = (wp - wrist).dot(axis)
                if proj < d0 - band:
                    continue
                w = min(max((proj - (d0 - band)) / band, 0.0), 1.0)
                w = w * w
                v.co = mwi @ (wp + axis * (delta * w))
            for idx in cuff:
                wp = mw @ garment.data.vertices[idx].co
                d = (wp - wrist).dot(axis)
                garment.data.vertices[idx].co = mwi @ (wp - axis * d)
            garment.data.update()
        found2 = find_cuff(side, sign)
        _, cuff2, c1 = found2
        trim_after[side] = {"cuff_n": len(cuff2), "centre": [round(x, 4) for x in c1],
                            "dist3_mm": round(1000 * (c1 - wrist).length, 1),
                            "dist_axis_mm": round(1000 * (c1 - wrist).dot(axis), 1)}
    main_ids = set(components(garment.data)[0])
    report["sleeve_trim"] = {"before": trim_before, "after": trim_after}

    loops = polish_boundary_loops(garment.data)
    main_pts = [mw @ v.co for v in garment.data.vertices]
    gcx = sum(p.x for p in main_pts) / len(main_pts)
    cuff_loops = {}
    for side in ("Left", "Right"):
        sign = 1.0 if side == "Left" else -1.0
        cand = []
        for lp in loops:
            if any(i not in main_ids for i in lp):
                continue
            pts = [mw @ garment.data.vertices[i].co for i in lp]
            c = sum(pts, Vector()) / len(pts)
            if (c.x - gcx) * sign <= 0:
                continue
            cand.append(((c - wrists[side]).length, lp, c))
        if cand:
            _, lp, c = min(cand, key=lambda t: t[0])
            cuff_loops[side] = (lp, c)
    wx, wy, win = CUFF_WINDOW[race]
    fur_mat = bpy.data.materials["Fur_Rimmed_Jacket_baked"]
    trim_me = bpy.data.meshes.new("FURPIPE_CUFFTRIM_MESH")
    trim = bpy.data.objects.new("FURPIPE_CUFFTRIM", trim_me)
    bpy.context.scene.collection.objects.link(trim)
    trim.matrix_world = mw
    vco2, vuv2, vw2, rings = [], [], [], []
    gnrm = [mw.to_3x3().inverted().transposed() @ v.normal for v in garment.data.vertices]
    for side, (lp, c) in cuff_loops.items():
        pts = [mw @ garment.data.vertices[i].co for i in lp]
        covm = np.zeros((3, 3))
        for p in pts:
            q = np.array(p - c)
            covm += np.outer(q, q)
        _, vv = np.linalg.eigh(covm)
        axis = Vector(vv[:, 0]).normalized()
        radial = []
        for p in pts:
            q = p - c
            r = q - axis * q.dot(axis)
            radial.append(r.normalized() if r.length > 1e-9 else Vector((1, 0, 0)))
        n = len(pts)
        s_par = [0.0]
        for k in range(1, n):
            s_par.append(s_par[-1] + (pts[k] - pts[k - 1]).length)
        total = s_par[-1] + (pts[0] - pts[-1]).length
        base0 = len(vco2)
        for ri, (off_n, off_r) in enumerate([(0.004, 0.0), (0.014, 0.016), (0.006, 0.030)]):
            for k, p in enumerate(pts):
                pos = p + gnrm[lp[k]].normalized() * off_n + radial[k] * off_r
                vco2.append(mwi @ pos)
                ss = s_par[k] / max(total, 1e-9)
                u = (wx + 12 + ((ss * 7.0) % 1.0) * 72) / 2048.0
                vvv = (wy + 10 + (0.25 + 0.5 * (ri / 2.0)) * 76) / 2048.0
                vuv2.append((u, vvv))
                vw2.append(lp[k])
        rings.append({"side": side, "n": n, "start": base0, "centre": [round(x, 4) for x in c]})
    faces2 = []
    for r in rings:
        n, b0 = r["n"], r["start"]
        for ri in range(2):
            a0, a1 = b0 + ri * n, b0 + (ri + 1) * n
            for k in range(n):
                k2 = (k + 1) % n
                faces2.append((a0 + k, a0 + k2, a1 + k2, a1 + k))
    trim_me.from_pydata([tuple(p) for p in vco2], [], faces2)
    trim_me.update()
    uvl2 = trim_me.uv_layers.new(name="UVMap")
    for li, loop in enumerate(trim_me.loops):
        uvl2.data[li].uv = vuv2[loop.vertex_index]
    trim_me.materials.append(fur_mat)
    for i, vi in enumerate(vw2):
        src = garment.data.vertices[vi]
        for g in src.groups:
            name = garment.vertex_groups[g.group].name
            vg = trim.vertex_groups.get(name) or trim.vertex_groups.new(name=name)
            vg.add([i], g.weight, "REPLACE")
    trim.modifiers.new("Armature", "ARMATURE").object = rig
    trim_me.validate(verbose=False)
    trim_me.update()
    report["cuff_rims"] = rings
    deselect_all()
    garment.select_set(True)
    trim.select_set(True)
    bpy.context.view_layer.objects.active = garment
    bpy.ops.object.join()
    garment = bpy.context.view_layer.objects.active
    garment.name = RACES[race][2]
    garment.data.name = RACES[race][2] + "_MESH"
    bpy.context.view_layer.update()
    log(race, "polished cuffs ->", len(garment.data.vertices), "verts", len(garment.data.polygons), "faces")
    return garment
