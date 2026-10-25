"""Garment conforming: make a placed garment lie on the body, without tearing or spiking it.

Pure geometry, no bpy operators, no file I/O - so it can be unit-tested and reused by any pipeline.

WHY EACH STAGE EXISTS (all of these correspond to a measured defect)
--------------------------------------------------------------------
The first version of the equip pipeline only pushed vertices OUT where they were too close to the body.
Measured on the shipped shirt, that left:

  * 33 triangles facing INTO the body (7.5% of the mesh) - the authored wrinkles survive the rigid
    placement and end up pointing at the skin;
  * 6 triangles whose corners are all outside but whose middle cuts 30 mm into the body ("chords") -
    a per-vertex test cannot see these at all;
  * stand-off spread 10.4 mm on a smooth torso, i.e. a lumpy surface, because each vertex was pushed to
    exactly the stand-off with no smoothing between neighbours;
  * one edge stretched x6.35 by the sleeve rotation, which is visible as a spike.

So conforming is not one operation, it is four, in this order:

  1. PROJECT   every vertex toward the body shell (nearest point + normal * standoff). Partial strength,
               so the cloth keeps some drape instead of becoming a painted-on shell.
  2. SMOOTH    the DISPLACEMENT field over the mesh graph before applying it. Smoothing positions
               directly shrinks the garment; smoothing the offsets moves neighbours together, which is
               what keeps the surface smooth without losing volume.
  3. RELAX     tangentially - move each vertex toward its neighbours' average with the normal component
               removed, so the surface can flatten without fighting the stand-off floor.
  4. REPAIR    chords and folds by pushing the offending triangles' corners outward, bounded.

Openings are protected throughout: a shirt's collar, hem and cuffs are boundary edges, and they are
weighted down by graph distance so the garment does not seal itself onto the body like a wetsuit.
"""

import math

from mathutils import Vector


class BodySurface:
    """Nearest-point queries against an evaluated body mesh, in world space."""

    def __init__(self, verts, tris, bvh):
        self.verts = verts
        self.tris = tris
        self.bvh = bvh

    def nearest(self, p, radius=0.75):
        loc, nor, index, dist = self.bvh.find_nearest(p, radius)
        if loc is None:
            return None
        # A face normal is unreliable on a coarse body; blend with the direction actually used, which is
        # the offset from the point to the surface. Guard the degenerate case where they disagree wildly.
        direction = (p - loc)
        if direction.length < 1e-6:
            direction = nor
        return loc, nor, index, dist, direction.normalized()

    def signed(self, p, radius=1.0):
        hit = self.nearest(p, radius)
        if hit is None:
            return None
        loc, nor, index, dist, direction = hit
        return (p - loc).dot(nor), loc, nor


def topology(tris, nverts):
    """Adjacency, boundary vertices, and rings-from-boundary for a welded mesh.

    `edge_use` counts how many faces share an edge; an edge used once is a real opening. A garment
    exported as split UV corners would give every edge use=1 and every vertex "boundary" - which is why
    the caller reports the boundary size and can refuse to trust it.
    """
    adjacency = [set() for _ in range(nverts)]
    edge_use = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
            key = (i, j) if i < j else (j, i)
            edge_use[key] = edge_use.get(key, 0) + 1
    boundary = set()
    for (i, j), count in edge_use.items():
        if count == 1:
            boundary.add(i)
            boundary.add(j)

    rings = {v: 0 for v in boundary}
    frontier = list(boundary)
    depth = 0
    while frontier and depth < 12:
        depth += 1
        nxt = []
        for v in frontier:
            for n in adjacency[v]:
                if n not in rings:
                    rings[n] = depth
                    nxt.append(n)
        frontier = nxt
    return adjacency, boundary, rings


