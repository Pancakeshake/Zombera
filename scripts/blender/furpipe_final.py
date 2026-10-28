"""FURPIPE final: T5_FINAL's collar caps + dense body-through push, then the weight defect fix.

Positions first (the T5_FINAL recipe, unchanged), then the M vertex-8 class of defect: a vertex
whose dominant bone appears in none of its 1-ring neighbours gets its ring's blended weights.
"""
import math
from collections import defaultdict

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

from furpipe_common import ev_mesh, log, set_pose, weight_stats

NST, NPHI, NCAP = 25, 12, 2


def _samples(vs, pts):
    n = len(vs)
    out = [pts[i] for i in vs]
    for k in range(n):
        out.append((pts[vs[k]] + pts[vs[(k + 1) % n]]) * 0.5)
    out.append(sum((pts[i] for i in vs), Vector()) / n)
    if n == 3:
        for i in range(1, 4):
            for j in range(1, 4 - i):
                k = 3 - i - j
                if k >= 0:
                    out.append(pts[vs[0]] * (i / 3.0) + pts[vs[1]] * (j / 3.0) + pts[vs[2]] * (k / 3.0))
    elif n == 4:
        for i in range(1, 4):
            for j in range(1, 4):
                u, v = i / 4.0, j / 4.0
                out.append(pts[vs[0]] * ((1 - u) * (1 - v)) + pts[vs[1]] * (u * (1 - v)) +
                           pts[vs[2]] * (u * v) + pts[vs[3]] * ((1 - u) * v))
    return out


def _dense_bad(gp, gt, bvh, thresh=-1e-5):
    bad = {}
    for fi, f in enumerate(gt):
        best = (0.0, None, None, None)
        for p in _samples(f, gp):
            loc, nor, bidx, d = bvh.find_nearest(p, 1.0)
            if loc is None:
                continue
            s = (p - loc).dot(nor)
            if s < best[0] - 1e-12:
                best = (s, p, nor, bidx)
        if best[0] < thresh:
            bad[fi] = best
    return bad


def _dense_report(gp, gt, bvh, tag):
    bad = _dense_bad(gp, gt, bvh)
    worst = max([-v[0] for v in bad.values()] or [0.0])
    return {"pose": tag, "bad_faces": len(bad), "pct": round(100.0 * len(bad) / max(len(gt), 1), 3),
            "worst_mm": round(1000.0 * worst, 3), "faces": sorted(bad)}


