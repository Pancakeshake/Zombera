"""Detail bind for a draped garment: one rigid similarity per island, minimum 2 mm stand-off.

PROMOTED VERBATIM FROM `artifacts/policeweld3/tools/bind_v3.py` (the accepted prototype).  The
geometric code below the `geometry` banner is UNCHANGED - same order of operations, same constants,
same Kabsch, same stand-off loop - so a pipeline run reproduces the prototype's SHA1.  Only the I/O
defaults differ: the prototype defaulted to paths under `artifacts/`, this file requires them.

v3, per detail island:
  1. every authored detail vertex is projected on the PRE-drape shell ->
     barycentric (u,v) + nearest face + signed offset h;
  2. ONE similarity is fitted over ALL the island's bound points
     (pre-drape footprint -> post-drape footprint).  Rotation/translation come from
     Kabsch; the scale is the island's MEDIAN local triangle scale (not one centroid face);
  3. that single transform is applied to the AUTHORED island - no per-vertex re-projection;
  4. the island is translated rigidly along the shell normal until its minimum signed
     stand-off is >= 2 mm (flat patches stop z-fighting);
  5. only an island whose rigid fit residual is > 3 mm (a strongly curved span, e.g. the
     belt band) gets a smooth ARAP deformation with a handful of barycentric control points;
  6. normals are checked against the source; a negative-determinant transform is impossible
     (Kabsch is constrained to det +1) and any island whose winding opposes the source is
     reversed.

Weights stay the barycentric blend of the bound shell triangle, top 4, renormalised.
The body push (`push_off_body`, adopted verbatim from policeweld2) runs before the bind.

Run:
  blender --background out/drape2_M.blend --python scripts/blender/bind_drape_details.py -- \
      --fit out/drape2_M.blend --shell out/shell.blend --full clothes-base.blend \
      --object Police_Shirt_M --race M --out out/Police_Shirt_M_v3.blend --report out/bind_v3_M.json
"""
import argparse
import json
import math
import os
import sys

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

MIN_STANDOFF = 0.002
RIGID_ARAP_P95 = 0.003


def args():
    argv = sys.argv
    sep = argv.index("--") if "--" in argv else len(argv)
    p = argparse.ArgumentParser(prog="bind_drape_details")
    p.add_argument("--fit", required=True, help="the drape output blend (its shell object is read)")
    p.add_argument("--shell", required=True, help="the PRE-drape structural-shell blend")
    p.add_argument("--full", required=True, help="the full authored source blend (all detail islands)")
    p.add_argument("--object", default="Police_Shirt_M")
    p.add_argument("--race", default="M")
    p.add_argument("--out", required=True)
    p.add_argument("--report", required=True)
    p.add_argument("--max-influences", type=int, default=4)
    p.add_argument("--min-standoff", type=float, default=MIN_STANDOFF)
    p.add_argument("--arap-controls", type=int, default=12)
    p.add_argument("--arap-lambda", type=float, default=4.0)
    p.add_argument("--arap-iters", type=int, default=12)
    p.add_argument("--arap", dest="arap", action="store_true", default=False,
                   help="allow the ARAP fallback for strongly curved spans (validated; off by default "
                        "because the rigid similarity already reaches the 3 mm shape target)")
    p.add_argument("--no-arap", dest="arap", action="store_false")
    p.add_argument("--radial", dest="radial", action="store_true", default=False,
                   help="last-resort radial stand-off push (off: it detaches thick pouches)")
    return p.parse_args(argv[sep + 1:])





# --------------------------------------------------------------------------- geometry
def components(me):
    adj = [[] for _ in range(len(me.vertices))]
    for e in me.edges:
        a, b = e.vertices
        adj[a].append(b)
        adj[b].append(a)
    seen = [False] * len(me.vertices)
    out = []
    for s in range(len(me.vertices)):
        if seen[s]:
            continue
        st = [s]
        seen[s] = True
        c = []
        while st:
            v = st.pop()
            c.append(v)
            for n in adj[v]:
                if not seen[n]:
                    seen[n] = True
                    st.append(n)
        out.append(c)
    return out


def tris_of(me):
    out = []
    for pi, poly in enumerate(me.polygons):
        vs = list(poly.vertices)
        for k in range(1, len(vs) - 1):
            out.append((vs[0], vs[k], vs[k + 1], pi))
    return out


def tan_area(a, b, c):
    return 0.5 * ((b - a).cross(c - a)).length