def limit_stretch(points, edges, max_ratio=1.6, passes=4, factor=0.6):
    """Pull back edges that grew beyond `max_ratio` x their AUTHORED length.

    Measured need: the shipped shirt had one edge at x6.4 of its authored length. A rotation preserves
    edge length, but both the graded sleeve drop and any per-vertex displacement (pushing a vertex out of
    the body teleports it up to 12 cm) stretch the edges around them, and a single stretched edge reads
    as a spike or a flat shelf on the render.

    The authored edge lengths are the ground truth for this surface: the cloth may move and bend, but no
    edge may become many times longer than the fabric it represents. Clamping is iterative because
    shortening one edge moves vertices that belong to other edges.
    """
    pts = [p.copy() for p in points]
    clamped = 0
    for _ in range(max(0, passes)):
        changed = 0
        for (i, j), src_len in edges:
            if i >= len(pts) or j >= len(pts) or src_len <= 1e-6:
                continue
            delta = pts[j] - pts[i]
            cur = delta.length
            limit = max_ratio * src_len
            if cur <= limit or cur <= 1e-9:
                continue
            excess = (cur - limit) * 0.5 * factor
            direction = delta / cur
            pts[i] = pts[i] + direction * excess
            pts[j] = pts[j] - direction * excess
            changed += 1
        clamped += changed
        if not changed:
            break
    return pts, {"clamped": clamped}


def clear_chords(points, tris, body, standoff=0.012, passes=3, gain=0.9, max_move=0.01,
                 total_budget=0.02):
    """Push the corners of triangles that cut through the body, until the triangle's MIDDLE clears.

    This is the defect a per-vertex test cannot see, and it survives every settle: all three corners can
    be verifiably outside while the facet between them slices through a convex bump. Measured on the
    female shirt over the bust - the render showed bright patches of body through the cloth with every
    corner outside the skin.

    Two guards, both earned by getting it wrong first:

    * pushes are AVERAGED per vertex, not summed. Summed, a vertex shared by four chorded facets got four
      pushes and was flung 23 cm off the body (measured stand-off 0.2316 m, stretch x16) - worse than the
      chord it was fixing.
    * every vertex has a `total_budget` for its whole chord-repair career. Some facets cannot be cleared
      by pushing at all (the nearest surface is on the far side of a thin limb), and without a budget the
      loop kept shoving them outward round after round: 19.6 cm of stand-off on the male shirt.
    """
    pts = [p.copy() for p in points]
    spent = [0.0] * len(pts)
    fixed = 0
    deepest = 0.0
    for _pass in range(max(0, passes)):
        acc = [Vector((0.0, 0.0, 0.0)) for _ in pts]
        count = [0] * len(pts)
        found = 0
        for tri in tris:
            corner = [pts[i] for i in tri]
            centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
            s = body.signed(centre, 1.0)
            if s is None:
                continue
            signed_d, loc, nor = s
            if signed_d >= -0.001:
                continue
            found += 1
            depth = min(max_move, (-signed_d) + standoff * 0.25)
            deepest = max(deepest, -signed_d)
            for i in tri:
                s_i = body.signed(pts[i], 1.0)
                if s_i is None:
                    continue
                acc[i] += s_i[2] * depth * gain
                count[i] += 1
        if not found:
            break
        for i, p in enumerate(pts):
            if not count[i] or spent[i] >= total_budget:
                continue
            move = acc[i] / count[i]          # average, never sum
            if move.length > max_move:
                move = move.normalized() * max_move
            room = total_budget - spent[i]
            if move.length > room:
                move = move.normalized() * room
            pts[i] = p + move
            spent[i] += move.length
        fixed += found
    return pts, {"found": fixed, "deepest": deepest, "budget_used": max(spent) if spent else 0.0}


