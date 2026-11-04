"""POST-FIT GLOVE FINGER FIX - a new pass, applied to an already-fitted blend.

    blender --background <fitted.blend> --python scripts/blender/fit_glove_fingers.py -- \
        --out artifacts/glovefit/out/fixed-gloves.blend [--report r.json] [--items A,B]

Why: the imported glove pairs are authored in an open, straight-fingered hand pose. The UMA rest
hand is relaxed and curled (proximal + middle + distal bones turn by 9-26 deg per digit). The fit
places a glove by a rigid hand frame and `glove_conform` only pushes it outward - neither turns a
finger tube to follow the bone chain - so whole straight fingers leave the curled skin outside.

What this pass does, per glove object and per hand:
  1. SEGMENT: split into connected shells; the 4-5 fingertip regions of each main shell are found
     as geodesic maxima from the wrist and matched one-to-one to the body's finger chains by order
     along the hand; tiny separate shells (thumb tubes) are matched by nearest chain. A vertex is on
     a finger when its nearest point on that digit's chain is past the knuckle plane (u > 0.03).
  2. BEND + LENGTH: the tube is mapped onto the body chain (arc-length rescaled to the body finger
     plus a 3 mm fingertip allowance), each cross-section rotated from the tube axis to the chain's
     locally smoothed tangent, with the displacement faded to zero at the knuckle.
  3. CONFORM: finger vertices closer than 1.5 mm to the body are pushed out along the body normal,
     bounded per round and smoothed across the tube.
  4. REWEIGHT: finger vertices are weighted to the nearest bone of their own chain, blended at the
     joints (and into the hand bone at the knuckle), sums exactly 1.0.
  5. Palm, back and cuff are not touched (displacement 0); UVs, materials and vertex count are kept.

Read-only with respect to the input; it saves only to --out. The output is reduced to the two bodies,
the two armatures and the 14 glove objects (a glove-only measurement blend) and gets a manifest.json
next to it, so the scorecard can be run on it directly.
"""
import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Vector, Quaternion
from mathutils.bvhtree import BVHTree

ROOT = r"A:\Zombera"
GLOVES = ["Black_Tactical_Gloves", "Brown_Leather_Gloves", "Fire_Mans_Gloves", "Rubber_Gloves",
          "Surgical_Gloves", "Boxing_Gloves", "Swat_Gloves"]
DIGITS = ["01", "02", "03", "04", "05"]
SIDE_PREFIX = {"L": "Left", "R": "Right"}
CLEARANCE = 0.0015          # 1.5 mm target outside the skin
CONFORM_ROUND_CAP = 0.012   # bounded per-round push
TIP_ALLOW = 0.003           # 3 mm fingertip allowance
KNUCKLE_U = 0.10


# ------------------------------------------------------------------------------------------------
# scene helpers
# ------------------------------------------------------------------------------------------------
def rest_pose():
    for ob in bpy.data.objects:
        if ob.type == "ARMATURE":
            try:
                ob.data.pose_position = "REST"
            except Exception:
                pass
    bpy.context.view_layer.update()