def bary(a, b, c, q):
    v0 = b - a
    v1 = c - a
    v2 = q - a
    d00 = v0.dot(v0)
    d01 = v0.dot(v1)
    d11 = v1.dot(v1)
    d20 = v2.dot(v0)
    d21 = v2.dot(v1)
    den = d00 * d11 - d01 * d01
    if abs(den) < 1e-16:
        return None
    u = (d11 * d20 - d01 * d21) / den
    v = (d00 * d21 - d01 * d20) / den
    return (1.0 - u - v, u, v)


def frame_of(ti, pts, tris):
    i0, i1, i2 = tris[ti][0], tris[ti][1], tris[ti][2]
    a, b, c = pts[i0], pts[i1], pts[i2]
    n = (b - a).cross(c - a)
    n = n.normalized() if n.length > 1e-12 else Vector((0, 0, 1))
    t = b - a
    t = t.normalized() if t.length > 1e-12 else Vector((1, 0, 0))
    bt = n.cross(t)
    bt = bt.normalized() if bt.length > 1e-12 else Vector((0, 1, 0))
    return Matrix((t, bt, n)).transposed(), n


def np3(v):
    return np.array([v.x, v.y, v.z], float)


def kabsch(X, Y, fix_scale=None):
    """Proper-rotation similarity X -> Y.  Returns (s_free, s, R, t)."""
    X = np.asarray(X, float)
    Y = np.asarray(Y, float)
    mx = X.mean(axis=0)
    my = Y.mean(axis=0)
    Xc = X - mx
    Yc = Y - my
    H = Xc.T @ Yc
    U, S, Vt = np.linalg.svd(H)
    d = np.sign(np.linalg.det(Vt.T @ U.T))
    D = np.diag([1.0, 1.0, d])
    R = Vt.T @ D @ U.T
    varx = float((Xc ** 2).sum())
    s_free = float((S * np.array([1.0, 1.0, d])).sum() / varx) if varx > 1e-18 else 1.0
    s = s_free if fix_scale is None else float(fix_scale)
    t = my - s * (R @ mx)
    return s_free, s, R, t


def residuals(X, Y, s, R, t):
    X = np.asarray(X, float)
    Y = np.asarray(Y, float)
    P = s * (X @ R.T) + t
    r = np.linalg.norm(P - Y, axis=1)
    return float(np.sqrt((r ** 2).mean())), float(np.percentile(r, 95))


# --------------------------------------------------------------------------- ARAP
def edge_list(me, comp):
    """Island edges as LOCAL indices into `comp` (the ARAP arrays are comp-ordered)."""
    local = {vi: j for j, vi in enumerate(comp)}
    out = []
    for e in me.edges:
        a, b = e.vertices
        if a in local and b in local:
            out.append((local[a], local[b]))
    return out


def mat_to_np(M):
    return np.array([[float(M[i][j]) for j in range(3)] for i in range(3)], float)


def farthest_points(pts, k):
    n = len(pts)
    k = min(k, n)
    P = np.array(pts)
    sel = [int(np.argmax(((P - P.mean(axis=0)) ** 2).sum(axis=1)))]
    d = np.linalg.norm(P - P[sel[0]], axis=1)
    while len(sel) < k:
        i = int(np.argmax(d))
        sel.append(i)
        d = np.minimum(d, np.linalg.norm(P - P[i], axis=1))
    return sel


def arap(p, v0, edges, targets, controls, lam=4.0, iters=12):
    """As-rigid-as-possible solve of the island, soft-bound to `targets` at `controls`.

    p, v0: (n,3) authored / initial positions.  Returns (n,3).
    """
    n = len(p)
    nbr = [[] for _ in range(n)]
    for a, b in edges:
        nbr[a].append(b)
        nbr[b].append(a)
    deg = np.array([len(x) for x in nbr], float)
    L = -np.ones((n, n))
    for a, b in edges:
        L[a, b] = 0.0
        L[b, a] = 0.0
    L[np.diag_indices(n)] = np.maximum(deg, 1.0)
    C = np.zeros((n, 3))
    for c in controls:
        C[c] = 1.0
    M = L + lam * np.diag(C[:, 0])
    M += np.eye(n) * 1e-9
    V = np.array(v0, float)
    T = np.array(targets, float)
    for _it in range(iters):
        R = np.zeros((n, 3, 3))
        for i in range(n):
            if not nbr[i]:
                R[i] = np.eye(3)
                continue
            S = np.zeros((3, 3))
            for j in nbr[i]:
                S += np.outer(p[i] - p[j], V[i] - V[j])
            U, _sv, Vt = np.linalg.svd(S)
            d = np.sign(np.linalg.det(Vt.T @ U.T))
            R[i] = Vt.T @ np.diag([1.0, 1.0, d]) @ U.T
        B = np.zeros((n, 3))
        for i in range(n):
            for j in nbr[i]:
                Rij = 0.5 * (R[i] + R[j])
                B[i] += Rij @ (p[i] - p[j])
        rhs = B + lam * C * T
        for k in range(3):
            V[:, k] = np.linalg.solve(M, rhs[:, k])
    return V


