"""Per-cluster bake cage: push a copy of the low piece outside its source."""
import time

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree


def _source_bvhs(sources):
    dg = bpy.context.evaluated_depsgraph_get()
    out = []
    for ob in sources:
        out.append((BVHTree.FromObject(ob, dg), ob.matrix_world.inverted(),
                    ob.matrix_world.copy()))
    return out


def build(piece, cap=0.25, min_cage=0.0, log=print):
    """Return (cage_object, d_c_m, ray_m, capped, stats)."""
    low = piece["low"]
    bvhs = _source_bvhs(piece["sources"])
    mw = low.matrix_world
    dists = []
    per_vertex = {}
    for v in low.data.vertices:
        o = mw @ v.co
        n = (mw.to_3x3() @ v.normal).normalized()
        best = 1e9
        for bvh, inv, hmw in bvhs:
            for sign in (1.0, -1.0):
                d = inv.to_3x3() @ (n * sign)
                loc, nor, idx, dist = bvh.ray_cast(inv @ o, d, cap)
                if loc is not None:
                    best = min(best, (hmw @ loc - o).length)
        if best < 1e9:
            dists.append(best)
            per_vertex[v.index] = best
    if not dists:
        base = 0.01
        p99 = 0.01
    else:
        base = float(np.percentile(dists, 99))
        p99 = float(np.percentile(dists, 99))
    d_c = min(cap, max(base + 0.003, min_cage))
    d_max = max(dists) if dists else 0.01
    capped = d_c >= cap - 1e-9 or d_max >= cap
    ray = min(0.5, d_max + d_c + p99 + 0.01)
    me = low.data.copy()
    cage = bpy.data.objects.new(low.name + "_cage", me)
    bpy.context.scene.collection.objects.link(cage)
    cage.matrix_world = mw.copy()
    for v in me.vertices:
        dv = min(cap, max(per_vertex.get(v.index, base) + 0.003, min_cage))
        v.co = v.co + v.normal * (dv / max(1e-9, mw.to_scale().x))
    log("CAGE %d %s verts=%d p99=%.2fmm max=%.2fmm d=%.2fmm ray=%.2fmm cap=%s" % (
        piece["group"], low.name, len(me.vertices), p99 * 1000, d_max * 1000,
        d_c * 1000, ray * 1000, capped))
    return cage, d_c, ray, capped, {"p99_mm": round(p99 * 1000, 3),
                                    "samples": len(dists)}
