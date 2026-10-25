"""SNAP a fitted glove onto a reference glove, so the pipeline's result IS the sculpt instead of resembling it.

WHY A COPY BY INDEX AND NOT A PROJECTION. Four proximity-based strategies were measured on the real reference, and
every one traded the same three properties against each other:

    (a) nearest SURFACE projection   0.00 mm mean, 25/1025 face centres   <- exact, but folds the thumb web
    (b) greedy global assignment     185.2 mm worst move, 76 centres      <- cascades from one wrong pair
    (c) surface-GROWN one-to-one     132 of 521 matched, 90 centres       <- growth stalls after the seed
    (d) facing-tested projection     2.15 mm, 152 rejected, 43 centres    <- no fold, but 152 loose vertices

The fault is shared: all four decide correspondence by DISTANCE, and across the web between the thumb and the palm
the nearest point is the wrong part of the glove. Tightening the distance cannot fix that, because the wrong pair is
usually the closest one.

WHAT THIS DOES INSTEAD. Both meshes are the same authored shell (521 verts, 512 faces), so the mapping is not a
decision at all: the i-th vertex of the source island IS the i-th vertex of the reference, and the job is to copy its
position. That is verified rather than assumed - the island's faces are re-indexed into vertex order and compared
with the reference's faces, and the copy runs ONLY when they match. A different vertex count or face order means an
inserted vertex, which shifts every index after it, so the pass sets `stats["why"]` and returns the points untouched
rather than copying onto the wrong vertices.

The opposite hand is the same copy onto the reference mirrored about the plane halfway between the two islands, and
it refuses the same way: the orders are index-parallel only if the best insertion point scores under 5 mm rms, and
`stats["mirror_why"]` carries the measured number when it does not.

The residual reports the honest measure of that claim: `before_mm` and `after_mm` are sampled over the same island at
the same step, and any copied pair further apart than `SUSPECT` is a vertex whose index disagreed, counted as such.

    from glove_snap import snap_to_reference
    points, stats = snap_to_reference(points, tris, "ref.blend|Object_Name", say=log)
"""
import os

import bpy
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree

ROUNDS = 10
# ZERO: the result must be IDENTICAL to the reference. Smoothing trades exactness for a cleaner surface; at 12 passes
# it read 4.22 mm mean distance, which is a resemblance. Raise it only if a reference's faceting is unacceptable.
SMOOTH = 0
# A matched pair further apart than this after the rigid alignment means the vertex order disagreed somewhere.
SUSPECT = 0.020


def _kabsch(src, dst):
    cs, cd = src.mean(axis=0), dst.mean(axis=0)
    u, _s, vt = np.linalg.svd((src - cs).T @ (dst - cd))
    d = np.sign(np.linalg.det(vt.T @ u.T))
    r = vt.T @ np.diag([1.0, 1.0, d]) @ u.T
    return r, cd - r @ cs


def _load_reference(spec):
    """'<blend path>|<object name>' -> world points and polygons. APPENDED, so a parented object keeps its frame:
    loaded bare, a rigged glove loses its parent and its world transform collapses to the local basis."""
    path, _, name = spec.rpartition("|")
    path, name = os.path.abspath(path.strip()), name.strip()
    if not os.path.exists(path):
        raise RuntimeError("reference %s does not exist" % path)
    if bpy.data.objects.get(name) is None:
        bpy.ops.wm.append(filepath=os.path.join(path, "Object", name),
                          directory=os.path.join(path, "Object") + os.sep, filename=name)
        bpy.context.view_layer.update()
    ob = bpy.data.objects.get(name)
    if ob is None:
        raise RuntimeError("append produced no object %r" % name)
    dg = bpy.context.evaluated_depsgraph_get()
    ev = ob.evaluated_get(dg)
    me = ev.to_mesh()
    mw = ob.matrix_world
    pts = [mw @ v.co for v in me.vertices]
    polys = [tuple(p.vertices) for p in me.polygons]
    ev.to_mesh_clear()
    return pts, polys


def _adjacency(polys, only=None):
    adj = {}
    for face in polys:
        if only is not None and any(i not in only for i in face):
            continue
        for k in range(len(face)):
            a, b = face[k], face[(k + 1) % len(face)]
            adj.setdefault(a, set()).add(b)
            adj.setdefault(b, set()).add(a)
    return adj