def face_flips(full_me, comp, p0, V, R):
    """Faces whose deformed normal opposes the source normal turned by R."""
    flips = 0
    nfe = 0
    flip_faces = set()
    vset = set(comp)
    for pi, p in enumerate(full_me.polygons):
        if not all(j in vset for j in p.vertices) or len(p.vertices) < 3:
            continue
        idx = [comp.index(j) for j in p.vertices]
        e0 = p0[idx[1]] - p0[idx[0]]
        e1 = p0[idx[2]] - p0[idx[0]]
        g0 = Vector(V[idx[1]] - V[idx[0]])
        g1 = Vector(V[idx[2]] - V[idx[0]])
        n0 = e0.cross(e1)
        n1 = g0.cross(g1)
        if n0.length < 1e-14 or n1.length < 1e-12:
            continue
        rn0 = R @ np3(n0.normalized())
        if float(np.dot(rn0, np3(n1.normalized()))) < 0.0:
            flips += 1
            flip_faces.add(pi)
        nfe += 1
    return flips, nfe, flip_faces


def project_outer(p, bvh, radius=0.12):
    """Nearest PRE-drape shell point on the OUTER side of the shell.

    `find_nearest` can snap a pouch vertex through a thin shell to the inside face; the
    signed offset then points inward and a rigid fit built on it plunges the island into
    the body.  When that happens, take the nearest candidate face within `radius` whose
    outward normal side the point is actually on.
    """
    loc, nor, ti, d = bvh.find_nearest(p, 0.30)
    if loc is None:
        return None
    if (p - loc).dot(nor) >= -1e-4:
        return loc, nor, ti, d
    best = None
    for (lo, no, ti2, d2) in bvh.find_nearest_range(p, radius):
        if (p - lo).dot(no) >= -1e-4 and (best is None or d2 < best[3]):
            best = (lo, no, ti2, d2)
    return best if best is not None else (loc, nor, ti, d)


def body_through(body_pts, body_normals, pts, tris, reach=0.06):
    bvh = BVHTree.FromPolygons(pts, tris, all_triangles=True)
    through = near = 0
    hits = []
    for i, p in enumerate(body_pts):
        loc, nor, idx, d = bvh.find_nearest(p, reach)
        if loc is None:
            continue
        near += 1
        s = (p - loc).dot(nor)
        if s > 0.002:
            through += 1
            hits.append((i, idx, loc, s, d))
    return through, near, hits


def push_off_body(body_pts, body_normals, pts, tris, rounds=6, clear=0.004, cap=0.045,
                  cx=None, cy=None, shoulder_top=None):
    """The shell push adopted from policeweld2 (keeps body-through at 0 M / 1 F)."""
    moves = 0
    worst = 0.0
    hist = []
    skipped = 0
    for r in range(rounds):
        th, near, hits = body_through(body_pts, body_normals, pts, tris)
        hist.append({"round": r, "body_through": th, "body_near": near})
        if th == 0:
            break
        disp = [Vector((0.0, 0.0, 0.0)) for _ in pts]
        for (bi, ti, loc, s, d) in hits:
            p = body_pts[bi]
            if shoulder_top is not None and cx is not None:
                neck = (p.z > shoulder_top - 0.005 and abs(p.x - cx) < 0.090)
                front = (cy is not None and p.y < cy - 0.080 and abs(p.x - cx) < 0.110)
                if neck or front:
                    skipped += 1
                    continue
            i0, i1, i2 = tris[ti]
            bc = bary(pts[i0], pts[i1], pts[i2], loc)
            if bc is None:
                continue
            n = body_normals[bi]
            push = min(cap, s + clear)
            for w, vi in zip(bc, (i0, i1, i2)):
                w = max(0.0, min(1.5, w))
                if w * push > disp[vi].length:
                    disp[vi] = n * (w * push)
        adj = [[] for _ in pts]
        for a, b, c in tris:
            adj[a].extend((b, c))
            adj[b].extend((a, c))
            adj[c].extend((a, b))
        for _s in range(2):
            sm = [v.copy() for v in disp]
            for i, v in enumerate(disp):
                if not adj[i]:
                    continue
                avg = sum((disp[j] for j in adj[i]), Vector()) / len(adj[i])
                if v.length > 1e-9:
                    sm[i] = (v * 0.5 + avg * 0.5)
            disp = sm
        n_moved = 0
        for i, v in enumerate(disp):
            if v.length > 1e-9:
                pts[i] = pts[i] + v
                n_moved += 1
                worst = max(worst, v.length)
        moves += n_moved
        print("  push round %d: body_through %d/%d, moved %d verts, max %.4f m"
              % (r, th, near, n_moved, worst), flush=True)
    th, near, _hits = body_through(body_pts, body_normals, pts, tris)
    hist.append({"round": rounds, "body_through": th, "body_near": near})
    return {"rounds": rounds, "moved_vertex_steps": moves, "worst_m": worst,
            "body_through_after": th, "body_near_after": near,
            "skipped_neck_or_front": skipped, "history": hist}