def eval_mesh(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    V = np.array([tuple(mw @ v.co) for v in me.vertices], dtype=np.float64)
    P = [tuple(int(i) for i in p.vertices) for p in me.polygons]
    E = [tuple(int(i) for i in e.vertices) for e in me.edges]
    ev.to_mesh_clear()
    return V, P, E


def components(n, E):
    par = list(range(n))

    def find(x):
        while par[x] != x:
            par[x] = par[par[x]]
            x = par[x]
        return x

    for a, b in E:
        ra, rb = find(a), find(b)
        if ra != rb:
            par[ra] = rb
    groups = {}
    for i in range(n):
        groups.setdefault(find(i), []).append(i)
    return [np.array(v, dtype=np.int64) for v in groups.values() if len(v) > 8]


def adjacency(n, E):
    adj = [[] for _ in range(n)]
    for a, b in E:
        adj[a].append(b)
        adj[b].append(a)
    return adj


def dijkstra(n, adj, V, seeds):
    import heapq
    dist = np.full(n, np.inf)
    label = np.full(n, -1, dtype=np.int64)
    h = []
    for lab, s in enumerate(seeds):
        if s < 0:
            continue
        d = 0.0
        if d < dist[s]:
            dist[s] = d
            label[s] = lab
            heapq.heappush(h, (d, int(s), lab))
    while h:
        d, i, lab = heapq.heappop(h)
        if d > dist[i] + 1e-12:
            continue
        for j in adj[i]:
            nd = d + float(np.linalg.norm(V[i] - V[j]))
            if nd < dist[j] - 1e-12:
                dist[j] = nd
                label[j] = lab
                heapq.heappush(h, (nd, j, lab))
    return dist, label


def pca_axis(Q):
    C = Q - Q.mean(axis=0)
    w, v = np.linalg.eigh(C.T @ C)
    return v[:, int(np.argmax(w))]


def ang(a, b):
    a = np.asarray(a, float); b = np.asarray(b, float)
    a = a / max(np.linalg.norm(a), 1e-12)
    b = b / max(np.linalg.norm(b), 1e-12)
    return math.degrees(math.acos(max(-1.0, min(1.0, float(a @ b)))))


def smoothstep(x):
    x = max(0.0, min(1.0, x))
    return x * x * (3.0 - 2.0 * x)


# ------------------------------------------------------------------------------------------------
# body reference
# ------------------------------------------------------------------------------------------------
class Chain:
    def __init__(self, rig, side, digit):
        pre = SIDE_PREFIX[side]
        self.names = ["%sHandFinger%s_%02d" % (pre, digit, i) for i in (1, 2, 3)]
        self.pts = []
        for nm in self.names:
            b = rig.data.bones[nm]
            self.pts.append(np.array(rig.matrix_world @ b.head_local))
        b3 = rig.data.bones[self.names[2]]
        self.pts.append(np.array(rig.matrix_world @ b3.tail_local))
        self.pts = np.array(self.pts)
        self.dirs = [self.pts[i + 1] - self.pts[i] for i in range(3)]
        self.lens = [float(np.linalg.norm(d)) for d in self.dirs]
        self.L = sum(self.lens)
        self.cum = np.concatenate([[0.0], np.cumsum(self.lens)])
        # smooth tangents sampled in normalised arc length
        n = 256
        self.us = np.linspace(0.0, 1.0, n)
        raw = np.array([self._raw_dir(u) for u in self.us])
        k = 9
        pad = np.pad(raw, ((k, k), (0, 0)), mode="edge")
        sm = np.array([pad[i:i + 2 * k + 1].mean(axis=0) for i in range(n)])
        sm /= np.maximum(np.linalg.norm(sm, axis=1)[:, None], 1e-12)
        self.tan = sm

    def _seg(self, u):
        s = max(0.0, min(1.0, u)) * self.L
        i = int(np.searchsorted(self.cum, s, side="right") - 1)
        i = max(0, min(2, i))
        return i, s - self.cum[i]

    def _raw_dir(self, u):
        if u <= 1.0:
            i, _ = self._seg(u)
            return self.dirs[i]
        return self.dirs[2]

    def point(self, u):
        if u <= 1.0:
            i, t = self._seg(u)
            return self.pts[i] + self.dirs[i] * (t / max(self.lens[i], 1e-12))
        return self.pts[3] + self.dirs[2] * (u - 1.0)

    def tangent(self, u):
        uu = max(0.0, min(1.0, u))
        return self.tan[int(round(uu * (len(self.us) - 1)))]

    def nearest(self, p):
        """(distance, normalised arc u) to the 3-bone polyline."""
        best = (1e9, 0.0)
        for i in range(3):
            a, b = self.pts[i], self.pts[i + 1]
            ab = b - a
            t = max(0.0, min(1.0, float((p - a).dot(ab)) / max(float(ab.dot(ab)), 1e-12)))
            q = a + ab * t
            d = float(np.linalg.norm(p - q))
            u = (self.cum[i] + t * self.lens[i]) / max(self.L, 1e-12)
            if d < best[0]:
                best = (d, u)
        return best


def build_chains(rig):
    out = {}
    for side in ("L", "R"):
        for d in DIGITS:
            out[(side, d)] = Chain(rig, side, d)
    return out


# ------------------------------------------------------------------------------------------------
# segmentation
# ------------------------------------------------------------------------------------------------
def detect_tips(V, adj, comp, wrist, max_tips=5):
    n = len(V)
    local = np.full(n, -1, dtype=np.int64)
    for k, vi in enumerate(comp):
        local[vi] = k
    seeds = [int(np.argmin([np.linalg.norm(V[i] - wrist) for i in comp]))]
    seeds = [int(comp[seeds[0]])]
    dist, _lab = dijkstra(n, adj, V, seeds)
    cd = np.array([dist[i] for i in comp])
    if len(cd) == 0 or not np.isfinite(cd).any():
        return []
    mx = float(np.nanmax(cd))
    for thr in (0.72, 0.60, 0.48):
        cand = {int(i) for i in comp if np.isfinite(dist[i]) and dist[i] >= thr * mx}
        # cluster candidates by graph connectivity inside the candidate set
        seen = set()
        clusters = []
        for s in cand:
            if s in seen:
                continue
            stack = [s]
            seen.add(s)
            cl = []
            while stack:
                i = stack.pop()
                cl.append(i)
                for j in adj[i]:
                    if j in cand and j not in seen:
                        seen.add(j)
                        stack.append(j)
            clusters.append(cl)
        tips = []
        for cl in clusters:
            best = max(cl, key=lambda i: dist[i])
            tips.append((float(dist[best]), int(best)))
        tips.sort(key=lambda x: -x[0])
        if len(tips) > max_tips:
            return [t[1] for t in tips[:max_tips]]
        if len(tips) >= 4:
            return [t[1] for t in tips]
    return []


def kmeans1d(x, k, iters=30):
    x = np.asarray(x, float)
    if len(x) <= k:
        return np.arange(len(x)) % k
    qs = np.quantile(x, np.linspace(0.0, 1.0, k + 2)[1:-1])
    c = np.array(qs, float)
    lab = np.zeros(len(x), dtype=np.int64)
    for _ in range(iters):
        d = np.abs(x[:, None] - c[None, :])
        lab = np.argmin(d, axis=1)
        new = np.array([x[lab == j].mean() if np.any(lab == j) else c[j] for j in range(k)])
        if np.allclose(new, c, atol=1e-6):
            break
        c = new
    order = np.argsort(c)
    rank = np.empty(k, dtype=np.int64)
    rank[order] = np.arange(k)
    return rank[lab]


def segment_glove(V, E, chains, body_mid_x, rig):
    adj = adjacency(len(V), E)
    parts = components(len(V), E)
    digits = {}
    shells = {}
    detail = {}
    big = []
    for comp in parts:
        c = V[comp]
        side = "L" if float(c[:, 0].mean()) > body_mid_x else "R"
        if len(comp) < 100:
            # Measured on this set: these are CUFF / wrist-band pieces (their centroid sits at the
            # hand bone head, 70-92 mm from every knuckle), not thumbs. Leave them as fitted.
            detail["small_%s" % side] = {"n_small": len(comp),
                                         "cen": [float(x) for x in c.mean(axis=0)]}
            continue
        big.append((comp, side))
    for comp, side in big:
        expected = list(DIGITS)
        # HAND FRAME: distal = along the mean finger direction, lateral = across the knuckle row.
        fdir = np.mean([chains[(side, d)].pts[3] - chains[(side, d)].pts[0]
                        for d in ("02", "03", "04", "05")], axis=0)
        fdir /= max(float(np.linalg.norm(fdir)), 1e-12)
        sdir = chains[(side, "02")].pts[0] - chains[(side, "05")].pts[0]
        sdir -= fdir * float(sdir @ fdir)
        sdir /= max(float(np.linalg.norm(sdir)), 1e-12)
        origin = chains[(side, "02")].pts[0] * 0.5 + chains[(side, "05")].pts[0] * 0.5
        knuckle_f = float(np.mean([(chains[(side, d)].pts[0] - origin) @ fdir
                                   for d in ("02", "03", "04", "05")]))
        f = np.array([float((V[i] - origin) @ fdir) for i in comp])
        s = np.array([float((V[i] - origin) @ sdir) for i in comp])
        distal = f > knuckle_f - 0.005
        if int(distal.sum()) < 15:
            distal = f > knuckle_f - 0.02
        didx = np.where(distal)[0]
        lab = kmeans1d(s[distal], 5) if int(distal.sum()) >= 5 else np.zeros(int(distal.sum()), dtype=np.int64)
        body_s = {d: float((chains[(side, d)].pts[0] - origin) @ sdir) for d in expected}
        exp_sorted = sorted(expected, key=lambda d: body_s[d])   # little first, thumb last
        rank_digit = {r: d for r, d in enumerate(exp_sorted)}
        # palm seed: the hand-bone midpoint (inside the palm, away from the cuff rim)
        hb = rig.data.bones["%sHand" % SIDE_PREFIX[side]]
        hp = np.array(rig.matrix_world @ ((hb.head_local + hb.tail_local) * 0.5))
        palm_seed = int(comp[int(np.argmin([np.linalg.norm(V[i] - hp) for i in comp]))])
        dist_palm, _l = dijkstra(len(V), adj, V, [palm_seed])
        base_mask = f < knuckle_f - 0.005
        base_dist = (float(np.nanmin([dist_palm[comp[j]] for j in np.where(base_mask)[0]]))
                     if int(base_mask.sum()) else None)
        for r in range(5):
            sel_local = np.where(lab == r)[0]
            if len(sel_local) == 0:
                continue
            d = rank_digit.get(r)
            if d is None:
                continue
            members = [int(comp[didx[j]]) for j in sel_local]
            # the tube = the geodesic ball around the cluster's farthest-from-palm vertex,
            # bounded by the geodesic distance to the knuckle line. This keeps the back of the
            # hand / palm out of the rotation even when it lies past the knuckle plane.
            tip = max(members, key=lambda i: (float(dist_palm[i]) if np.isfinite(dist_palm[i]) else -1))
            dist_tip, _l2 = dijkstra(len(V), adj, V, [tip])
            cut = (base_dist + 0.008) if base_dist is not None else 1e9
            keep = [i for i in members if np.isfinite(dist_tip[i]) and float(dist_tip[i]) <= cut]
            if len(keep) < 10:
                keep = members
            digits.setdefault((side, d), set()).update(keep)
            shells[(side, d)] = "main"
            detail["%s_%s" % (side, d)] = {
                "n_main": len(keep), "n_cluster": len(members),
                "tip_len_mm": 1000 * float(dist_tip[tip]),
                "knuckle_cut_mm": None if base_dist is None else 1000 * base_dist,
                "tip_source": "lateral-kmeans+geodesic-cut"}
    return digits, shells, detail


# ------------------------------------------------------------------------------------------------
# per-digit fix
# ------------------------------------------------------------------------------------------------
def rotation_to(a, b):
    a = Vector(a).normalized()
    b = Vector(b).normalized()
    return a.rotation_difference(b)


def fix_digit(Q, chain, V, vids, adj):
    """Return new world positions for Q and a per-vertex displacement weight."""
    # geometry parameterisation of the glove tube: its OWN principal axis, oriented toward the body tip
    axis = pca_axis(Q)
    if axis is None:
        return Q, np.zeros(len(Q))
    if float(axis @ (chain.pts[3] - chain.pts[0])) < 0:
        axis = -axis
    proj = (Q - Q.mean(axis=0)) @ axis
    lo = float(np.percentile(proj, 3))
    hi = float(np.percentile(proj, 97))
    Lg = max(hi - lo, 1e-4)
    m0 = proj <= lo + 0.12 * Lg
    m1 = proj >= hi - 0.12 * Lg
    if int(m0.sum()) < 3 or int(m1.sum()) < 3:
        return Q, np.zeros(len(Q))
    base = Q[m0].mean(axis=0)
    # put the tube base on the body knuckle; the very knuckle ring stays put (w=0 at t=0) so the
    # palm/back are not dragged, and the correction is fully blended in by t=0.3.
    base_t = chain.pts[0]
    t = (proj - lo) / Lg
    s = (chain.L + TIP_ALLOW) / max(chain.L, 1e-9)
    out = []
    for k, p in enumerate(Q):
        tt = float(t[k])
        u = max(0.0, min(1.05, tt))
        D = chain.point(u) - chain.pts[0]
        center = base_t + s * D
        R = rotation_to(axis, chain.tangent(u))
        radial = np.array(p) - (base + axis * (tt * Lg))
        rv = np.array(R @ Vector(radial))
        target = center + rv
        w = smoothstep(tt / 0.35)
        out.append(np.array(p) + w * (target - np.array(p)))
    return np.array(out), t


def tube_line(Q, ch, nbins=8):
    us = np.array([ch.nearest(np.array(p))[1] for p in Q])
    if len(Q) < nbins:
        return None
    lo, hi = float(us.min()), float(us.max())
    if hi - lo < 1e-6:
        return None
    pts = []
    for k in range(nbins):
        a = lo + (hi - lo) * k / nbins
        b = lo + (hi - lo) * (k + 1) / nbins
        m = (us >= a) & (us <= b if k == nbins - 1 else us < b)
        if int(m.sum()) >= 2:
            pts.append(Q[m].mean(axis=0))
    if len(pts) < 3:
        return None
    return np.array(pts)


def conform(V, P, Vbody, Pbody, moved_mask, rounds=12):
    bvh = BVHTree.FromPolygons([Vector(v) for v in Vbody], Pbody, all_triangles=False)
    n = len(V)
    adj = [[] for _ in range(n)]
    for face in P:
        for i in range(len(face)):
            a, b = face[i], face[(i + 1) % len(face)]
            adj[a].append(b)
            adj[b].append(a)
    out = V.copy()
    stats = {"moved": 0, "worst_mm": 0.0, "min_clear_mm_before": None, "min_clear_mm_after": None}
    def clearance(p):
        loc, nor, idx, dist = bvh.find_nearest(Vector(p), 0.12)
        if loc is None or nor is None:
            return None, None
        return float((Vector(p) - loc).dot(nor)), np.array(nor)

    before = [clearance(p)[0] for p in out[moved_mask]]
    before = [x for x in before if x is not None]
    if before:
        stats["min_clear_mm_before"] = 1000 * min(before)
    for _r in range(rounds):
        need = np.zeros((n, 3))
        hit = 0
        for i in np.where(moved_mask)[0]:
            s, nor = clearance(out[i])
            if s is None:
                continue
            if s < CLEARANCE:
                delta = nor * (CLEARANCE - s)
                ln = float(np.linalg.norm(delta))
                if ln > CONFORM_ROUND_CAP:
                    delta *= CONFORM_ROUND_CAP / ln
                need[i] = delta
                hit += 1
        if hit == 0:
            break
        for _ in range(2):
            nxt = need.copy()
            for i in np.where(moved_mask)[0]:
                if not adj[i]:
                    continue
                nb = np.mean([need[j] for j in adj[i]], axis=0)
                nxt[i] = 0.5 * need[i] + 0.5 * nb
            need = nxt
        for i in np.where(moved_mask)[0]:
            if np.linalg.norm(need[i]) > 1e-7:
                out[i] += need[i]
                stats["moved"] += 1
                stats["worst_mm"] = max(stats["worst_mm"], 1000 * float(np.linalg.norm(need[i])))
    after = [clearance(p)[0] for p in out[moved_mask]]
    after = [x for x in after if x is not None]
    if after:
        stats["min_clear_mm_after"] = 1000 * min(after)
        stats["below_1_5mm"] = int(sum(1 for x in after if x < CLEARANCE))
    # FACE-CENTRE ROUNDS: the gate samples the body's skin against the nearest cloth FACE, so a
    # tube can have every corner 2 mm clear and still show skin between them. Push each face's
    # corners by the centre's deficit, repeated until no face centre is inside the clearance.
    for _r in range(8):
        extra = np.zeros((n, 3))
        hit = 0
        for face in P:
            if sum(1 for i in face if moved_mask[i]) < max(2, len(face) - 1):
                continue
            centre = out[list(face)].mean(axis=0)
            loc, nor, idx, dist = bvh.find_nearest(Vector(centre), 0.12)
            if loc is None or nor is None:
                continue
            s = float((Vector(centre) - loc).dot(nor))
            if s >= CLEARANCE:
                continue
            deficit = np.array(nor) * (CLEARANCE - s)
            hit += 1
            for i in face:
                if moved_mask[i]:
                    extra[i] += deficit / len(face)
        if hit == 0:
            break
        for i in np.where(moved_mask)[0]:
            ln = float(np.linalg.norm(extra[i]))
            if ln <= 1e-7:
                continue
            if ln > 0.010:
                extra[i] *= 0.010 / ln
            out[i] += extra[i]
            stats["worst_mm"] = max(stats["worst_mm"], 1000 * float(np.linalg.norm(extra[i])))
    # final unsmoothed pass: make every moved vertex at least CLEARANCE outside, bounded at 15 mm
    for i in np.where(moved_mask)[0]:
        s, nor = clearance(out[i])
        if s is None or s >= CLEARANCE:
            continue
        delta = nor * min(CLEARANCE - s, 0.015)
        out[i] += delta
        stats["moved"] += 1
        stats["worst_mm"] = max(stats["worst_mm"], 1000 * float(np.linalg.norm(delta)))
    after = [clearance(p)[0] for p in out[moved_mask]]
    after = [x for x in after if x is not None]
    if after:
        stats["min_clear_mm_after"] = 1000 * min(after)
        stats["below_1_5mm"] = int(sum(1 for x in after if x < CLEARANCE))
    return out, stats


def set_weights(ob, vid, pairs):
    # remove this vertex from every group, then add the exact blend
    for vg in ob.vertex_groups:
        try:
            vg.remove([vid])
        except Exception:
            pass
    pairs = [(n, w) for n, w in pairs if w > 1e-6]
    tot = sum(w for _n, w in pairs)
    if tot <= 0:
        return
    acc = 0.0
    for k, (n, w) in enumerate(pairs):
        ww = 1.0 - acc if k == len(pairs) - 1 else w / tot
        acc += ww
        vg = ob.vertex_groups.get(n) or ob.vertex_groups.new(name=n)
        vg.add([vid], ww, "REPLACE")


def bone_weights(u, ch, hand_name):
    """Nearest bone on the chain, smooth over the two joints; hand blend at the knuckle."""
    j1, j2 = 1.0 / 3.0, 2.0 / 3.0
    band = 0.09
    w = {}
    if u < 0.10:
        wh = 0.5 * (1.0 - max(0.0, u) / 0.10)
        w[hand_name] = wh
        w[ch.names[0]] = 1.0 - wh
        return w
    if abs(u - j1) < band:
        a = (u - (j1 - band)) / (2 * band)          # 0 -> bone0, 1 -> bone1
        w[ch.names[0]] = 1.0 - a
        w[ch.names[1]] = a
    elif abs(u - j2) < band:
        a = (u - (j2 - band)) / (2 * band)
        w[ch.names[1]] = 1.0 - a
        w[ch.names[2]] = a
    elif u < j1:
        w[ch.names[0]] = 1.0
    elif u < j2:
        w[ch.names[1]] = 1.0
    else:
        w[ch.names[2]] = 1.0
    return w


# ------------------------------------------------------------------------------------------------
# per object
# ------------------------------------------------------------------------------------------------
def fix_glove(ob, rig, body_ob, body_mid_x, do_conform=True):
    V, P, E = eval_mesh(ob)
    chains = build_chains(rig)
    bodyV, bodyP, _ = eval_mesh(body_ob)
    digits, shells, detail = segment_glove(V, E, chains, body_mid_x, rig)
    rep = {"object": ob.name, "verts": len(V), "digits": {}, "shell_detail": detail,
           "palm_moved_max_mm": 0.0}
    newV = V.copy()
    moved = np.zeros(len(V), dtype=bool)
    weight_plan = {}
    for (side, d), vids in sorted(digits.items()):
        ch = chains[(side, d)]
        vids = np.array(sorted(vids), dtype=np.int64)
        if len(vids) < 8:
            rep["digits"]["%s_%s" % (side, d)] = {"n": int(len(vids)), "note": "too few"}
            continue
        # the segmentation already bounds each digit by the geodesic distance to the knuckle line;
        # keep every member (a distance cut here used to leave the far fingertips behind).
        Q = V[vids]
        before_chord = Q[np.argmax([ch.nearest(p)[1] for p in Q])] - Q[np.argmin([ch.nearest(p)[1] for p in Q])]
        before_line = tube_line(Q, ch)
        Q2, t = fix_digit(Q, ch, V, vids, None)
        after_chord = None
        try:
            us2 = np.array([ch.nearest(p)[1] for p in Q2])
            after_chord = Q2[np.argmax(us2)] - Q2[np.argmin(us2)]
        except Exception:
            pass
        after_line = tube_line(Q2, ch)
        def line_ang(line):
            if line is None:
                return None
            return float(ang(line[-1] - line[0], ch.pts[3] - ch.pts[0]))
        newV[vids] = Q2
        moved[vids] = True
        weight_plan[(side, d)] = (vids, ch)
        rep["digits"]["%s_%s" % (side, d)] = {
            "n": int(len(vids)),
            "ang_before_overall": float(ang(before_chord, ch.pts[3] - ch.pts[0])),
            "ang_after_overall": (None if after_chord is None else
                                  float(ang(after_chord, ch.pts[3] - ch.pts[0]))),
            "line_ang_before": line_ang(before_line),
            "line_ang_after": line_ang(after_line),
            "line_len_before_mm": (None if before_line is None else
                                   1000 * float(sum(np.linalg.norm(before_line[i + 1] - before_line[i])
                                                    for i in range(len(before_line) - 1)))),
            "line_len_after_mm": (None if after_line is None else
                                  1000 * float(sum(np.linalg.norm(after_line[i + 1] - after_line[i])
                                                    for i in range(len(after_line) - 1)))),
            "body_len_mm": 1000 * ch.L,
            "tip_allow_mm": 1000 * TIP_ALLOW,
        }
    stats = {}
    if do_conform and moved.any():
        newV, stats = conform(newV, P, bodyV, bodyP, moved)
    # move the base mesh by the world delta (objects are parented to the armature)
    mw = ob.matrix_world
    inv = mw.inverted()
    for i in range(len(V)):
        if not moved[i]:
            continue
        dloc = inv.to_3x3() @ Vector(newV[i] - V[i])
        ob.data.vertices[i].co += dloc
    # exact re-weight of the finger vertices
    for (side, d), (vids, ch) in weight_plan.items():
        hand = "%sHand" % SIDE_PREFIX[side]
        for i in vids:
            p = newV[int(i)]
            _dist, u = ch.nearest(np.array(p))
            set_weights(ob, int(i), list(bone_weights(u, ch, hand).items()))
    # palm / cuff displacement: every vertex not in a finger segment
    if moved.any():
        d = np.linalg.norm(newV[~moved] - V[~moved], axis=1)
        rep["palm_moved_max_mm"] = 1000 * float(d.max()) if len(d) else 0.0
    rep["conform"] = stats
    rep["finger_verts"] = int(moved.sum())
    return rep


# ------------------------------------------------------------------------------------------------
# main
# ------------------------------------------------------------------------------------------------
def parse_args():
    argv = sys.argv
    a = argv[argv.index("--") + 1:] if "--" in argv else []
    out = {"out": None, "report": None, "items": None, "report_only": False, "no_conform": False}
    i = 0
    while i < len(a):
        if a[i] == "--out" and i + 1 < len(a):
            out["out"] = a[i + 1]; i += 2
        elif a[i] == "--report" and i + 1 < len(a):
            out["report"] = a[i + 1]; i += 2
        elif a[i] == "--items" and i + 1 < len(a):
            out["items"] = [s.strip() for s in a[i + 1].split(",") if s.strip()]; i += 2
        elif a[i] == "--report-only":
            out["report_only"] = True; i += 1
        elif a[i] == "--no-conform":
            out["no_conform"] = True; i += 1
        else:
            i += 1
    return out


def main():
    args = parse_args()
    rest_pose()
    rigs = {"M": bpy.data.objects.get("Hips"), "F": bpy.data.objects.get("Hips_Female")}
    bodies = {"M": bpy.data.objects.get("UMA_Human_Male"),
              "F": bpy.data.objects.get("UMA_Human_Female")}
    body_mid = {}
    for tag in "MF":
        v, _p, _e = eval_mesh(bodies[tag])
        body_mid[tag] = float((v[:, 0].min() + v[:, 0].max()) / 2)
    items = args["items"] or GLOVES
    reps = []
    for item in items:
        for tag in "MF":
            ob = bpy.data.objects.get("%s_%s" % (item, tag))
            if ob is None:
                continue
            print("FIX %s %s" % (item, tag), flush=True)
            rep = fix_glove(ob, rigs[tag], bodies[tag], body_mid[tag],
                            do_conform=not args["no_conform"])
            rep["item"] = item
            rep["tag"] = tag
            reps.append(rep)
    data = {"input": bpy.data.filepath, "gloves": reps,
            "clearance_mm": 1000 * CLEARANCE, "tip_allow_mm": 1000 * TIP_ALLOW}
    if args["report"]:
        os.makedirs(os.path.dirname(os.path.abspath(args["report"])), exist_ok=True)
        json.dump(data, open(args["report"], "w", encoding="utf-8"), indent=1)
    if args["report_only"] or not args["out"]:
        print("FIT_GLOVE_REPORT_ONLY")
        return
    # keep only the two bodies, the two armatures and the 14 glove objects, so the output is a
    # glove-only measurement blend (the scorecard needs both bodies and the viewer needs no rest)
    keep = {"UMA_Human_Male", "UMA_Human_Female", "Hips", "Hips_Female"}
    for item in GLOVES:
        for tag in "MF":
            keep.add("%s_%s" % (item, tag))
    for ob in list(bpy.data.objects):
        if ob.name not in keep and ob.type in ("MESH", "CURVE", "SURFACE", "META"):
            bpy.data.objects.remove(ob, do_unlink=True)
    for ob in list(bpy.data.objects):
        if ob.type in ("LIGHT", "CAMERA", "EMPTY") and ob.name not in ("SC_Lights",):
            try:
                bpy.data.objects.remove(ob, do_unlink=True)
            except Exception:
                pass
    bpy.context.view_layer.update()
    out = os.path.abspath(args["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    bpy.ops.wm.save_as_mainfile(filepath=out)
    rows = []
    for item in GLOVES:
        for tag in "MF":
            ob = bpy.data.objects.get("%s_%s" % (item, tag))
            if ob is not None:
                rows.append({"object": ob.name, "item": item, "tag": tag,
                             "verts": len(ob.data.vertices), "source_build": None,
                             "class": "gloves"})
    json.dump({"objects_manifest": rows}, open(os.path.join(os.path.dirname(out), "manifest.json"),
                                               "w", encoding="utf-8"), indent=1)
    print("FIT_GLOVE_DONE %s" % out, flush=True)


if __name__ == "__main__":
    main()
