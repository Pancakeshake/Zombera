"""FURPIPE clearance: T5_CLEAR / T5_HOLES' penetration-only position pass, verbatim in behaviour.

A garment vertex below its rest clearance target is pushed along the body normal to a fixed point;
a face whose centre is still inside is translated by its measured deficit; a posed-only hit is
mapped back to rest through the vertex's own linear-blend-skinning Jacobian.  Positions only.
"""
from collections import defaultdict

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

from furpipe_common import components, ev_mesh, log, set_pose


def _inside(bvh, p):
    loc, nor, idx, dist = bvh.find_nearest(p, 2.0)
    if loc is None:
        return False, 0.0
    d = (p - loc).dot(nor)
    return d < 0.0, max(0.0, -d)


def clear_pass(body, rig, garment, race, rounds=10, body_mm=3.5, collar_mm=4.5,
               collar_ids=None, tag="clear"):
    collar_ids = set() if collar_ids is None else set(collar_ids)
    g = garment
    if rig.animation_data:
        rig.animation_data_clear()
    comps = components(g.data)
    MAIN = set(comps[0])

    def eval_state(deg):
        set_pose(rig, deg)
        gp, gt, _ = ev_mesh(g)
        bp, bt, _ = ev_mesh(body)
        bvh = BVHTree.FromPolygons([tuple(p) for p in bp], bt)
        flags, depth = [], []
        for f in gt:
            c = sum((gp[i] for i in f), Vector()) / len(f)
            ok, d = _inside(bvh, c)
            flags.append(ok)
            depth.append(d)
        return {"gp": gp, "gt": gt, "bp": bp, "bt": bt, "bvh": bvh, "inside": flags, "depth": depth}

    mw = g.matrix_world.copy()
    mwi = mw.inverted()
    P0, gt0, _ = ev_mesh(g)
    bp0, bt0, _ = ev_mesh(body)
    BVH0 = BVHTree.FromPolygons([tuple(p) for p in bp0], bt0)
    target = [collar_mm / 1000.0 if i in collar_ids else body_mm / 1000.0 for i in range(len(P0))]
    adj = [set() for _ in P0]
    for e in g.data.edges:
        a, b = e.vertices
        adj[a].add(b)
        adj[b].add(a)

    def signed_at(bvh, p):
        loc, nor, idx, d = bvh.find_nearest(p, 2.0)
        if loc is None:
            return 9.9, None, None
        return (p - loc).dot(nor), nor, loc

    def solve_rest(points, targets, nrounds=80):
        p = [Vector(x) for x in points]
        left = 0
        for it in range(nrounds):
            left = 0
            for i in range(len(p)):
                s, nor, _ = signed_at(BVH0, p[i])
                if s < targets[i] - 1e-6 and (p[i] - P0[i]).length < 0.040:
                    p[i] += nor * (targets[i] - s)
                    left += 1
            if left == 0:
                return p, it + 1, 0
        return p, nrounds, left

    def write_points(p):
        for i in range(len(p)):
            cur = mw @ g.data.vertices[i].co
            if (p[i] - cur).length > 1e-7:
                g.data.vertices[i].co = mwi @ p[i]
        g.data.update()
        bpy.context.view_layer.update()

    need = [max(0.0, target[i] - signed_at(BVH0, P0[i])[0]) for i in range(len(P0))]
    for ring, decay in ((1, 0.55), (2, 0.30)):
        add = [0.0] * len(need)
        for i, d in enumerate(need):
            if d <= 0:
                continue
            for j in adj[i]:
                add[j] = max(add[j], decay * d)
        for i, a in enumerate(add):
            if need[i] <= 0:
                target[i] = max(target[i], a)

    P = [Vector(p) for p in P0]
    round_log = []
    finals = None
    for rnd in range(rounds + 1):
        P, its, left = solve_rest(P, target)
        face_fixes = 0
        for _ in range(6):
            bad = []
            for f in gt0:
                c = sum((P[i] for i in f), Vector()) / len(f)
                s, nor, _ = signed_at(BVH0, c)
                if s < 0.0002:
                    bad.append((f, nor, s))
            if not bad:
                break
            for f, nor, s in bad:
                delta = nor * min(-s + 0.003, 0.030)
                for i in f:
                    if (P[i] + delta - P0[i]).length <= 0.035:
                        P[i] += delta
                face_fixes += 1
            P, its2, left = solve_rest(P, target)
        write_points(P)
        set_pose(rig, 0)
        states = {"rest": eval_state(0)}
        for name, deg in (("up60", 60), ("down30", -30)):
            states[name] = eval_state(deg)
        counts = {k: sum(v["inside"]) for k, v in states.items()}
        finals = states
        round_log.append({"round": rnd, "faces_inside": counts,
                          "face_centre_pushes": face_fixes, "solver_iterations": its,
                          "vertex_moves_left": left})
        if max(counts.values()) == 0:
            break
        for deg in (60, -30):
            sp = eval_state(deg)
            inf = [fi for fi, ok in enumerate(sp["inside"]) if ok]
            if not inf:
                continue
            Jb = {}
            m3 = rig.matrix_world.to_3x3()
            m3i = m3.inverted()
            for pb in rig.pose.bones:
                D = (pb.matrix @ pb.bone.matrix_local.inverted()).to_3x3()
                Jb[pb.name] = np.array([list(r) for r in (m3 @ D @ m3i)])
            want = {}
            for fi in inf:
                c = sum((sp["gp"][i] for i in gt0[fi]), Vector()) / len(gt0[fi])
                s, nor, _ = signed_at(sp["bvh"], c)
                if s >= 0:
                    continue
                delta_p = nor * (-s + 0.0015)
                for i in gt0[fi]:
                    J = np.zeros((3, 3))
                    tot = 0.0
                    for gg in g.data.vertices[i].groups:
                        nm = g.vertex_groups[gg.group].name
                        if nm in Jb and gg.weight > 1e-6:
                            J += Jb[nm] * gg.weight
                            tot += gg.weight
                    if tot < 0.99:
                        continue
                    try:
                        d = np.linalg.solve(J, np.array([delta_p.x, delta_p.y, delta_p.z]))
                    except np.linalg.LinAlgError:
                        continue
                    dv = Vector(d)
                    if i not in want or dv.length > want[i].length:
                        want[i] = dv
            for i, dv in want.items():
                if (P[i] + dv - P0[i]).length <= 0.040:
                    P[i] += dv
            if want:
                P, its3, left = solve_rest(P, target)
                round_log[-1]["posed_pull_vertices"] = len(want)
    set_pose(rig, 0)

    moves = []
    for i, v in enumerate(g.data.vertices):
        dw = (mw @ v.co) - P0[i]
        if dw.length > 1e-7:
            moves.append(1000.0 * dw.length)
    final = {}
    for name, v in (("rest", finals["rest"]), ("up60", finals["up60"]), ("down30", finals["down30"])):
        final[name] = {"inside_faces": sum(v["inside"]),
                       "pct": round(100.0 * sum(v["inside"]) / len(gt0), 3),
                       "worst_mm": round(1000.0 * max([v["depth"][fi] for fi, ok in
                                                       enumerate(v["inside"]) if ok] or [0.0]), 3)}
    rep = {"tag": tag, "race": race, "faces": len(gt0), "components": [len(c) for c in comps[:6]],
           "pushed_vertices": len(moves), "move_max_mm": round(max(moves), 3) if moves else 0.0,
           "rounds": round_log, "final": final}
    log(race, tag, "pushed", len(moves), "final", final)
    return rep