def relax_tangential(points, tris, body, passes=8, strength=0.4, strength_per_vertex=None,
                     preserve_standoff=0.004):
    """Smooth the surface WITHOUT letting it sink into the body.

    This exists as a standalone stage because the order matters and the first order was wrong. Relaxing
    inside the conform pass, before the stand-off was established, produced a crease on the female shirt
    that the render showed plainly while every metric stayed good. Running the iron AFTER the settle
    pass fixes the creases the settle itself introduces, because by then the cloth is already on the
    surface and tangential motion can only redistribute it along that surface.

    Every pass moves each vertex toward its neighbours' average with the body-normal component removed,
    so it cannot push the cloth into the body; vertices that would fall inside `preserve_standoff` are
    simply not moved.
    """
    pts = [p.copy() for p in points]
    n = len(pts)
    adjacency = [set() for _ in range(n)]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    moved = 0
    moved_distance = 0.0
    for _pass in range(max(0, passes)):
        nxt = list(pts)
        for i in range(n):
            if not adjacency[i]:
                continue
            acc = Vector((0.0, 0.0, 0.0))
            for j in adjacency[i]:
                acc += pts[j]
            delta = (acc / len(adjacency[i])) - pts[i]
            s = body.signed(pts[i], 0.75)
            if s is None:
                nxt[i] = pts[i] + delta * strength
                continue
            delta = delta - s[2] * delta.dot(s[2])
            w = strength if strength_per_vertex is None else strength * strength_per_vertex[i]
            candidate = pts[i] + delta * w
            # never let the iron trade a crease for a penetration
            s2 = body.signed(candidate, 0.75)
            if s2 is not None and s2[0] < preserve_standoff:
                continue
            nxt[i] = candidate
            step = (candidate - pts[i]).length
            if step > 1e-9:
                moved += 1
                moved_distance += step
        pts = nxt
    return pts, {"relaxed": moved, "relaxed_distance": moved_distance}


def equidistribute(points, tris, body, standoff=0.012, passes=10, strength=0.5,
                   hold_boundary=True, near_limit=0.25, strength_per_vertex=None):
    """Spread the garment evenly over the body SURFACE by pulling each vertex toward where its
    neighbours actually are on that surface, then clamping it back to the shell.

    Why this is a different operation from `relax_tangential`: if a garment carries more material than
    the body region needs, projecting it puts several vertices on almost the same body location. That
    pile-up IS the crease - measured on the female shirt as a deep crumple over the left chest that
    every other metric scored as fine. Relaxing in 3D cannot spread a pile-up, because the vertices are
    already close in 3D; they must be spread ALONG the surface.

    So the target for each vertex is its neighbours' average PROJECTED ONTO the body and lifted to the
    stand-off, and the result is re-clamped to the shell every pass. Openings are held so the garment
    keeps its coverage instead of shrinking away from the hem and collar.
    """
    pts = [p.copy() for p in points]
    n = len(pts)
    adjacency = [set() for _ in range(n)]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    # an edge used once is a real opening
    edge_use = {}
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            key = (i, j) if i < j else (j, i)
            edge_use[key] = edge_use.get(key, 0) + 1
    boundary = set()
    for (i, j), count in edge_use.items():
        if count == 1:
            boundary.add(i)
            boundary.add(j)

    moved = 0
    moved_distance = 0.0
    for _pass in range(max(0, passes)):
        nxt = list(pts)
        for i in range(n):
            if not adjacency[i]:
                continue
            if hold_boundary and i in boundary:
                continue
            w = 1.0 if strength_per_vertex is None else max(0.0, min(1.0, strength_per_vertex[i]))
            if w <= 0.0:
                continue
            acc = Vector((0.0, 0.0, 0.0))
            for j in adjacency[i]:
                acc += pts[j]
            centre = acc / len(adjacency[i])
            s = body.signed(centre, near_limit)
            if s is None:
                continue
            _, loc, nor = s
            target = loc + nor * standoff
            candidate = pts[i] + (target - pts[i]) * (strength * w)
            s2 = body.signed(candidate, near_limit)
            if s2 is not None:
                _, loc2, nor2 = s2
                candidate = loc2 + nor2 * standoff
            step = (candidate - pts[i]).length
            nxt[i] = candidate
            if step > 1e-9:
                moved += 1
                moved_distance += step
        pts = nxt
    return pts, {"moved": moved, "boundary": len(boundary), "moved_distance": moved_distance}


