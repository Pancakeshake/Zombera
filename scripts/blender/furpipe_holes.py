"""FURPIPE slivers: T5_HOLES' measured shoulder/back face pushes (positions only)."""
from collections import defaultdict

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

from furpipe_common import ev_mesh, log

PUSH = {"M": {199: 12.0, 195: 10.0},
        "F": {160: 22.0, 749: 14.0, 473: 8.0, 44: 8.0, 373: 7.0}}


def _samples(vs, pts):
    n = len(vs)
    out = [pts[i] for i in vs]
    for k in range(n):
        out.append((pts[vs[k]] + pts[vs[(k + 1) % n]]) * 0.5)
    out.append(sum((pts[i] for i in vs), Vector()) / n)
    if n == 4:
        for u, v in ((0.25, 0.25), (0.75, 0.25), (0.75, 0.75), (0.25, 0.75)):
            out.append(pts[vs[0]] * ((1 - u) * (1 - v)) + pts[vs[1]] * (u * (1 - v)) +
                       pts[vs[2]] * (u * v) + pts[vs[3]] * ((1 - u) * v))
    return out


def push_slivers(body, rig, garment, race):
    g = garment
    gp, gt, _ = ev_mesh(g)
    bp, bt, _ = ev_mesh(body)
    bvh = BVHTree.FromPolygons([tuple(p) for p in bp], bt)
    mwi = g.matrix_world.inverted()
    P0 = [g.matrix_world @ v.co for v in g.data.vertices]
    adj = defaultdict(set)
    for e in g.data.edges:
        a, b = e.vertices
        adj[a].add(b)
        adj[b].add(a)
    moves = {}
    info = []
    for fi, amt in PUSH[race].items():
        vs = gt[fi]
        c = sum((gp[i] for i in vs), Vector()) / len(vs)
        loc, nor, idx, dist = bvh.find_nearest(c, 1.0)
        if loc is None:
            continue
        worst = 0.0
        for p in _samples(vs, gp):
            loc2, nor2, idx2, d2 = bvh.find_nearest(p, 1.0)
            if loc2 is None:
                continue
            s = (p - loc2).dot(nor2)
            worst = min(worst, s)
        push = min(max(amt, -1000.0 * worst + 5.0), 26.0)
        delta = nor.normalized() * (push / 1000.0)
        info.append({"face": fi, "push_mm": round(push, 2), "worst_inside_mm": round(-1000.0 * worst, 2)})
        for i in vs:
            moves[i] = max(moves.get(i, Vector()), delta, key=lambda v: v.length) if i in moves else delta
        for i in vs:
            for j in adj[i]:
                if j in vs:
                    continue
                dv = delta * 0.35
                if j not in moves or dv.length > moves[j].length:
                    moves[j] = dv
    for i, dv in moves.items():
        g.data.vertices[i].co = mwi @ (P0[i] + dv)
    g.data.update()
    bpy.context.view_layer.update()
    log(race, "sliver pushes", info)
    return {"faces": info, "moved_vertices": len(moves),
            "move_max_mm": round(1000 * max(dv.length for dv in moves.values()), 3) if moves else 0.0}