def eval_mesh(ob):
    dg = bpy.context.evaluated_depsgraph_get()
    eo = ob.evaluated_get(dg)
    me = eo.to_mesh()
    mw = eo.matrix_world.copy()
    rot = mw.to_3x3()
    pts = [mw @ v.co for v in me.vertices]
    nrm = [(rot @ v.normal).normalized() for v in me.vertices]
    eo.to_mesh_clear()
    return pts, nrm


# --------------------------------------------------------------------------- main
def main():
    a = args()
    bpy.ops.wm.open_mainfile(filepath=a.fit, load_ui=False)
    for ob in bpy.data.objects:
        if ob.type == "ARMATURE":
            ob.data.pose_position = "REST"
    bpy.context.view_layer.update()
    fit = bpy.data.objects.get(a.object)
    if fit is None:
        raise SystemExit("missing fitted object " + a.object)
    fit_me = fit.data
    fit_w = fit.matrix_world.copy()

    with bpy.data.libraries.load(a.shell, link=False) as (df, dt):
        dt.objects = ["Police_Shirt"]
    shell = dt.objects[0]
    if shell is None:
        raise SystemExit("no shell object")
    bpy.context.scene.collection.objects.link(shell)
    shell.name = "zz_v3_shell"
    shell_me = shell.data
    shell_w = shell.matrix_world.copy()

    with bpy.data.libraries.load(a.full, link=False) as (df, dt):
        dt.objects = ["Police_Shirt"]
    full = dt.objects[0]
    if full is None:
        raise SystemExit("no full source object")
    bpy.context.scene.collection.objects.link(full)
    full.name = "zz_v3_full"
    full_me = full.data
    full_w = full.matrix_world.copy()

    if len(shell_me.polygons) != len(fit_me.polygons):
        raise SystemExit("face count mismatch")
    if len(shell_me.vertices) != len(fit_me.vertices):
        raise SystemExit("vertex count mismatch")
    by_verts = {tuple(sorted(p.vertices)): i for i, p in enumerate(fit_me.polygons)}
    missing = sum(1 for p in shell_me.polygons if tuple(sorted(p.vertices)) not in by_verts)
    if missing:
        raise SystemExit("draped shell is not the same topology: %d faces unmatched" % missing)

    spts = [shell_w @ v.co for v in shell_me.vertices]
    fpts = [fit_w @ v.co for v in fit_me.vertices]
    tris = tris_of(shell_me)
    tri_xyz = [t[:3] for t in tris]

    # The adopted drape blend is PRE body-push; policeweld2's accepted shell had the bounded
    # body push applied in its bind stage.  Run the same push here so body-through stays
    # 0 M / 1 F and the details bind to the same final shell.
    push_rep = None
    body_name = "UMA_Human_Male" if a.object.endswith("_M") else "UMA_Human_Female"
    body = bpy.data.objects.get(body_name)
    if body is not None:
        bp, bn = eval_mesh(body)
        refs = {}
        refs_json = os.path.splitext(a.fit)[0] + ".json"
        if os.path.exists(refs_json):
            try:
                refs = json.load(open(refs_json, encoding="utf-8")).get("placement", {}).get("refs", {}) or {}
            except Exception:
                refs = {}
        push_rep = push_off_body(bp, bn, fpts, tri_xyz, rounds=6,
                                 cx=refs.get("centre_x"), cy=refs.get("centre_y"),
                                 shoulder_top=refs.get("shoulder_top_z"))
        inv_w = fit_w.inverted()
        for i, p in enumerate(fpts):
            fit_me.vertices[i].co = inv_w @ p
        fit_me.update()
        print("BODY_PUSH", push_rep["body_through_after"], "/", push_rep["body_near_after"],
              "moved", push_rep["moved_vertex_steps"], flush=True)

    post_bvh = BVHTree.FromPolygons(fpts, tri_xyz, all_triangles=True)
    pre_bvh = BVHTree.FromPolygons(spts, tri_xyz, all_triangles=True)

    tri_scale = []
    for (i0, i1, i2, pi) in tris:
        ar0 = tan_area(spts[i0], spts[i1], spts[i2])
        ar1 = tan_area(fpts[i0], fpts[i1], fpts[i2])
        s = math.sqrt(ar1 / ar0) if ar0 > 1e-12 and ar1 > 1e-12 else 1.0
        tri_scale.append(max(0.5, min(2.0, s)))

    comps = components(full_me)
    comps.sort(key=len, reverse=True)
    details = comps[1:]
    print("DETAILS", len(details), "verts", sum(len(c) for c in details), flush=True)

    shell_wts = [{g.group: g.weight for g in v.groups} for v in fit_me.vertices]

    # ---- per island: bind, fit, place
    island_data = []
    for k, comp in enumerate(details):
        p0 = [full_w @ full_me.vertices[vi].co for vi in comp]
        loc0, loc1, ti_of, h_of = [], [], [], []
        inner_fixed = 0
        for p in p0:
            hit = project_outer(p, pre_bvh)
            if hit is None:
                loc, nor, ti = p.copy(), Vector((0, 0, 1)), 0
            else:
                loc, nor, ti, _d = hit
                if (p - loc).dot(nor) < -1e-4:
                    inner_fixed += 1
            bt = bary(spts[tris[ti][0]], spts[tris[ti][1]], spts[tris[ti][2]], loc)
            if bt is None:
                bt = (1.0, 0.0, 0.0)
            i0, i1, i2 = tris[ti][0], tris[ti][1], tris[ti][2]
            a1, b1, c1 = fpts[i0], fpts[i1], fpts[i2]
            loc1.append(a1 + (b1 - a1) * bt[1] + (c1 - a1) * bt[2])
            loc0.append(loc.copy())
            ti_of.append(ti)
            h_of.append((p - loc).dot(nor))
        X = np.array([np3(q) for q in loc0])
        Y = np.array([np3(q) for q in loc1])
        s_med = float(np.median([tri_scale[t] for t in ti_of]))
        s_med = max(0.5, min(1.2, s_med))       # the stretch target caps the local scale
        # The similarity is fitted over the island's FULL bound correspondence: each authored
        # detail vertex vs the same point carried onto the draped shell by its bound face's
        # pre->post frame.  A footprint-only fit is degenerate for a flat patch (the plane
        # normal is unconstrained) and can plunge a thick pouch into the shell.
        p0a = np.array([np3(q) for q in p0])
        Yfull = np.zeros_like(p0a)
        for j, ti in enumerate(ti_of):
            F0, _n0 = frame_of(ti, spts, tris)
            F1, _n1 = frame_of(ti, fpts, tris)
            Rl = mat_to_np(F1 @ F0.transposed())
            Yfull[j] = np3(loc1[j]) + s_med * (Rl @ (np3(p0[j]) - np3(loc0[j])))
        s_free, s, R, t = kabsch(p0a, Yfull, fix_scale=s_med)
        rms_rig, p95_rig = residuals(p0a, Yfull, s, R, t)
        V = s * (p0a @ R.T) + t

        use_arap = bool(a.arap and p95_rig > RIGID_ARAP_P95 and len(comp) >= 6)
        arap_rep = None
        if use_arap:
            # per-vertex local surface rotation target (smoothed by ARAP).
            # ARAP is scale-free, so its rest shape must be the ALREADY-SCALED island.
            tg = []
            for j, ti in enumerate(ti_of):
                F0, _n0 = frame_of(ti, spts, tris)
                F1, _n1 = frame_of(ti, fpts, tris)
                Rl = mat_to_np(F1 @ F0.transposed())
                off = np3(p0[j]) - np3(loc0[j])
                tg.append(np3(loc1[j]) + s * (Rl @ off))
            edges = edge_list(full_me, comp)
            ctrl = farthest_points([np3(q) for q in p0], a.arap_controls)
            Va = arap(s * p0a, V, edges, tg, ctrl, lam=a.arap_lambda, iters=a.arap_iters)
            # shape check against the rigid result: keep ARAP only if it stays within 3 mm p95
            d_ra = np.linalg.norm(Va - V, axis=1)
            arap_rep = {"controls": len(ctrl), "max_move_vs_rigid_mm": round(float(d_ra.max()) * 1000, 2),
                        "p95_move_vs_rigid_mm": round(float(np.percentile(d_ra, 95)) * 1000, 2)}
            # a fold would show as faces opposing the rigid rotation; back off until it is clean
            Vr = V.copy()
            af = 0.5
            guard = 0
            while af > 0.01:
                cand = Vr + af * (Va - Vr)
                fl, _nf, _ff = face_flips(full_me, comp, p0, cand, R)
                if fl == 0:
                    V = cand
                    break
                af *= 0.5
                guard += 1
            else:
                V = Vr
            arap_rep["fold_guard_steps"] = guard
            arap_rep["blend"] = round(af, 3)

        # ---- stand-off >= 2 mm
        so_before = signed_standoff(V, post_bvh)
        stand_rep = None
        if use_arap:
            # smooth per-vertex push along the local shell normal (a curved span is allowed to bend)
            moved = 0.0
            for _ in range(3):
                so = signed_standoff(V, post_bvh)
                if so is None or min(so[0]) >= a.min_standoff:
                    break
                delta = np.zeros_like(V)
                for i, (d, n) in enumerate(zip(so[0], so[1])):
                    if d < a.min_standoff:
                        delta[i] = n * (a.min_standoff - d)
                        moved = max(moved, a.min_standoff - d)
                # smooth the correction over the island graph (2 passes)
                adj = [[] for _ in range(len(V))]
                for u, w in edge_list(full_me, comp):
                    adj[u].append(w)
                    adj[w].append(u)
                for _s in range(2):
                    sm = delta.copy()
                    for i, nb in enumerate(adj):
                        if nb:
                            sm[i] = 0.5 * delta[i] + 0.5 * delta[nb].mean(axis=0)
                    delta = sm
                V = V + delta
            stand_rep = {"mode": "smooth", "max_push_mm": round(moved * 1000, 2)}
        else:
            # rigid translation of the whole island along the shell normal
            total = 0.0
            for _ in range(6):
                so = signed_standoff(V, post_bvh)
                if so is None:
                    break
                d, n = so
                mn = min(d)
                if mn >= a.min_standoff:
                    break
                viol = [i for i, x in enumerate(d) if x < a.min_standoff]
                worst = min(viol, key=lambda i: d[i])
                noff = n[worst].copy()
                ln = np.linalg.norm(noff)
                if ln < 1e-6:
                    noff = np.sum([n[i] for i in viol], axis=0)
                    ln = np.linalg.norm(noff)
                if ln < 1e-6:
                    break
                noff = noff / ln
                need = max((a.min_standoff - d[i]) / max(0.35, float(np.dot(noff, n[i])))
                           for i in viol)
                need = min(need, 0.012)
                V = V + noff[None, :] * need
                total += need
            # a curved span can still leave a vertex under 2 mm; a smoothed residual push
            # keeps the patch on the surface without folding it
            so = signed_standoff(V, post_bvh)
            smooth_extra = 0.0
            radial = 0.0
            if so is not None and min(so[0]) < a.min_standoff:
                adj = [[] for _ in range(len(V))]
                for u, w in edge_list(full_me, comp):
                    adj[u].append(w)
                    adj[w].append(u)
                for _ in range(5):
                    so = signed_standoff(V, post_bvh)
                    if so is None or min(so[0]) >= a.min_standoff:
                        break
                    delta = np.zeros_like(V)
                    for i, (d, n) in enumerate(zip(so[0], so[1])):
                        if d < a.min_standoff:
                            delta[i] = n * (a.min_standoff - d)
                            smooth_extra = max(smooth_extra, a.min_standoff - d)
                    for _s in range(1):
                        sm = delta.copy()
                        for i, nb in enumerate(adj):
                            if nb:
                                sm[i] = 0.5 * delta[i] + 0.5 * delta[nb].mean(axis=0)
                        delta = sm
                    V = V + delta
                # final sub-millimetre clamp: push the last violators straight out (<= a few mm)
                so = signed_standoff(V, post_bvh)
                if so is not None and min(so[0]) < a.min_standoff:
                    d, n = so
                    for i, x in enumerate(d):
                        if x < a.min_standoff:
                            V[i] = V[i] + n[i] * (a.min_standoff - x)
                            smooth_extra = max(smooth_extra, a.min_standoff - x)
                # last resort for an island the rigid fit put inside the body: push it
                # radially away from the body's vertical axis (never deeper)
                radial = 0.0
                for _ in range(12):
                    if not a.radial:
                        break
                    so = signed_standoff(V, post_bvh)
                    if so is None or min(so[0]) >= a.min_standoff:
                        break
                    c = V.mean(axis=0)
                    u = np.array([c[0], c[1], 0.0], float)
                    lu = np.linalg.norm(u)
                    if lu < 1e-6:
                        break
                    u = u / lu
                    d, n = so
                    viol = [i for i, x in enumerate(d) if x < a.min_standoff]
                    need = max((a.min_standoff - d[i]) / max(0.35, float(np.dot(u, n[i])))
                               for i in viol)
                    need = min(need, 0.012)
                    V = V + u[None, :] * need
                    radial += need
            stand_rep = {"mode": "rigid", "translation_mm": round(total * 1000, 3)}
            if smooth_extra > 0:
                stand_rep["smooth_push_mm"] = round(smooth_extra * 1000, 2)
            if radial > 0:
                stand_rep["radial_push_mm"] = round(radial * 1000, 2)
        so_after = signed_standoff(V, post_bvh)

        # ---- normal check: island face winding vs source, after the applied rotation
        flips, nfe, flip_faces = face_flips(full_me, comp, p0, V, R)
        if flips:
            print("  island %d: %d/%d faces oppose the source winding - reversing"
                  % (k, flips, nfe), flush=True)

        island_data.append({
            "k": k, "comp": comp, "V": V, "ti": ti_of, "loc0": loc0,
            "s_free": s_free, "s": s, "s_med": s_med,
            "rms_rigid": rms_rig, "p95_rigid": p95_rig,
            "arap": use_arap, "arap_rep": arap_rep,
            "stand": stand_rep, "flips": flips, "faces": nfe,
            "flip_faces": flip_faces,
            "so_min": min(so_after[0]) if so_after else None,
            "so_p50": float(np.median(so_after[0])) if so_after else None,
            "so_before_min": min(so_before[0]) if so_before else None,
        })

    # ---- build output mesh
    bm = bmesh.new()
    bm.from_mesh(fit_me)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    uvl = bm.loops.layers.uv.active
    src_uv = full_me.uv_layers.active
    inv = fit_w.inverted()

    vmap = {}
    for isl in island_data:
        comp = isl["comp"]
        for j, vi in enumerate(comp):
            vmap[vi] = bm.verts.new(inv @ Vector(isl["V"][j].tolist()))

    for isl in island_data:
        comp = isl["comp"]
        vs = set(comp)
        for pi, p in enumerate(full_me.polygons):
            if not all(v in vs for v in p.vertices):
                continue
            try:
                nf = bm.faces.new([vmap[vi] for vi in p.vertices])
            except ValueError:
                continue
            if pi in isl["flip_faces"]:
                nf.normal_flip()
            nf.material_index = 0
            nf.smooth = True
            src_loops = list(p.loop_indices)
            for j, vi in enumerate(p.vertices):
                lp = nf.loops[j]
                lp[uvl].uv = src_uv.data[src_loops[j]].uv

    out_me = bpy.data.meshes.new(a.object + "_v3")
    bm.to_mesh(out_me)
    bm.free()
    out_me.materials.clear()
    for m in fit_me.materials:
        out_me.materials.append(m)
    out_me.update()

    out = bpy.data.objects.new(a.object + "_v3", out_me)
    out.matrix_world = fit_w
    out.parent = fit.parent
    out.parent_type = fit.parent_type
    out.matrix_parent_inverse = fit.matrix_parent_inverse.copy()
    out.matrix_world = fit_w
    for mod in fit.modifiers:
        if mod.type == "ARMATURE":
            nm = out.modifiers.new(mod.name, "ARMATURE")
            nm.object = mod.object
            nm.use_vertex_groups = True
    for vg in fit.vertex_groups:
        out.vertex_groups.new(name=vg.name)

    shell_n = len(fit_me.vertices)

    def copy_weights(dst_i, src_i):
        for g in fit_me.vertices[src_i].groups:
            out.vertex_groups[g.group].add([dst_i], g.weight, "REPLACE")

    for i in range(shell_n):
        copy_weights(i, i)

    unweighted = 0
    wsum_min, wsum_max = 9.0, -1.0
    max_inf = 0
    di = shell_n
    for isl in island_data:
        comp = isl["comp"]
        for j, vi in enumerate(comp):
            ti = isl["ti"][j]
            loc = isl["loc0"][j]
            bt = bary(spts[tris[ti][0]], spts[tris[ti][1]], spts[tris[ti][2]], loc)
            if bt is None:
                bt = (1.0, 0.0, 0.0)
            i0, i1, i2 = tris[ti][0], tris[ti][1], tris[ti][2]
            acc = {}
            for w, src in zip(bt, (i0, i1, i2)):
                if w <= 0.0:
                    continue
                for g, gw in shell_wts[src].items():
                    acc[g] = acc.get(g, 0.0) + w * gw
            if not acc:
                near = min(range(shell_n), key=lambda s: (fpts[s] - Vector(isl["V"][j].tolist())).length_squared)
                acc = dict(shell_wts[near])
            top = sorted(acc.items(), key=lambda kv: -kv[1])[:a.max_influences]
            tot = sum(v for _g, v in top)
            if tot <= 1e-12:
                unweighted += 1
            else:
                for g, gw in top:
                    out.vertex_groups[g].add([di], gw / tot, "REPLACE")
                ws = sum(gw / tot for _g, gw in top)
                wsum_min = min(wsum_min, ws)
                wsum_max = max(wsum_max, ws)
                max_inf = max(max_inf, len(top))
            di += 1

    bpy.context.scene.collection.objects.link(out)
    fit.hide_render = True
    fit.hide_viewport = True
    fit.name = "zz_shell_only"
    out.name = a.object
    bpy.context.view_layer.update()
    print("OUT", len(out_me.vertices), "v", len(out_me.polygons), "f", flush=True)

    # ---- classification + report
    waist = 1.043248 if a.race == "M" else 1.086817
    rows = []
    for isl in island_data:
        V = isl["V"]
        cx, cy, cz = (float(x) for x in V.mean(axis=0))
        if cz > 1.55 and abs(cx) > 0.09:
            cls = "D1"
        elif abs(cx) > 0.12 and cz < waist + 0.22:
            cls = "D3"
        elif cy < -0.02 and 1.18 < cz < 1.56 and abs(cx) < 0.17:
            cls = "D2"
        else:
            cls = ""
        rows.append({
            "island": isl["k"], "class": cls, "verts": len(isl["comp"]),
            "centre": [round(cx, 4), round(cy, 4), round(cz, 4)],
            "scale_free": round(isl["s_free"], 4),
            "scale_used": round(isl["s"], 4),
            "scale_median": round(isl["s_med"], 4),
            "rigid_p95_mm": round(isl["p95_rigid"] * 1000.0, 2),
            "arap": isl["arap"], "arap_rep": isl["arap_rep"],
            "standoff_mode": isl["stand"] or None,
            "standoff_before_min_mm": round(isl["so_before_min"] * 1000, 2) if isl["so_before_min"] is not None else None,
            "standoff_min_mm": round(isl["so_min"] * 1000, 2) if isl["so_min"] is not None else None,
            "standoff_p50_mm": round(isl["so_p50"] * 1000, 2) if isl["so_p50"] is not None else None,
            "normal_flips": isl["flips"], "faces": isl["faces"],
        })
    rep = {
        "race": a.race, "fit": a.fit, "out": a.out, "object": a.object,
        "shell_verts": shell_n, "detail_islands": len(details),
        "detail_verts": sum(len(c) for c in details),
        "output_verts": len(out_me.vertices), "output_faces": len(out_me.polygons),
        "min_standoff_mm": a.min_standoff * 1000,
        "body_push": push_rep,
        "arap_islands": [r["island"] for r in rows if r["arap"]],
        "unweighted": unweighted,
        "weight_sum_min": wsum_min if wsum_max >= 0 else None,
        "weight_sum_max": wsum_max if wsum_max >= 0 else None,
        "max_influences": max_inf,
        "islands": rows,
        "summary": {
            "standoff_min_mm": min(r["standoff_min_mm"] for r in rows),
            "standoff_below_2mm": sum(1 for r in rows if r["standoff_min_mm"] < 2.0),
            "normal_flips": sum(r["normal_flips"] for r in rows),
        },
    }
    os.makedirs(os.path.dirname(a.report), exist_ok=True)
    with open(a.report, "w", encoding="utf-8") as fh:
        json.dump(rep, fh, indent=1)
    print("BIND_V3", json.dumps(rep["summary"]), "arap", rep["arap_islands"], flush=True)
    for r in rows:
        print("%2d %-3s v%3d s %.3f/%.3f rg %6.2f so %6.2f/%6.2f arap=%d fl=%d"
              % (r["island"], r["class"], r["verts"], r["scale_used"], r["scale_free"],
                 r["rigid_p95_mm"], r["standoff_min_mm"], r["standoff_p50_mm"],
                 int(r["arap"]), r["normal_flips"]), flush=True)

    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=a.out)
    print("SAVED", a.out, flush=True)


def signed_standoff(V, bvh):
    d = []
    n = []
    for row in V:
        p = Vector((float(row[0]), float(row[1]), float(row[2])))
        loc, nor, idx, dist = bvh.find_nearest(p, 0.50)
        if loc is None:
            continue
        d.append((p - loc).dot(nor))
        n.append(np.array([nor.x, nor.y, nor.z], float))
    if not d:
        return None
    return d, n


main()