def unfold(points, tris, body, standoff=0.012, passes=10, gain=0.6, max_move=0.004):
    """Push out the triangles that end up facing INTO the body, a few millimetres at a time.

    Measured: the female shirt carried 16 of these in one cluster on the chest, and they render as a
    single hard-edged dark patch - which reads as a crease or a hole, not as 16 bad facets. Every other
    metric in this file scored that shirt as acceptable, so this is the number that mattered.

    A folded facet means its three corners have crossed over onto the far side of the surface, so the fix
    is to lift those corners outward until the triangle faces the body's own normal again. Small steps
    and a per-vertex budget, because the failure mode of pushing a fold is a spike.
    """
    pts = [p.copy() for p in points]
    spent = [0.0] * len(pts)
    budget = 0.03
    found = 0
    for _pass in range(max(0, passes)):
        acc = [Vector((0.0, 0.0, 0.0)) for _ in pts]
        count = [0] * len(pts)
        this_pass = 0
        for tri in tris:
            corner = [pts[i] for i in tri]
            a, b, c = corner[0], corner[1], corner[2]
            tn = (b - a).cross(c - a)
            if tn.length < 1e-9:
                continue
            centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
            s = body.signed(centre, 1.0)
            if s is None:
                continue
            _, loc, nor = s
            if tn.normalized().dot(nor) >= 0.0:
                continue
            this_pass += 1
            for i in tri:
                si = body.signed(pts[i], 1.0)
                if si is None:
                    continue
                acc[i] += si[2]
                count[i] += 1
        found += this_pass
        if not this_pass:
            break
        for i, p in enumerate(pts):
            if not count[i] or spent[i] >= budget:
                continue
            move = acc[i] / count[i]
            if move.length > 1e-9:
                move = move.normalized() * max_move * gain
            room = budget - spent[i]
            if move.length > room:
                move = move.normalized() * room
            pts[i] = p + move
            spent[i] += move.length
    return pts, {"found": found, "budget_used": max(spent) if spent else 0.0}


def smooth_folds(points, tris, body, standoff=0.012, passes=8, strength=0.6, rings=2,
                 max_step=0.006):
    """Flatten the regions where the surface tucks back on itself.

    A "fold" here is a triangle whose normal opposes the BODY's normal at that point. Measured: 15-16 of
    them on each shirt, clustered at one shoulder, and they are what the user sees as a torn dark patch -
    proved by rendering with backface culling ON, which makes the patch vanish: it is the INSIDE of the
    cloth showing through a tuck, not a hole.

    The important part is that this smooths in 3D, including the normal component. `relax_tangential`
    deliberately removes the normal component so it cannot fight the stand-off floor - which also means it
    PRESERVES a tuck, and that is why the ironing passes never cleared these. Here the tuck itself has to
    be flattened, so plain Laplacian averaging is applied over the affected patch and a couple of rings
    around it, and then the vertices are pushed back out just far enough not to sink into the body.
    """
    pts = [p.copy() for p in points]
    n = len(pts)
    adjacency = [set() for _ in range(n)]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    def folded_vertices():
        marked = set()
        count = 0
        for tri in tris:
            corner = [pts[i] for i in tri]
            a, b, c = corner[0], corner[1], corner[2]
            tn = (b - a).cross(c - a)
            if tn.length < 1e-9:
                continue
            # divide by the real corner count: this mesh is ALL QUADS, and dividing a four-corner sum
            # by 3 put the test point off the face, which reported 146 folded facets on a garment that
            # actually had 16.
            centre = sum(corner, Vector((0.0, 0.0, 0.0))) / len(corner)
            s = body.signed(centre, 1.0)
            if s is None:
                continue
            if tn.normalized().dot(s[2]) < 0.0:
                count += 1
                marked.update(tri)
        return count, marked

    before, _ = folded_vertices()
    after = before
    for _pass in range(max(0, passes)):
        count, core = folded_vertices()
        after = count
        if not core:
            break
        # grow the region so the flattened patch blends instead of forming a hard rim
        region = set(core)
        for _ring in range(max(0, rings)):
            grown = set(region)
            for v in region:
                grown.update(adjacency[v])
            region = grown

        nxt = list(pts)
        for i in region:
            if not adjacency[i]:
                continue
            acc = Vector((0.0, 0.0, 0.0))
            for j in adjacency[i]:
                acc += pts[j]
            target = acc / len(adjacency[i])
            delta = (target - pts[i]) * strength
            if delta.length > max_step:
                delta = delta.normalized() * max_step
            candidate = pts[i] + delta
            # never trade a tuck for a penetration
            s = body.signed(candidate, 0.75)
            if s is not None and s[0] < standoff * 0.5:
                _, loc, nor = s
                candidate = loc + nor * standoff
            nxt[i] = candidate
        pts = nxt
    return pts, {"folds_before": before, "folds_after": after}