def _nearest_rms(tree, pts, step=1):
    total, n = 0.0, 0
    for p in pts[::step]:
        loc, _nor, _idx, _d = tree.find_nearest(p, 1.0)
        if loc is not None:
            total += (p - loc).length
            n += 1
    return total / max(1, n)


def snap_to_reference(points, tris, spec, rig=None, say=None, rounds=ROUNDS, smooth=SMOOTH):
    stats = {"why": "", "before_mm": 0.0, "after_mm": 0.0, "moved": 0, "worst": 0.0,
             "matched": 0, "suspect": 0, "order_src": 0, "order_ref": 0}
    try:
        rpts, rpolys = _load_reference(spec)
    except Exception as exc:                       # a probe-quality pass must report, never take the fit down
        stats["why"] = str(exc)
        if say is not None:
            say("      glove snap SKIPPED: %s" % exc)
        return points, stats
    if not rpts or len(points) < 8:
        stats["why"] = "empty reference or empty glove"
        return points, stats

    count = len(points)
    adj_all = _adjacency(tris)
    seen, islands = set(), []
    for start in adj_all:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for u in adj_all[v]:
                if u not in seen:
                    seen.add(u)
                    stack.append(u)
        islands.append(comp)
    ref_ctr = Vector((float(np.mean([p.x for p in rpts])), float(np.mean([p.y for p in rpts])),
                      float(np.mean([p.z for p in rpts]))))
    use = min(islands, key=lambda c: ((sum((points[i] for i in c), Vector()) / len(c)) - ref_ctr).length)
    use_set = set(use)
    src = np.array([[points[i].x, points[i].y, points[i].z] for i in use])
    ref = np.array([[p.x, p.y, p.z] for p in rpts])
    tree = BVHTree.FromPolygons(rpts, rpolys, all_triangles=False)
    # THE SAME VERTICES ON BOTH SIDES OF THE LINE. `before_mm` and `after_mm` must describe one island at one step,
    # or the pass compares a hand against a whole garment: the mirror block below moves the opposite hand onto a
    # mirrored target a hand-to-hand gap away from THIS reference, and those vertices would dominate the "after"
    # number, so the one quality statement this pass makes would be apples-to-oranges.
    step = max(1, len(use) // 200)
    stats["before_mm"] = _nearest_rms(tree, [points[i] for i in use], step=step) * 1000.0

    # 1. rigid ICP, so the rank match starts from the same pose
    r_tot, t_tot = np.eye(3), ref.mean(axis=0) - src.mean(axis=0)
    for _round in range(rounds):
        moved = src @ r_tot.T + t_tot
        near = np.empty_like(moved)
        for i, p in enumerate(moved):
            near[i] = ref[np.argmin(((ref - p) ** 2).sum(axis=1))]
        r_inc, t_inc = _kabsch(moved, near)
        r_tot = r_inc @ r_tot
        t_tot = r_inc @ t_tot + t_inc
    aligned = list(points)
    for j, i in enumerate(use):
        aligned[i] = Vector((src @ r_tot.T + t_tot)[j])

    adj_src = _adjacency(tris, only=use_set)      # the optional smoothing pass below is its only reader
    # 2. COPY BY VERTEX ORDER - no correspondence to solve.
    #
    # The six proximity strategies above all failed for the same reason: they had to DECIDE which reference vertex
    # belongs to which, and across the thumb/palm web proximity decides wrongly. But both meshes are the same
    # authored shell, so the mapping is not a decision at all - the i-th vertex of the island IS the i-th vertex of
    # the reference, and the job is to copy its position. That is verified rather than assumed: the island's faces
    # are re-indexed into vertex order and compared with the reference's faces, and the copy runs ONLY if they
    # match. When they do, it is exact by construction - no caps, no facing test, no solver, and nothing that can
    # fold a web, because no two vertices are ever swapped.
    order_src = sorted(use)                       # the mesh's own vertex order, which is the reference's too
    order_ref = list(range(len(rpts)))
    island_rank = {g: r for r, g in enumerate(order_src)}
    mine_faces = sorted(tuple(sorted(island_rank[i] for i in face))
                        for face in tris if all(i in island_rank for i in face))
    their_faces = sorted(tuple(sorted(face)) for face in rpolys)
    same = mine_faces == their_faces
    stats["order_src"], stats["order_ref"] = len(order_src), len(order_ref)
    stats["topology"] = "identical" if same else "DIFFERS (%d faces against %d)" % (len(mine_faces),
                                                                                    len(their_faces))
    if not same or len(order_src) != len(order_ref):
        # REFUSE, DO NOT COPY. The i-th island vertex is the i-th reference vertex only while the faces agree; one
        # inserted vertex shifts every index after it, which is what scrambled the mirrored hand into 153 face
        # centres inside the body (14.93 %). `capture_glove_field` refuses on this same comparison, so the verdict
        # decides whether the copy runs - not just what the log says.
        stats["why"] = ("topology differs (%d faces against %d, %d verts against %d) - refusing the "
                        "vertex-for-vertex copy that would be applied to the wrong vertices; point `glove_snap` "
                        "at a reference of the same authored shell (same vertex count and face order), or clear "
                        "it for this item"
                        % (len(mine_faces), len(their_faces), len(order_src), len(order_ref)))
        if say is not None:
            say("      glove snap REFUSED: %s" % stats["why"])
        return points, stats
    pairs = min(len(order_src), len(order_ref))
    delta = [Vector((0.0, 0.0, 0.0)) for _ in range(count)]
    suspect = 0
    for rank in range(pairs):
        i, j = order_src[rank], order_ref[rank]
        d = Vector(ref[j]) - aligned[i]           # ALIGNED: the ICP frame is what makes the copy land on the target
        delta[i] = d
        if d.length > SUSPECT:
            suspect += 1
    stats["matched"] = pairs
    stats["suspect"] = suspect

    # 3. optional field smoothing (0 by default: exactness is the point)
    if smooth > 0:
        for _pass in range(smooth):
            nxt = list(delta)
            for v in use:
                n = adj_src.get(v)
                if not n:
                    continue
                total = Vector((0.0, 0.0, 0.0))
                for u in n:
                    total += delta[u]
                nxt[v] = total / len(n)
            delta = nxt

    # 4. THE OTHER HAND: MIRROR THE REFERENCE AND COPY THE SAME WAY. The artist sculpted one hand; the opposite one
    # is its mirror image on a symmetric body, so a mirrored reference gives a target for the other island with no
    # second sculpt and no correspondence search. Copied BY VERTEX ORDER for the same reason as the first hand: an
    # index is not a decision, so nothing here can pair a thumb with a palm.
    #
    # THE MIRROR PLANE COMES FROM THE TWO ISLANDS, NOT FROM THE SIGN OF WORLD X. `glove_register` records why a
    # centroid sign cannot name a hand - "world X cannot answer this, because both of the female's hands sit at
    # positive X" - and the master pair itself sits at +0.47 X (`docs/handoff-gloves.md` section 4), where a product
    # of two positive centroids skips every island; a reference centroid near x = 0 skips them all as well. Halfway
    # between the island that was used and this one IS the plane that maps one onto the other, so it is measured
    # rather than assumed - in whatever frame the body sits in - and the rms below still decides whether the two
    # orders run parallel at all.
    use_ctr = sum((points[i] for i in use), Vector()) / len(use)
    for other in islands:
        if other is use or len(other) < 8:
            continue
        octr = sum((points[i] for i in other), Vector()) / len(other)
        plane = 0.5 * (use_ctr.x + octr.x)
        order_o = sorted(other)
        # ONE EXTRA VERTEX, SO TRY EVERY INSERTION POINT. The left island has 522 vertices against the reference's 521
        # - a duplicated seam vertex - which is why a blind index copy shredded it into a fan. With exactly ONE
        # extra vertex the misalignment is a single integer, so the insertion point can be searched instead of
        # solved: copy with each candidate skip, keep the one that puts the two meshes closest, and report that
        # error. This is "as close as it can get" for a defect of exactly this shape.
        mirror = [Vector((2.0 * plane - p[0], p[1], p[2])) for p in ref]
        o_src = np.array([[points[i].x, points[i].y, points[i].z] for i in order_o])
        o_ref = np.array([[p.x, p.y, p.z] for p in mirror])
        r2, t2 = np.eye(3), o_ref.mean(axis=0) - o_src.mean(axis=0)
        for _round in range(rounds):
            mv = o_src @ r2.T + t2
            near = np.empty_like(mv)
            for i2, p2 in enumerate(mv):
                near[i2] = o_ref[np.argmin(((o_ref - p2) ** 2).sum(axis=1))]
            ri, ti = _kabsch(mv, near)
            r2 = ri @ r2
            t2 = ri @ t2 + ti
        o_al = o_src @ r2.T + t2
        R = np.array([[p.x, p.y, p.z] for p in mirror])
        n_o, n_r = len(order_o), len(mirror)
        best = None
        # EVERY INSERTION POINT, INCLUDING NONE. `max(1, n_o - n_r) + 1` offered two candidates on the measured pair
        # (522 against 521) - skip 0 or skip 1 - and one when the counts are equal, where the identity mapping
        # (skip == n_o, nothing inserted) was unreachable, so a genuinely index-parallel island could never score
        # zero. The full search is cheap: n_o + 1 candidates of an O(n_r) rms, a few milliseconds here.
        for skip in range(0, n_o + 1):
            idx = np.arange(n_r) + (np.arange(n_r) >= skip)
            idx = idx[idx < n_o]
            err = float(np.sqrt((((o_al[idx] - R[:len(idx)]) ** 2).sum(axis=1)).mean()))
            if best is None or err < best[0]:
                best = (err, skip, idx)
        err, skip, idx = best
        stats["mirror_candidates"] = n_o + 1
        mpairs = len(idx)
        # REFUSE WHEN THE ORDER IS WRONG. A mirrored copy is only valid if the two islands really are index-parallel.
        # Measured on this pair the best of TWO insertion points still landed at 60.98 mm rms, which says the left
        # island's vertex order is not the right's at all - so the mirror is skipped and the log carries the number,
        # rather than scrambling the left hand (it put 153 face centres inside the body, 14.93 %). The search above
        # now covers every candidate, so the number reported is the best a defect of this shape can reach.
        if err > 0.005:
            if "mirror_pairs" not in stats:            # keep the refusal that belongs to the reported result
                stats["mirror_why"] = ("%d pair(s) at skip %d still %.2f mm rms apart - the vertex order is not "
                                       "parallel, so a mirrored copy would be wrong"
                                       % (mpairs, skip, err * 1000.0))
            continue
        obad = 0
        for rank in range(mpairs):
            d = Vector(R[rank]) - Vector(o_al[idx[rank]])
            delta[order_o[idx[rank]]] = d
            if d.length > SUSPECT:
                obad += 1
        stats["mirror_pairs"] = mpairs
        stats["mirror_suspect"] = obad
        stats["mirror_slack"] = n_o - mpairs
        stats["mirror_skip"] = skip
        stats["mirror_err_mm"] = err * 1000.0

    if "mirror_pairs" not in stats and "mirror_why" not in stats:
        # SAY WHICH IT WAS. "0 mirrored pair(s) at skip 0 (0.00 mm rms)" is what an island that needed nothing looks
        # like, so a pass that never had a second island must not print that line alone.
        stats["mirror_skipped"] = "no second island in the mesh - nothing to mirror onto"

    out = []
    for i in range(count):
        if delta[i].length > 1e-6:
            stats["moved"] += 1
            stats["worst"] = max(stats["worst"], delta[i].length)
        out.append(aligned[i] + delta[i])

    stats["after_mm"] = _nearest_rms(tree, [out[i] for i in use], step=step) * 1000.0
    if say is not None:
        say("      glove snap: %d of %d vert(s) moved, worst %.1f mm, mean distance to the reference %.2f mm "
            "(was %.2f mm)" % (stats["moved"], count, stats["worst"] * 1000.0, stats["after_mm"],
                               stats["before_mm"]))
        _mwhy = stats.get("mirror_why") or stats.get("mirror_skipped")
        say("      glove snap: the opposite hand took %d mirrored pair(s) at skip %d (%.2f mm rms) of %d insertion "
            "point(s) tried, %d pair(s) more than %.0f mm apart before the copy, %d vertex/vertices left over"
            % (stats.get("mirror_pairs", 0), stats.get("mirror_skip", 0), stats.get("mirror_err_mm", 0.0),
               stats.get("mirror_candidates", 0), stats.get("mirror_suspect", 0), SUSPECT * 1000.0,
               stats.get("mirror_slack", 0))
            + ("; SKIPPED: %s" % _mwhy if _mwhy else ""))
        say("      glove snap: %d vertex pair(s) copied by order (%d source / %d reference), topology %s, %d pair(s) "
            "further apart than %.0f mm before the copy%s"
            % (stats["matched"], stats["order_src"], stats["order_ref"], stats["topology"], suspect,
               SUSPECT * 1000.0, "; WHY: %s" % stats["why"] if stats["why"] else ""))
    return out, stats