def final_fix(body, rig, garment, race, report):
    g = garment
    me = g.data
    gmw = g.matrix_world.copy()
    gmwi = gmw.inverted()
    g3 = gmw.to_3x3()
    g3i = g3.inverted()
    mv = rig.matrix_world.to_3x3()
    mvi = mv.inverted()
    if rig.animation_data:
        rig.animation_data_clear()
    set_pose(rig, 0)
    P0w, gt, _ = ev_mesh(g)
    bp, bt, _ = ev_mesh(body)
    body0 = BVHTree.FromPolygons([tuple(p) for p in bp], bt)
    before = {}
    for lab, deg in (("rest", 0), ("up60", 60), ("down30", -30)):
        set_pose(rig, deg)
        gpp, gtt, _ = ev_mesh(g)
        bpp, btt, _ = ev_mesh(body)
        before[lab] = _dense_report(gpp, gtt, BVHTree.FromPolygons([tuple(p) for p in bpp], btt), lab)
    set_pose(rig, 0)

    adj = [set() for _ in range(len(me.vertices))]
    for e in me.edges:
        a, b = e.vertices
        adj[a].add(b)
        adj[b].add(a)
    parent = list(range(len(me.vertices)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for e in me.edges:
        a, b = find(e.vertices[0]), find(e.vertices[1])
        if a != b:
            parent[a] = b
    grp = defaultdict(list)
    for i in range(len(me.vertices)):
        grp[find(i)].append(i)
    comps = sorted(grp.values(), key=len, reverse=True)
    COLLAR = set(next(c for c in comps[1:] if 300 <= len(c) <= 400))
    if len(comps[0]) != 847 or len(COLLAR) != 350:
        raise SystemExit("FURPIPE: unexpected final components %s" % [len(c) for c in comps])
    CL = sorted(COLLAR)
    CL0 = CL[0]
    cl_adj = {i: set() for i in CL}
    for e in me.edges:
        a, b = e.vertices
        if a in COLLAR and b in COLLAR:
            cl_adj[a].add(b)
            cl_adj[b].add(a)
    apexes = sorted(i for i in CL if len(cl_adj[i]) == NPHI)

    def rings_from(apex):
        r2 = sorted(cl_adj[apex])
        r1 = sorted({n for x in r2 for n in cl_adj[x]} - set(r2) - {apex})
        r0 = sorted({n for x in r1 for n in cl_adj[x]} - set(r1) - set(r2) - {apex})
        chain = [r0]
        prev, cur = r1, r0
        while len(chain) < NST:
            nxt = sorted({n for x in cur for n in cl_adj[x]} - set(prev) - set(cur))
            if len(nxt) != NPHI:
                break
            chain.append(nxt)
            prev, cur = cur, nxt
        return chain, r1, r2, apex

    s_st, s_r1, s_r2, s_apex = rings_from(apexes[0])
    e_st, e_r1, e_r2, e_apex = rings_from(apexes[1])
    stations = s_st
    start = {"r1": s_r1, "r2": s_r2, "apex": s_apex}
    end = {"r1": e_r1, "r2": e_r2, "apex": e_apex}

    P = [Vector(x) for x in P0w]
    collar = sorted(COLLAR)

    def mean(ids, pts):
        return sum((pts[i] for i in ids), Vector()) / len(ids)

    Cst = [mean(stations[i], P0w) for i in range(NST)]
    axis = Vector((Cst[0].x + Cst[-1].x, Cst[0].y + Cst[-1].y, 0.0)) * 0.5
    AX, AY = axis.x, axis.y

    def mirror(p):
        return Vector((2 * AX - p.x, p.y, p.z))

    kd = KDTree(len(CL))
    for i in CL:
        kd.insert(P0w[i], i)
    kd.balance()
    PAIR = {}
    for i in CL:
        co, idx, dist = kd.find(mirror(P0w[i]))
        PAIR[i] = idx
    DROP = 0.017
    for i in range(NST):
        u = min(i, NST - 1 - i) / (NST - 1)
        x = max(0.0, min(1.0, u / 0.34))
        drop = DROP * (1.0 - x * x * (3.0 - 2.0 * x))
        if drop > 0:
            for vi in stations[i]:
                P[vi].z -= drop
    ev = Vector((0, 0, 1))
    cap_frames = {}
    for label, iend, rings in (("start", 0, start), ("end", NST - 1, end)):
        C = Cst[iend].copy()
        out = (Cst[0] - Cst[1]) if iend == 0 else (Cst[NST - 1] - Cst[NST - 2])
        out.normalize()
        er = Vector((C.x - AX, C.y - AY, 0.0))
        if er.length < 1e-9:
            er = Vector((1, 0, 0))
        er.normalize()
        er = er - out * er.dot(out)
        if er.length < 1e-9:
            er = Vector((1, 0, 0))
        er.normalize()
        up = (ev - out * out.z).normalized()
        L = 0.42 * 0.030 * 0.60
        C2 = C.copy()
        C2.z -= DROP
        tilt = (out - 0.55 * up).normalized()
        cap_frames[label] = (C2, out, er, up, L, tilt)
        axial_new = {"r1": 0.28 * L, "r2": 0.55 * L, "apex": 0.72 * L}
        scale_new = {"r1": 0.90, "r2": 0.58, "apex": 0.0}
        axial_old = {"r1": 0.3333 * L, "r2": 0.6667 * L, "apex": 1.0 * L}
        scale_old = {"r1": math.sqrt(1 - 0.3333 ** 2), "r2": math.sqrt(1 - 0.6667 ** 2), "apex": 0.0}
        for k in ("r1", "r2", "apex"):
            ids = [rings["apex"]] if k == "apex" else rings[k]
            for vi in ids:
                d = P0w[vi] - C
                ax = d.dot(out)
                rad = d - out * ax
                if k != "apex":
                    rad = rad * (scale_new[k] / scale_old[k])
                P[vi] = C2 + tilt * axial_new[k] + rad

    def symmetrise():
        for a, b in PAIR.items():
            if b <= a:
                continue
            avg = 0.5 * (P[a] + mirror(P[b]))
            P[a] = avg
            P[b] = mirror(avg)

    ct = 0.0038
    for it in range(40):
        moved = 0
        for vi in collar:
            s, nor, _ = (lambda loc, nor, idx, d: (9.9, None, None) if loc is None
                         else ((P[vi] - loc).dot(nor), nor, loc))(*body0.find_nearest(P[vi], 1.0))
            if s < ct and nor is not None:
                P[vi] = P[vi] + nor * (ct - s + 0.0001)
                moved += 1
        symmetrise()
        if moved == 0:
            break
    cap_top = max(P[i].z for i in list(start["r1"]) + list(start["r2"]) + [start["apex"]] +
                  list(end["r1"]) + list(end["r2"]) + [end["apex"]])
    mid_top = max(P[i].z for i in stations[NST // 2])
    report["collar_caps"] = {"drop_mm": 17.0, "cap_top_z": round(cap_top, 4),
                             "mid_station_top_z": round(mid_top, 4),
                             "cap_top_below_mid": bool(cap_top <= mid_top)}

    JB = {}
    for pb in rig.pose.bones:
        D = (pb.matrix @ pb.bone.matrix_local.inverted()).to_3x3()
        JB[pb.name] = np.array([list(r) for r in (mv @ D @ mvi)])
    G3a = np.array([list(r) for r in g3])
    G3ai = np.array([list(r) for r in g3i])

    def jacobian(vi):
        J = np.zeros((3, 3))
        tot = 0.0
        for gg in me.vertices[vi].groups:
            nm = g.vertex_groups[gg.group].name
            if nm in JB and gg.weight > 1e-6:
                J += JB[nm] * gg.weight
                tot += gg.weight
        if tot < 0.98:
            return None
        return G3ai @ J @ G3a

    def write_points():
        for vi in range(len(me.vertices)):
            me.vertices[vi].co = gmwi @ P[vi]
        me.update()
        bpy.context.view_layer.update()

    def solve_round(poses, cap_mm=0.040):
        set_pose(rig, 0)
        write_points()
        raw = {}
        fixed = {}
        for lab, deg in poses:
            set_pose(rig, deg)
            gp, gt2, _ = ev_mesh(g)
            bpp, btt, _ = ev_mesh(body)
            bvh = BVHTree.FromPolygons([tuple(p) for p in bpp], btt)
            bad = _dense_bad(gp, gt2, bvh)
            fixed[lab] = len(bad)
            for fi, (s, p, nor, bidx) in bad.items():
                delta = nor * (-s + 0.0015)
                for vi in gt2[fi]:
                    J = jacobian(vi)
                    if J is None:
                        continue
                    try:
                        d = Vector(np.linalg.solve(J, np.array([delta.x, delta.y, delta.z])))
                    except np.linalg.LinAlgError:
                        continue
                    if vi not in raw or d.length > raw[vi].length:
                        raw[vi] = d
        set_pose(rig, 0)
        diff = dict(raw)
        ring1 = {}
        for vi, d in raw.items():
            for j in adj[vi]:
                if j not in diff:
                    ring1[j] = ring1.get(j, Vector()) + d
        for j, d in ring1.items():
            diff[j] = d * (0.60 / max(1, len([x for x in adj[j] if x in raw])))
        ring2 = {}
        for vi, d in ring1.items():
            for j in adj[vi]:
                if j not in diff:
                    ring2[j] = ring2.get(j, Vector()) + d
        for j, d in ring2.items():
            diff[j] = d * (0.35 / max(1, len([x for x in adj[j] if x in ring1])))
        nmoved = 0
        for vi, d in diff.items():
            if (P[vi] + d - P0w[vi]).length > cap_mm:
                continue
            P[vi] = P[vi] + d
            nmoved += 1
        return fixed, nmoved

    rounds = []
    for r in range(10):
        fixed, nm = solve_round((("rest", 0),))
        write_points()
        fixed, nm2 = solve_round((("up60", 60), ("down30", -30)))
        write_points()
        counts = {}
        for lab, deg in (("rest", 0), ("up60", 60), ("down30", -30)):
            set_pose(rig, deg)
            gp, gt2, _ = ev_mesh(g)
            bpp, btt, _ = ev_mesh(body)
            counts[lab] = len(_dense_bad(gp, gt2, BVHTree.FromPolygons([tuple(p) for p in bpp], btt)))
        set_pose(rig, 0)
        rounds.append({"round": r, "faces_inside": counts, "pushed_vertices": nm})
        log(race, "final round", r, counts)
        if max(counts.values()) == 0:
            break

    band = {"applied_mm": 0.0}
    cmin = min((lambda loc, nor, idx, d: 9.9 if loc is None else (P[i] - loc).dot(nor))(
        *body0.find_nearest(P[i], 1.0)) for i in collar)
    if race == "M" and cmin > 0.0060:
        shift = min(cmin - 0.0050, 0.0025)
        for i in collar:
            d = Vector((P[i].x - AX, P[i].y - AY, 0.0))
            if d.length > 1e-9:
                P[i] -= d.normalized() * shift
        for it in range(40):
            moved = 0
            for vi in collar:
                s, nor, _ = (lambda loc, nor, idx, d: (9.9, None, None) if loc is None
                             else ((P[vi] - loc).dot(nor), nor, loc))(*body0.find_nearest(P[vi], 1.0))
                if s < 0.0035 and nor is not None:
                    P[vi] = P[vi] + nor * (0.0035 - s + 0.0001)
                    moved += 1
            symmetrise()
            if moved == 0:
                break
        band = {"applied_mm": round(1000 * shift, 3)}
    write_points()
    set_pose(rig, 0)

    after = {}
    for lab, deg in (("rest", 0), ("up60", 60), ("down30", -30)):
        set_pose(rig, deg)
        gp, gt2, _ = ev_mesh(g)
        bpp, btt, _ = ev_mesh(body)
        after[lab] = _dense_report(gp, gt2, BVHTree.FromPolygons([tuple(p) for p in bpp], btt), lab)
    set_pose(rig, 0)
    dw = [(P[i] - P0w[i]).length for i in range(len(P))]
    report["dense"] = {"before": before, "after": after, "rounds": rounds}
    report["identity"] = {"verts": len(P), "positions_changed": sum(1 for d in dw if d > 1e-7),
                          "max_move_mm": round(1000 * max(dw or [0.0]), 3),
                          "p95_move_mm": round(1000 * float(np.percentile([d for d in dw if d > 1e-7] or [0.0], 95)), 3)}
    report["collar_band"] = band
    log(race, "final dense after", {k: (v["bad_faces"], v["worst_mm"]) for k, v in after.items()})
    return g


def fix_weight_defects(garment, body, rig, race, report):
    """The measured seam defect: a near-rigid arm vertex on a mixed-dominance 1-ring.

    T5_FINAL found M vertex 8 at 99.99 % RightArmAdjust; its ring is 59 % arm / 41 % Spine, so the
    arm owns a vertex the seam does not.  The pattern scan is every vertex with >= 0.99 on one bone
    and >= 0.20 non-dominant mass in its uniform 1-ring blend; only candidates on a face the dense
    probe reports inside are changed (a weight edit must answer a measured penetration, not a
    cosmetic preference).  The new weights are the ring blend, normalised, <= 4 influences, with the
    offending bone capped at 0.50 - measured: 59.6 % still left 2 M faces at down30 (3.58 mm), 50 %
    clears all 5.  Positions are untouched.
    """
    me = garment.data
    adj = defaultdict(set)
    for e in me.edges:
        a, b = e.vertices
        adj[a].add(b)
        adj[b].add(a)

    def weights(vi):
        return {garment.vertex_groups[g.group].name: g.weight for g in me.vertices[vi].groups}

    def dense():
        out = {}
        for lab, deg in (("rest", 0), ("up60", 60), ("down30", -30)):
            set_pose(rig, deg)
            gp, gt, _ = ev_mesh(garment)
            bp, bt, _ = ev_mesh(body)
            out[lab] = _dense_bad(gp, gt, BVHTree.FromPolygons([tuple(p) for p in bp], bt))
        set_pose(rig, 0)
        return out

    before = dense()
    gp0, gt0, _ = ev_mesh(garment)
    bad_faces = {k: set(v) for k, v in before.items()}

    def pattern(i):
        own = weights(i)
        if not own:
            return None
        bone, top = max(own.items(), key=lambda kv: kv[1])
        if top < 0.99:
            return None
        ring = [j for j in adj[i] if j < len(me.vertices)]
        if not ring:
            return None
        acc = defaultdict(float)
        for j in ring:
            for name, w in weights(j).items():
                acc[name] += w / len(ring)
        tot = sum(acc.values())
        if tot <= 0:
            return None
        blend = {n: w / tot for n, w in acc.items()}
        if 1.0 - blend.get(bone, 0.0) < 0.20:
            return None
        return {"vertex": i, "dominant": bone, "own": round(top, 6),
                "ring_non_dominant": round(1.0 - blend.get(bone, 0.0), 6),
                "ring_blend": {n: round(w, 6) for n, w in blend.items()},
                "old_weights": {n: round(w, 6) for n, w in own.items()}}

    def fix(i, bone, blend):
        cap = min(blend.get(bone, 0.0), 0.50)
        rest = 1.0 - cap
        other = sum(w for n, w in blend.items() if n != bone)
        fixed = {n: (w / other) * rest for n, w in blend.items() if n != bone}
        fixed[bone] = cap
        items = sorted(fixed.items(), key=lambda kv: -kv[1])[:4]
        tot2 = sum(w for _, w in items)
        for vg in garment.vertex_groups:
            try:
                vg.remove([i])
            except Exception:
                pass
        for name, w in items:
            vg = garment.vertex_groups.get(name) or garment.vertex_groups.new(name=name)
            vg.add([i], w / tot2, "REPLACE")
        return {n: round(w / tot2, 6) for n, w in items}

    # Only vertices on a face the dense probe reports inside are candidates; they are applied by
    # coverage (most bad faces first) and the loop stops as soon as the probe is clean, so a
    # symmetric vertex that is not causing a penetration is never rewritten.
    candidates = {}
    for bad in bad_faces.values():
        for fi in bad:
            for vi in gt0[fi]:
                if vi not in candidates:
                    p = pattern(vi)
                    if p is not None:
                        candidates[vi] = p
    coverage = {vi: sum(1 for bad in bad_faces.values() for fi in bad if vi in gt0[fi])
                for vi in candidates}
    order = sorted(candidates, key=lambda vi: (-coverage[vi], vi))
    changed = []
    for vi in order:
        p = candidates[vi]
        new_weights = fix(vi, p["dominant"], p["ring_blend"])
        changed.append(dict(p, new_weights=new_weights))
        me.update()
        bpy.context.view_layer.update()
        current = dense()
        if sum(len(v) for v in current.values()) == 0:
            break
    after = dense()
    stats = weight_stats(me)
    report["weight_fix"] = {"changed": changed, "count": len(changed),
                            "pattern_candidates": [candidates[vi] for vi in sorted(candidates)],
                            "coverage": coverage, "stats": stats,
                            "before_faces": {k: len(v) for k, v in before.items()},
                            "after_faces": {k: len(v) for k, v in after.items()},
                            "rule": "own dominant >= 0.99 and ring non-dominant mass >= 0.20, on a "
                                    "dense-probe penetrating face -> ring blend, offending bone capped 0.50; "
                                    "applied by bad-face coverage until the probe is clean"}
    log(race, "weight defects fixed", len(changed), [c["vertex"] for c in changed],
        "after", {k: len(v) for k, v in after.items()})
    return report