def fill_dips(points, tris, body, standoff=0.012, passes=6, gain=0.7, threshold=0.002,
              max_move=0.012):
    """Lift the vertices that sit in a local dip, where the cloth has folded into a crevice.

    Every smoothing and projection pass tried in rounds 3-11 failed on the female shirt's dark patch, and a
    face re-orientation proved it is not a shading artifact: it is the cloth dipping toward the body and
    self-shadowing. A dip is measurable per vertex without any global operation - the vertex sits BEHIND the
    average of its neighbours along the body normal - so it can be filled directly, which is narrower than
    smoothing the whole garment.

    `concavity = (mean(neighbours) - p) . body_normal`, positive when p is recessed. Vertices above
    `threshold` are pushed out by that much times `gain`, capped per pass, then the caller re-settles so the
    stand-off floor still holds.
    """
    pts = [p.copy() for p in points]
    n = len(pts)
    adjacency = [set() for _ in range(n)]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    lifted = 0
    worst = 0.0
    dips_before = 0
    for _pass in range(max(0, passes)):
        moved_this = 0
        for i in range(n):
            if not adjacency[i]:
                continue
            s = body.signed(pts[i], 0.75)
            if s is None:
                continue
            nor = s[2]
            acc = Vector((0.0, 0.0, 0.0))
            for j in adjacency[i]:
                acc += pts[j]
            dip = (acc / len(adjacency[i]) - pts[i]).dot(nor)
            if _pass == 0 and dip > threshold:
                dips_before += 1
            if dip <= threshold:
                continue
            move = nor * (dip * gain)
            if move.length > max_move:
                move = move.normalized() * max_move
            pts[i] = pts[i] + move
            lifted += 1
            moved_this += 1
            worst = max(worst, move.length)
        if not moved_this:
            break
    return pts, {"lifted": lifted, "worst": worst, "dips_before": dips_before}


