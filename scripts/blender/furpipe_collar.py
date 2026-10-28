"""FURPIPE open collar: T5_COLLAR2's swept fur roll on the jacket's own neckline.

Open front V, 25 stations x 12 sections, two rounded cap rings + apex per end, taper to 60 %,
index-paired mirror symmetrisation, 4.5 mm neck/jaw clearance, Neck/Spine-chain weights only.
Built through bmesh so every kept vertex stays bit-identical.
"""
import math
from collections import defaultdict

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

from furpipe_common import boundary_loops, components, ev_mesh, log, set_pose

NPHI = 12
NST = 25
NCAP = 2
TARGET = 0.0045
TARGET_MIN = 0.0035
GNAMES = ["Neck", "NeckAdjust", "Spine", "Spine1", "Spine1Adjust"]


def _smoothstep(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3.0 - 2.0 * x)


def build_open_collar(body, rig, garment, race, tile_positions, report):
    G = garment
    me = G.data
    if rig.animation_data:
        rig.animation_data_clear()
    set_pose(rig, 0)
    gmw = G.matrix_world.copy()
    mwi = gmw.inverted()
    mw3 = gmw.to_3x3()
    bp, bt, _ = ev_mesh(body)
    BODY_BVH = BVHTree.FromPolygons([tuple(p) for p in bp], bt)
    HEAD = rig.matrix_world @ rig.data.bones["Head"].head_local
    MAND = rig.matrix_world @ rig.data.bones["Mandible"].head_local
    NECK = rig.matrix_world @ rig.data.bones["Neck"].head_local
    FRONT = -1.0 if MAND.y < HEAD.y else 1.0
    AX, AY = NECK.x, NECK.y
    comps = components(me)
    MAIN = set(comps[0])
    N_KEEP = len(me.vertices)
    if len(MAIN) != 847:
        raise SystemExit("FURPIPE: expected the 847-vertex jacket body, got %d" % len(MAIN))

    def signed(bvh, p, radius=1.0):
        loc, nor, idx, d = bvh.find_nearest(p, radius)
        if loc is None:
            return 9.9, None, None
        return (p - loc).dot(nor), nor, loc

    loops = boundary_loops(me)
    cands = []
    for lp in loops:
        if any(i not in MAIN for i in lp):
            continue
        c = sum((gmw @ me.vertices[i].co for i in lp), Vector()) / len(lp)
        cands.append((c.z, lp, c))
    cands.sort(key=lambda t: -t[0])
    _, NL, NC = cands[0]
    samples = []
    for i in NL:
        p = gmw @ me.vertices[i].co
        dx, dy = p.x - AX, p.y - AY
        phi = math.atan2(dx, FRONT * dy) % (2 * math.pi)
        samples.append((phi, p.z, math.hypot(dx, dy), i))
    phis = [s[0] for s in samples]
    half_span = 0.5 * (min(phis) + (2 * math.pi - max(phis)))
    report["neckline"] = {"n": len(NL), "phi_min": round(min(phis), 4), "phi_max": round(max(phis), 4),
                          "gap_deg": round(math.degrees(half_span), 2), "centre": [round(x, 5) for x in NC]}

    def interp(phi, window=0.55):
        vals_z, vals_r, wsum = 0.0, 0.0, 0.0
        for target in (phi, (2 * math.pi - phi) % (2 * math.pi)):
            for ph, z, r, _ in samples:
                d = abs((ph - target + math.pi) % (2 * math.pi) - math.pi)
                if d < window:
                    w = 1.0 - d / window
                    vals_z += w * z
                    vals_r += w * r
                    wsum += w
        if wsum < 1e-9:
            ph, z, r, _ = min(samples, key=lambda s: abs((s[0] - phi + math.pi) % (2 * math.pi) - math.pi))
            return z, r
        return vals_z / wsum, vals_r / wsum

    phi_end = 2 * math.pi - half_span
    phis_s = [half_span + (phi_end - half_span) * i / (NST - 1) for i in range(NST)]
    taper = []
    for i in range(NST):
        u = min(i, NST - 1 - i) / (NST - 1)
        taper.append(0.6 + 0.4 * _smoothstep(u / 0.24))
    seam = [(ph, *interp(ph)) for ph in phis_s]
    for _ in range(2):
        zz = [s[1] for s in seam]
        rr = [s[2] for s in seam]
        seam = [(seam[i][0],
                 0.25 * zz[i - 1] + 0.5 * zz[i] + 0.25 * zz[(i + 1) % NST] if 0 < i < NST - 1 else zz[i],
                 0.25 * rr[i - 1] + 0.5 * rr[i] + 0.25 * rr[(i + 1) % NST] if 0 < i < NST - 1 else rr[i])
                for i in range(NST)]
    A_FULL, B_FULL = 0.0225, 0.030

    def station_geom(i):
        ph, z, r = seam[i]
        er = Vector((math.sin(ph), FRONT * math.cos(ph), 0.0))
        er.normalize()
        a = A_FULL * taper[i]
        b = B_FULL * taper[i]
        br = 0.0
        for dz in (-0.015, 0.0, 0.015, 0.030):
            hit = BODY_BVH.ray_cast(Vector((AX, AY, z + dz)), er, 0.35)
            if hit[0] is not None:
                br = max(br, hit[3])
        crad = (br + TARGET + a) if br > 1e-6 else (r + a + 0.002)
        C = Vector((AX, AY, 0.0)) + er * crad
        C.z = z + 0.45 * b
        return C, C.copy(), Vector((0, 0, 1)), er, Vector((0, 0, 1)), a, b

    centers0 = []
    radii = []
    for i in range(NST):
        C, C0, T, er, ev, a, b = station_geom(i)
        centers0.append(C0)
        radii.append((a, b))
    frames = []
    for i in range(NST):
        if i == 0:
            T = (centers0[1] - centers0[0]).normalized()
        elif i == NST - 1:
            T = (centers0[-1] - centers0[-2]).normalized()
        else:
            T = (centers0[i + 1] - centers0[i - 1]).normalized()
        er = centers0[i] - Vector((AX, AY, centers0[i].z))
        er.z = 0.0
        er.normalize()
        er = (er - T * er.dot(T)).normalized()
        ev = (Vector((0, 0, 1)) - T * T.z).normalized()
        frames.append((T, er, ev))

    def section_pts(C, er, ev, a, b):
        return [C + er * (a * math.cos(2 * math.pi * j / NPHI)) +
                ev * (b * math.sin(2 * math.pi * j / NPHI)) for j in range(NPHI)]

    offsets = [Vector((0, 0, 0)) for _ in range(NST)]

    def solve_station(i):
        C = centers0[i] + offsets[i]
        T, er, ev = frames[i]
        a, b = radii[i]
        for _ in range(25):
            pts = section_pts(C, er, ev, a, b)
            worst, wn = 9.9, None
            for p in pts:
                s, n, loc = signed(BODY_BVH, p, 1.0)
                if s < worst:
                    worst, wn = s, n
            if worst >= TARGET:
                break
            n = wn if wn is not None else er
            n2 = er * n.dot(er) + ev * n.dot(ev)
            if n2.length < 1e-6:
                n2 = er
            n2.normalize()
            C = C + n2 * (TARGET - worst + 0.0002)
        return C

    centers = [solve_station(i) for i in range(NST)]
    for _ in range(8):
        new = [c.copy() for c in centers]
        for i in range(NST):
            j = NST - 1 - i
            if j < i:
                continue
            mi = Vector((2 * AX - centers[j].x, centers[j].y, centers[j].z))
            avg = 0.5 * (centers[i] + mi)
            new[i] = avg
            new[j] = Vector((2 * AX - avg.x, avg.y, avg.z))
        centers = new
        for i in range(NST):
            j = NST - 1 - i
            if j < i:
                continue
            T, er, ev = frames[i]
            a, b = radii[i]
            pts_i = section_pts(centers[i], er, ev, a, b)
            pts_j = section_pts(centers[j], frames[j][1], frames[j][2], a, b)
            wi = min(signed(BODY_BVH, p, 1.0)[0] for p in pts_i)
            wj = min(signed(BODY_BVH, p, 1.0)[0] for p in pts_j)
            worst = min(wi, wj)
            if worst < TARGET:
                d = TARGET - worst + 0.0002
                ni = er if wi <= wj else frames[j][1]
                centers[i] = centers[i] + ni * d
                centers[j] = Vector((2 * AX - centers[i].x, centers[i].y, centers[i].z))
    for i in range(NST):
        if i == 0:
            T = (centers[1] - centers[0]).normalized()
        elif i == NST - 1:
            T = (centers[-1] - centers[-2]).normalized()
        else:
            T = (centers[i + 1] - centers[i - 1]).normalized()
        er = centers[i] - Vector((AX, AY, centers[i].z))
        er.z = 0.0
        er.normalize()
        er = (er - T * er.dot(T)).normalized()
        ev = (Vector((0, 0, 1)) - T * T.z).normalized()
        frames[i] = (T, er, ev)

    verts_w, meta = [], []
    for i in range(NST):
        C = centers[i]
        T, er, ev = frames[i]
        a, b = radii[i]
        for j, p in enumerate(section_pts(C, er, ev, a, b)):
            verts_w.append(p)
            meta.append(("s", i, j))
    cap_len = 0.42 * radii[-1][1]
    for side, iend in (("start", 0), ("end", NST - 1)):
        C = centers[iend]
        T, er, ev = frames[iend]
        a, b = radii[iend]
        d = -T if side == "start" else T
        for k in range(1, NCAP + 1):
            t = k / (NCAP + 1.0)
            sc = math.sqrt(max(0.0, 1.0 - t * t))
            Ck = C + d * (cap_len * t)
            for j, p in enumerate(section_pts(Ck, er, ev, a * sc, b * sc)):
                verts_w.append(p)
                meta.append(("c" + side[0], iend, j, k))
        verts_w.append(C + d * cap_len)
        meta.append(("a" + side[0], iend, -1, NCAP + 1))

    PAIR = {}
    idx_station, start_ring, end_ring = {}, {}, {}
    start_apex = end_apex = None
    for vi, m in enumerate(meta):
        if m[0] == "s":
            idx_station[(m[1], m[2])] = vi
        elif m[0] == "cs":
            start_ring[(m[3], m[2])] = vi
        elif m[0] == "ce":
            end_ring[(m[3], m[2])] = vi
        elif m[0] == "as":
            start_apex = vi
        elif m[0] == "ae":
            end_apex = vi
    for i in range(NST):
        for j in range(NPHI):
            PAIR[idx_station[(i, j)]] = idx_station[(NST - 1 - i, j)]
    for k in range(1, NCAP + 1):
        for j in range(NPHI):
            PAIR[start_ring[(k, j)]] = end_ring[(k, j)]
    PAIR[start_apex] = end_apex

    def mirror(p):
        return Vector((2 * AX - p.x, p.y, p.z))

    def symmetrise():
        for a, b in PAIR.items():
            if b <= a:
                continue
            avg = 0.5 * (verts_w[a] + mirror(verts_w[b]))
            verts_w[a] = avg
            verts_w[b] = mirror(avg)

    for it in range(40):
        moved = 0
        for vi in range(len(verts_w)):
            s, nor, loc = signed(BODY_BVH, verts_w[vi], 1.0)
            if s < TARGET and nor is not None:
                verts_w[vi] = verts_w[vi] + nor * (TARGET - s + 0.0001)
                moved += 1
        symmetrise()
        worst = min(signed(BODY_BVH, p, 1.0)[0] for p in verts_w)
        if it % 5 == 0:
            log(race, "collar clear it", it, "moved", moved, "worst mm", round(1000 * worst, 2))
        if worst >= TARGET_MIN and moved == 0:
            break
    symmetrise()

    faces = []
    for i in range(NST - 1):
        for j in range(NPHI):
            j2 = (j + 1) % NPHI
            faces.append((i * NPHI + j, i * NPHI + j2, (i + 1) * NPHI + j2, (i + 1) * NPHI + j))
    off = NST * NPHI
    for side in ("s", "e"):
        iend = 0 if side == "s" else NST - 1
        rings = []
        for k in range(1, NCAP + 1):
            rings.append(off)
            off += NPHI
        apex = off
        off += 1
        base = iend * NPHI
        for j in range(NPHI):
            j2 = (j + 1) % NPHI
            a, b = base + j, base + j2
            c, d = rings[0] + j, rings[0] + j2
            faces.append((a, b, d, c) if side == "e" else (a, c, d, b))
        for k in range(len(rings) - 1):
            r0, r1 = rings[k], rings[k + 1]
            for j in range(NPHI):
                j2 = (j + 1) % NPHI
                faces.append((r0 + j, r0 + j2, r1 + j2, r1 + j) if side == "e"
                             else (r0 + j, r1 + j, r1 + j2, r0 + j2))
        last = rings[-1]
        for j in range(NPHI):
            j2 = (j + 1) % NPHI
            faces.append((last + j, last + j2, apex) if side == "e" else (last + j, apex, last + j2))

    base_img = None
    for m in me.materials:
        if m and m.use_nodes:
            for nd in m.node_tree.nodes:
                if nd.type == "TEX_IMAGE" and nd.image and "basecolor" in nd.image.name.lower():
                    base_img = nd.image
    if base_img is None:
        raise SystemExit("FURPIPE: collar atlas not found")
    iw, ih = base_img.size
    WU0, WV0, WIN = 1040.0 / iw, 1710.0 / ih, 96.0 / iw
    arc = [0.0]
    for i in range(1, NST):
        arc.append(arc[-1] + (centers[i] - centers[i - 1]).length)
    total = max(arc[-1], 1e-9)
    tiles = 5.0
    section_uv_v = [0.12 + 0.76 * (j / NPHI) for j in range(NPHI)]
    vert_uv = [None] * len(verts_w)
    for vi, m in enumerate(meta):
        s = arc[m[1]] / total
        v = section_uv_v[m[2]] if m[0] in ("s", "cs", "ce") else 0.5
        u = WU0 + ((s * tiles) % 1.0) * WIN
        vert_uv[vi] = (u, WV0 + (0.12 + 0.76 * v) * WIN)
    zlo = min(p.z for p in verts_w)
    zhi = max(p.z for p in verts_w)
    vert_w = []
    for p in verts_w:
        t = min(max((p.z - zlo) / max(zhi - zlo, 1e-9), 0.0), 1.0)
        wd = {"Neck": 0.50 * t, "NeckAdjust": 0.50 * t, "Spine1": 0.40 * (1 - t),
              "Spine1Adjust": 0.40 * (1 - t), "Spine": 0.20 * (1 - t)}
        items = sorted(((k, v) for k, v in wd.items() if v > 1e-6), key=lambda kv: -kv[1])[:4]
        tot = sum(v for _, v in items)
        vert_w.append({nm: w / tot for nm, w in items})

    restore = {"applied": False}
    if race == "M":
        adj = defaultdict(set)
        for e in me.edges:
            a, b = e.vertices
            adj[a].add(b)
            adj[b].add(a)
        ring = set(NL)
        for _ in range(2):
            ring |= {j for i in list(ring) for j in adj[i]}
        region = set()
        for i in ring:
            p = gmw @ me.vertices[i].co
            if p.z > (NC.z - 0.04) and FRONT * (p.y - AY) > -0.03:
                region.add(i)

        def world_delta(i):
            d = Vector(me.vertices[i].co) - Vector(tile_positions[i])
            return (mw3 @ d).length

        cand_verts = {i for i in region if world_delta(i) > 1e-9}
        cand_faces = [p for p in me.polygons
                      if all(i in region for i in p.vertices) and any(i in cand_verts for i in p.vertices)]

        def face_clean(vs, pts):
            n = len(vs)
            sam = [pts[i] for i in vs]
            for k in range(n):
                sam.append((pts[vs[k]] + pts[vs[(k + 1) % n]]) * 0.5)
            sam.append(sum((pts[i] for i in vs), Vector()) / n)
            if n == 4:
                for u, v in ((0.25, 0.25), (0.75, 0.25), (0.75, 0.75), (0.25, 0.75)):
                    sam.append(pts[vs[0]] * ((1 - u) * (1 - v)) + pts[vs[1]] * (u * (1 - v)) +
                               pts[vs[2]] * (u * v) + pts[vs[3]] * ((1 - u) * v))
            for p in sam:
                s, _, _ = signed(BODY_BVH, p, 1.0)
                if s < -1e-5:
                    return False
            return True

        cur_world = {i: gmw @ me.vertices[i].co for i in range(len(me.vertices))}
        restored = set()
        for p in cand_faces:
            pts = {i: (gmw @ Vector(tile_positions[i])) for i in p.vertices}
            if face_clean(list(p.vertices), pts):
                restored |= set(p.vertices)
        maxmove = 0.0
        for i in restored:
            maxmove = max(maxmove, (cur_world[i] - gmw @ Vector(tile_positions[i])).length)
            me.vertices[i].co = Vector(tile_positions[i])
        me.update()
        bpy.context.view_layer.update()
        restore = {"applied": True, "region_verts": len(region), "differing_verts": len(cand_verts),
                   "candidate_faces": len(cand_faces), "restored_verts": len(restored),
                   "restored_max_move_mm": round(1000 * maxmove, 3), "restored_ids": sorted(restored)}
        log(race, "restore", restore)

    # T5_COLLAR2's delivered vertex order runs from the end apex back to the start station.  The
    # geometry above is built start-to-end; reverse the index space (and the face winding) so the
    # delivered collar indices, weights and UVs sit on the same vertices as the recorded cell.
    nv = len(verts_w)
    verts_w = verts_w[::-1]
    vert_uv = vert_uv[::-1]
    vert_w = vert_w[::-1]
    faces = [tuple(nv - 1 - i for i in reversed(f)) for f in faces]

    old_faces = 0
    for nm in GNAMES:
        if nm not in G.vertex_groups:
            G.vertex_groups.new(name=nm)
    gidx = {vg.name: vg.index for vg in G.vertex_groups}
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    bm.verts.index_update()
    if len(bm.verts) != N_KEEP:
        raise SystemExit("FURPIPE: kept vertex count changed")
    deform = bm.verts.layers.deform.verify()
    uvl = {nm: bm.loops.layers.uv[nm] for nm in ("UVMap", "UVTile", "FurUV")}
    new_bv = []
    for p in verts_w:
        new_bv.append(bm.verts.new(mwi @ p))
    bm.verts.index_update()
    bvi = {v: i for i, v in enumerate(new_bv)}
    for i, v in enumerate(new_bv):
        for nm, w in vert_w[i].items():
            v[deform][gidx[nm]] = w
    new_faces = []
    for f in faces:
        bf = bm.faces.new([new_bv[i] for i in f])
        bf.material_index = 1
        bf.smooth = True
        new_faces.append(bf)
        for lp in bf.loops:
            uv = vert_uv[bvi[lp.vert]]
            lp[uvl["UVMap"]].uv = uv
            lp[uvl["UVTile"]].uv = (0.0, 0.0)
            lp[uvl["FurUV"]].uv = (0.0, 0.0)
    bmesh.ops.recalc_face_normals(bm, faces=new_faces)
    bm.to_mesh(me)
    bm.free()
    me.update()
    bpy.context.view_layer.update()
    log(race, "order verts_w0", [round(x, 4) for x in verts_w[0]],
        "mesh_first", [round(x, 4) for x in (gmw @ me.vertices[N_KEEP].co)],
        "verts_wlast", [round(x, 4) for x in verts_w[-1]],
        "mesh_last", [round(x, 4) for x in (gmw @ me.vertices[-1].co)])
    report["collar"] = {"verts": len(verts_w), "faces": len(faces), "z": [round(zlo, 4), round(zhi, 4)],
                        "gap_deg": round(math.degrees(half_span), 2), "open": True,
                        "stations": NST, "sections": NPHI, "cap_rings": NCAP,
                        "restore_m": restore, "final_verts": len(me.vertices),
                        "final_faces": len(me.polygons)}
    log(race, "open collar built", len(verts_w), "verts", len(faces), "faces")
    return G