def settle(points, tris, body, standoff=0.012, passes=8, smooth_passes=2,
           max_step=0.010, strength=None):
    """Raise vertices to the stand-off shell INCREMENTALLY, with the push field smoothed.

    This replaces a "teleport" clearance pass that set each offending vertex to
    `nearest surface + standoff` outright. Measured on the shirt: stretch after placement was x1.17,
    and the teleporting clearance took it to x6.42 in one call - because moving one vertex 6 cm while its
    neighbours stay put stretches every edge attached to it. A single teleported vertex is a spike.

    Instead each pass computes the push every vertex needs, smooths that push over the mesh, and applies
    only `max_step` metres of it. Several small passes converge to the same shell, but neighbours move
    together, so edges grow by millimetres per pass instead of centimetres in one.
    """
    pts = [p.copy() for p in points]
    n = len(pts)
    adjacency = [set() for _ in range(n)]
    for tri in tris:
        k = len(tri)
        for a in range(k):
            i, j = tri[a], tri[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)

    moved = 0
    worst = 0.0
    for _pass in range(max(1, passes)):
        push = []
        normals = []
        for i, p in enumerate(pts):
            s = body.signed(p, 0.75)
            if s is None:
                push.append(Vector((0.0, 0.0, 0.0)))
                normals.append(None)
                continue
            signed_d, loc, nor = s
            normals.append(nor)
            if signed_d >= standoff:
                push.append(Vector((0.0, 0.0, 0.0)))
                continue
            push.append(nor * (standoff - signed_d))

        for _ in range(max(0, smooth_passes)):
            nxt = []
            for i in range(n):
                if not adjacency[i]:
                    nxt.append(push[i])
                    continue
                acc = Vector((0.0, 0.0, 0.0))
                for j in adjacency[i]:
                    acc += push[j]
                nxt.append(push[i].lerp(acc / len(adjacency[i]), 0.5))
            push = nxt

        any_move = False
        for i in range(n):
            move = push[i]
            if strength is not None:
                move = move * strength[i]
            if move.length < 1e-6:
                continue
            if move.length > max_step:
                move = move.normalized() * max_step
            pts[i] = pts[i] + move
            moved += 1
            worst = max(worst, move.length)
            any_move = True
        if not any_move:
            break
    return pts, {"moved": moved, "worst": worst}


def conform(points, tris, body, standoff=0.012, iterations=3, stiffness=0.85,
            smooth_passes=3, relax_passes=2, relax_strength=0.35,
            boundary_scale=0.18, near_limit=0.14, chord_passes=2, chord_gain=0.55,
            fold_gain=0.25, max_move=0.06, strength=None, taubin=False, pin_boundary_rings=0):
    """Return (new_points, stats). Input points are world-space and are not modified in place.

    `strength` is an optional per-vertex multiplier, folded into every move. It is how a caller damps
    one REGION without disabling the pass: the sleeve of a T-shirt is a small tube, and projecting it
    onto the arm as hard as the torso collapses it into a flat shelf, so the sleeve is given a lower
    strength than the chest.
    """
    pts = [p.copy() for p in points]
    n = len(pts)
    adjacency, boundary, rings = topology(tris, n)

    # Both relax options are DEFAULT OFF. The module is imported lazily so the original path never
    # depends on it, and `pinned` is empty when pinning is off - the relax loop below is then the
    # original arithmetic, vertex for vertex.
    garment_relax = None
    pinned = set()
    if taubin or pin_boundary_rings > 0:
        import garment_relax as _garment_relax
        garment_relax = _garment_relax
        if pin_boundary_rings > 0:
            pinned = garment_relax.boundary_pin_set(adjacency, boundary, pin_boundary_rings)

    # boundary protection: 0 at a boundary vertex, rising to 1 a few rings in
    weight = []
    for i in range(n):
        r = rings.get(i, 99)
        if r == 0:
            w = boundary_scale
        elif r >= 4:
            w = 1.0
        else:
            t = r / 4.0
            w = boundary_scale + (1.0 - boundary_scale) * t
        if strength is not None:
            w *= strength[i]
        weight.append(w)

    stats = {"boundary_vertices": len(boundary), "projected": 0, "chords_before": 0,
             "chords_after": 0, "folds_before": 0, "folds_after": 0, "worst_move": 0.0}

    def fold_chord_counts():
        chords = folds = 0
        for tri in tris:
            corner = [pts[i] for i in tri]
            centre = sum(corner, Vector((0, 0, 0))) / len(corner)
            s = body.signed(centre)
            if s is None:
                continue
            signed_d, loc, nor = s
            if signed_d < -0.002:
                chords += 1
            a, b, c = corner[0], corner[1], corner[2]
            tn = (b - a).cross(c - a)
            if tn.length > 1e-9 and tn.normalized().dot(nor) < 0.0:
                folds += 1
        return chords, folds

    stats["chords_before"], stats["folds_before"] = fold_chord_counts()

    for _ in range(max(1, iterations)):
        # ---------------------------------------------------------------- 1. projection targets
        disp = []
        normals = []
        for i, p in enumerate(pts):
            hit = body.nearest(p, near_limit + 0.06)
            if hit is None:
                disp.append(Vector((0.0, 0.0, 0.0)))
                normals.append(None)
                continue
            loc, nor, index, dist, direction = hit
            if dist > near_limit:
                disp.append(Vector((0.0, 0.0, 0.0)))
                normals.append(nor)
                continue
            disp.append((loc + nor * standoff) - p)
            normals.append(nor)

        # ---------------------------------------------------------------- 2. smooth the OFFSETS
        for _pass in range(max(0, smooth_passes)):
            nxt = []
            for i in range(n):
                if not adjacency[i]:
                    nxt.append(disp[i])
                    continue
                acc = Vector((0.0, 0.0, 0.0))
                for j in adjacency[i]:
                    acc += disp[j]
                avg = acc / len(adjacency[i])
                nxt.append(disp[i].lerp(avg, 0.5))
            disp = nxt

        # ---------------------------------------------------------------- apply, bounded
        for i in range(n):
            if disp[i].length < 1e-9:
                continue
            move = disp[i] * (stiffness * weight[i])
            if move.length > max_move:
                move = move.normalized() * max_move
            pts[i] = pts[i] + move
            stats["worst_move"] = max(stats["worst_move"], move.length)
            stats["projected"] += 1

        # ---------------------------------------------------------------- 3. tangential relax
        if taubin:
            # Taubin's lambda|mu pair, weighted and pinned exactly like the original relax.
            pts = garment_relax.taubin_relax(
                pts, adjacency, body, relax_passes, relax_strength,
                weights=weight, pinned=pinned)
        else:
            for _pass in range(max(0, relax_passes)):
                nxt = list(pts)
                for i in range(n):
                    if i in pinned or not adjacency[i]:
                        continue
                    acc = Vector((0.0, 0.0, 0.0))
                    for j in adjacency[i]:
                        acc += pts[j]
                    avg = acc / len(adjacency[i])
                    delta = avg - pts[i]
                    hit = body.nearest(pts[i])
                    if hit is not None:
                        delta = delta - hit[1] * delta.dot(hit[1])
                    nxt[i] = pts[i] + delta * relax_strength * weight[i]
                pts = nxt

    # ---------------------------------------------------------------- 4. repair chords and folds
    for _pass in range(max(0, chord_passes)):
        push = [Vector((0.0, 0.0, 0.0)) for _ in range(n)]
        touched = [False] * n
        for tri in tris:
            corner = [pts[i] for i in tri]
            centre = sum(corner, Vector((0, 0, 0))) / len(corner)
            s = body.signed(centre)
            if s is None:
                continue
            signed_d, loc, nor = s
            a, b, c = corner[0], corner[1], corner[2]
            tn = (b - a).cross(c - a)
            inward = signed_d < -0.002
            folded = tn.length > 1e-9 and tn.normalized().dot(nor) < 0.0
            if not (inward or folded):
                continue
            gain = chord_gain if inward else fold_gain
            depth = max(0.0, -signed_d) + (standoff * 0.5 if folded else 0.0)
            for i in tri:
                s_i = body.signed(pts[i])
                if s_i is None:
                    continue
                push[i] += s_i[2] * depth * gain
                touched[i] = True
        for i in range(n):
            if not touched[i]:
                continue
            move = push[i] * weight[i]
            if move.length > 0.03:
                move = move.normalized() * 0.03
            pts[i] = pts[i] + move

    stats["chords_after"], stats["folds_after"] = fold_chord_counts()
    return pts, stats
