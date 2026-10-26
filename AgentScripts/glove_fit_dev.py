"""Fit the SWAT gloves to the hands: wrist-rim frame + roll search + conform. Isolated dev loop.

    blender -b clothes-fit\build27.blend --python AgentScripts\glove_fit_dev.py -- \
        --out clothes-fit\gloves\dev\v1.blend --report clothes-fit\gloves\dev\v1.txt

WHY THIS EXISTS, separately from `EquipClothesOnUmaBody.place_gloves`.

The placer decides the glove's WRIST as "the source vertex nearest the body's wrist". The source pair is laid
out with the fingertips nearer that point than the cuff, so the glove is placed BACKWARDS (cuff over fingers).
It also aims the glove along the FOREARM while this body's hand bone drops ~40 degrees below that line, and it
leaves the ROLL arbitrary because it maps one vector onto another.

So the frame is rebuilt from the glove's OWN landmarks:

  * the wrist is the 16-vertex boundary loop at the open cuff (measured: 32 boundary edges = two loops);
  * the long axis is the loop's own plane normal, oriented toward the glove's bulk;
  * the ROLL is not guessed - it is the one that puts the glove's cloth nearest the hand, searched in 5-degree
    steps and reported with its runner-up so an ambiguous hand cannot be mistaken for a solved one.

Only after that is the cloth projected onto the hand (`garment_fit.conform`), which is the same machinery the
shirt uses. Positions only: every vertex keeps its index, so weights and material slots are untouched.
"""

import math
import os
import sys

import bpy
import numpy
from mathutils import Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, "..", "scripts", "blender"))

import garment_fit  # noqa: E402


def say(message=""):
    print(message, flush=True)


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


# ----------------------------------------------------------------------------- geometry helpers


def adjacency(nverts, polygons):
    rows = [set() for _ in range(nverts)]
    for poly in polygons:
        for i, a in enumerate(poly):
            b = poly[(i + 1) % len(poly)]
            rows[a].add(b)
            rows[b].add(a)
    return [sorted(row) for row in rows]


def local_adjacency(indices, adj):
    where = {g: l for l, g in enumerate(indices)}
    return [[where[j] for j in adj[g] if j in where] for g in indices]


def edge_counts(polygons, subset=None):
    counts = {}
    for poly in polygons:
        if subset is not None and not all(i in subset for i in poly):
            continue
        for i in range(len(poly)):
            a, b = poly[i], poly[(i + 1) % len(poly)]
            key = (a, b) if a < b else (b, a)
            counts[key] = counts.get(key, 0) + 1
    return counts


def boundary_loops(polygons, nverts):
    """Each open rim as an ordered loop. A 16-vertex cuff is the wrist landmark this fit needs."""
    counts = edge_counts(polygons)
    edges = [e for e, c in counts.items() if c == 1]
    by_vertex = {}
    for a, b in edges:
        by_vertex.setdefault(a, []).append(b)
        by_vertex.setdefault(b, []).append(a)
    loops, seen = [], set()
    for start in by_vertex:
        if start in seen:
            continue
        loop, current, previous = [start], start, None
        seen.add(start)
        while True:
            nxt = [j for j in by_vertex[current] if j != previous]
            if not nxt:
                break
            step = nxt[0]
            if step == start:
                break
            if step in seen:
                break
            loop.append(step)
            seen.add(step)
            previous, current = current, step
        if len(loop) >= 4:
            loops.append(loop)
    return loops


def plane_through(points, indices):
    """Centroid and unit normal of a boundary ring, by PCA of the ring's own points."""
    arr = numpy.asarray([[points[i].x, points[i].y, points[i].z] for i in indices])
    centre = arr.mean(axis=0)
    if len(indices) < 3:
        return Vector(centre), Vector((0.0, 0.0, 1.0)), 0.0
    values, vectors = numpy.linalg.eigh(numpy.cov(arr - centre, rowvar=False))
    normal = Vector(vectors[:, int(numpy.argmin(values))]).normalized()
    radius = float(numpy.mean(numpy.linalg.norm(arr - centre, axis=1)))
    return Vector(centre), normal, radius


def pca_axis(points):
    arr = numpy.asarray([[p.x, p.y, p.z] for p in points])
    centre = arr.mean(axis=0)
    values, vectors = numpy.linalg.eigh(numpy.cov(arr - centre, rowvar=False))
    return Vector(vectors[:, int(numpy.argmax(values))]).normalized(), Vector(centre)


def triangulate(polygons):
    tris = []
    for poly in polygons:
        for i in range(1, len(poly) - 1):
            tris.append((poly[0], poly[i], poly[i + 1]))
    return tris


# ----------------------------------------------------------------------------- body side


def evaluated(obj, depsgraph):
    ev = obj.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    matrix = ev.matrix_world.copy()
    points = [matrix @ v.co for v in mesh.vertices]
    polys = [tuple(p.vertices) for p in mesh.polygons]
    ev.to_mesh_clear()
    return points, polys


def body_surface(body, depsgraph):
    ev = body.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    matrix = ev.matrix_world.copy()
    points = [matrix @ v.co for v in mesh.vertices]
    normals = [(matrix.to_3x3() @ v.normal).normalized() for v in mesh.vertices]
    polys = [tuple(p.vertices) for p in mesh.polygons]
    ev.to_mesh_clear()
    tris = triangulate(polys)
    bvh = BVHTree.FromPolygons([tuple(p) for p in points], tris, all_triangles=True, epsilon=0.0)
    return garment_fit.BodySurface(points, tris, bvh), points, normals


def hand_frame(arm, side):
    bones = arm.data.bones
    mw = arm.matrix_world

    def head(name):
        return mw @ bones[name].head_local

    def tail(name):
        return mw @ bones[name].tail_local

    wrist = head(side + "Hand")
    middle = [b for b in bones.keys() if b.startswith(side + "HandFinger03") and b.endswith("_03")]
    if not middle:
        raise SystemExit("finger bones missing for %s" % side)
    tip = tail(middle[0])
    direction = (tip - wrist).normalized()
    bases, tips = [], []
    thumb_side = Vector((0.0, 0.0, 0.0))
    for number in range(1, 6):
        stem = "%sHandFinger%02d" % (side, number)
        if (stem + "_01") in bones.keys():
            bases.append(head(stem + "_01"))
            if number == 5:
                thumb_side = head(stem + "_01") - wrist
        if (stem + "_03") in bones.keys():
            tips.append(tail(stem + "_03"))
    thumb_side = thumb_side - direction * thumb_side.dot(direction)
    thumb_side.normalize()
    return dict(side=side, wrist=wrist, direction=direction, length=(tip - wrist).length, tip=tip,
                thumb_side=thumb_side, landmarks=[wrist] + bases + tips, bases=bases, tips=tips)


# ----------------------------------------------------------------------------- glove side


def glove_units(points, polys, adj, label):
    """Split the pair into units by their own wrist rims. One rim = one glove."""
    loops = boundary_loops(polys, len(points))
    say("      %s boundary loops: %s" % (label, [len(loop) for loop in loops]))
    if len(loops) >= 2:
        rims = []
        for loop in sorted(loops, key=len, reverse=True)[:4]:
            centre, normal, radius = plane_through(points, loop)
            rims.append(dict(loop=loop, centre=centre, normal=normal, radius=radius))
        # one rim per glove, and each glove's vertices are the ones whose rim is theirs
        clusters = []
        for rim in rims:
            ring = set(rim["loop"])
            members, stack = set(), [next(iter(ring))]
            stack = list(ring)
            while stack:
                i = stack.pop()
                if i in members:
                    continue
                members.add(i)
                for j in adj[i]:
                    if j not in members:
                        stack.append(j)
            clusters.append((rim, sorted(members)))
        return clusters
    # fallback: split the pair at the largest x gap, and find the flat end of each half
    order = sorted(range(len(points)), key=lambda i: points[i].x)
    xs = [points[i].x for i in order]
    gap, cut = 0.0, len(xs) // 2
    for i in range(1, len(xs)):
        if xs[i] - xs[i - 1] > gap:
            gap, cut = xs[i] - xs[i - 1], i
    halves = [order[:cut], order[cut:]]
    out = []
    for idx in halves:
        axis, centre = pca_axis([points[i] for i in idx])
        lo = min(points[i].dot(axis) for i in idx)
        hi = max(points[i].dot(axis) for i in idx)
        wrist_end = lo if len(idx) % 2 == 0 else lo
        sel = [i for i in idx if points[i].dot(axis) - lo < (hi - lo) * 0.05]
        c = sum((points[i] for i in sel), Vector()) / len(sel)
        out.append((dict(loop=sel, centre=c, normal=-axis, radius=0.05), idx))
    return out


def glove_frame(points, rim, members, label, thumb_adjacency=None, thumb_source=None):
    """Wrist = the NARROWEST section between the cuff hem and the hand, not the hem itself.

    Measured on the source: the cuff is 0.216 m across at its hem, the wrist pinches to ~0.14 m at z=-0.19, and
    the knuckles widen to 0.435 m at z=+0.15. Seating the HEM on the wrist bone therefore pushes the whole hand
    0.08 m up the forearm and lets the fingertips out of the glove; seating the pinch puts the cuff back on the
    forearm, which is where a gauntlet belongs.
    """
    centre = rim["centre"]
    normal = rim["normal"].copy()
    bulk = sum((points[i] for i in members), Vector()) / len(members)
    if (bulk - centre).dot(normal) < 0.0:
        normal = -normal
    span = max((points[i] - centre).dot(normal) for i in members)
    # radius profile from the hem, coarse and smoothed: the mesh is ~1.5 cm between vertices
    samples = []
    for k in range(0, 36):
        at = span * k / 35.0 * 0.40
        slab = [points[i] for i in members if abs((points[i] - centre).dot(normal) - at) <= 0.025]
        if len(slab) >= 6:
            values = []
            for p in slab:
                rel = p - centre
                rel -= normal * rel.dot(normal)
                values.append(rel.length)
            values.sort()
            samples.append((at, values[len(values) // 2]))
    wrist_at = 0.0
    if len(samples) >= 3:
        # a local minimum, preferring the first third of the cuff-hand transition
        for index in range(1, len(samples) - 1):
            if samples[index][1] <= samples[index - 1][1] and samples[index][1] <= samples[index + 1][1]:
                wrist_at = samples[index][0]
                break
    wrist = centre + normal * wrist_at
    reach = max((points[i] - wrist).dot(normal) for i in members)

    # THUMB SIDE, from the glove's OWN THUMB TUBE - not from its widest lateral point.
    #
    # The first version took the most lateral vertex of the band just past the wrist. Rendered with the five
    # segments painted in five colours, that is the PINKY side: the glove's fingers fan across the palm and the
    # widest point is the little-finger knuckle, on the opposite side from the thumb. Every fit built on that
    # vector was therefore rolled ~180 degrees, which is why the fingers never landed on the fingers and why
    # five different local warps all failed the same way.
    #
    # The thumb is the one finger tube that is already SEPARATE this close to the wrist, so it can be measured
    # rather than guessed: cut the unit at 0.42 of its reach and take the small component.
    thumb = None
    if thumb_adjacency is not None and thumb_source == "tube":
        seeds = segment_tubes(points, thumb_adjacency, wrist, normal, reach * 0.42, minimum=10)
        if len(seeds) >= 2:
            small = min(seeds, key=len)
            rel = (sum((points[i] for i in small), Vector()) / len(small)) - wrist
            rel -= normal * rel.dot(normal)
            if rel.length > 1e-6:
                thumb = rel.normalized()
                say("      %s thumb from its own tube: %d verts, direction (%+.2f,%+.2f,%+.2f)"
                    % (label, len(small), thumb.x, thumb.y, thumb.z))
    if thumb is None:
        band = [i for i in members
                if 0.05 * reach <= (points[i] - wrist).dot(normal) <= 0.32 * reach]
        if not band:
            band = list(members)
        best, thumb = -1.0, normal.orthogonal()
        for i in band:
            rel = points[i] - wrist
            rel -= normal * rel.dot(normal)
            if rel.length > best:
                best, thumb = rel.length, rel
        thumb.normalize()
        say("      %s thumb FELL BACK to the widest lateral point (no separate tube found)" % label)
    say("      %s rim n=%d centre=(%+.3f,%+.3f,%+.3f) axis=(%+.2f,%+.2f,%+.2f) reach=%.4f"
        % (label, len(rim["loop"]), centre.x, centre.y, centre.z, normal.x, normal.y, normal.z, reach))
    say("      %s wrist pinch at +%.4f m (hem->hand), thumb=(%+.2f,%+.2f,%+.2f)"
        % (label, wrist_at, thumb.x, thumb.y, thumb.z))
    return wrist, normal, thumb, reach


# ----------------------------------------------------------------------------- finger-aware shrink


def nearest_on_segment(point, a, b):
    ab = b - a
    denom = ab.dot(ab)
    if denom < 1e-12:
        return a, (point - a).length
    t = max(0.0, min(1.0, (point - a).dot(ab) / denom))
    q = a + ab * t
    return q, (point - q).length


def skeleton_segments(arm, side):
    """Every segment a finger tube can belong to, in the order a glove would meet them."""
    bones = arm.data.bones
    mw = arm.matrix_world

    def head(name):
        return mw @ bones[name].head_local

    def tail(name):
        return mw @ bones[name].tail_local

    segments = [("forearm", head(side + "ForeArm"), head(side + "Hand")),
                ("palm", head(side + "Hand"), tail(side + "Hand"))]
    for number in range(1, 6):
        stem = "%sHandFinger%02d" % (side, number)
        for joint in (1, 2, 3):
            name = "%s_%02d" % (stem, joint)
            if name in bones.keys():
                segments.append((name, head(name), tail(name)))
    return segments


def nearest_segment(point, segments):
    best = None
    for name, a, b in segments:
        q, distance = nearest_on_segment(point, a, b)
        if best is None or distance < best[1]:
            best = (q, distance, name)
    return best


def radial_shrink(points, segments, body_bvh, clearance, adjacency, passes=2, strength=1.0,
                  limit=0.25, max_move=0.06):
    """Move every vertex onto the skin's own radius, keeping its azimuth about the bone.

    This is the sleeve-wrap idea applied to a hand. It is kept as a fallback, but measured on the male it
    leaves ~35% of the glove with no ray hit (a glove finger beyond the body's fingertip, or a palm vertex
    whose nearest bone is a finger), and those vertices then stay put while their neighbours move - which is
    what tears the cloth into strips. `project_along_normals` is the version that handles every vertex.
    """
    moves = []
    hits = 0
    for p in points:
        q, distance, name = nearest_segment(p, segments)
        if distance < 1e-6:
            moves.append(Vector((0.0, 0.0, 0.0)))
            continue
        direction = (p - q).normalized()
        hit = body_bvh.ray_cast(q + direction * 1e-4, direction, limit)
        if hit[0] is None:
            moves.append(Vector((0.0, 0.0, 0.0)))
            continue
        hits += 1
        target = q + direction * ((hit[0] - q).length + clearance)
        move = (target - p) * strength
        if move.length > max_move:
            move = move.normalized() * max_move
        moves.append(move)
    for _ in range(max(0, passes)):
        merged = []
        for i, move in enumerate(moves):
            if not adjacency[i]:
                merged.append(move)
                continue
            acc = Vector((0.0, 0.0, 0.0))
            for j in adjacency[i]:
                acc += moves[j]
            merged.append(move.lerp(acc / len(adjacency[i]), 0.5))
        moves = merged
    return [p + move for p, move in zip(points, moves)], hits


def vertex_normals(points, polys):
    normals = [Vector((0.0, 0.0, 0.0)) for _ in points]
    for poly in polys:
        if len(poly) < 3:
            continue
        a, b, c = points[poly[0]], points[poly[1]], points[poly[2]]
        normal = (b - a).cross(c - a)
        for i in poly:
            normals[i] += normal
    return [n.normalized() if n.length > 1e-12 else Vector((0.0, 0.0, 1.0)) for n in normals]


def project_along_normals(points, polys, body_bvh, clearance, adjacency, passes=2, step=0.75,
                          limit=0.25, max_move=0.03):
    """Shrink-wrap onto the hand along each vertex's own normal, which is what preserves a finger tube.

    This is Blender's Shrinkwrap 'Project' mode, and the distinction matters: a NEAREST-SURFACE projection
    maps every vertex of a tube onto the nearest point of one skin patch, so a glove finger that sits a
    centimetre off its body finger collapses into a flat ribbon and a finger between two body fingers is cut
    in half between them. A NORMAL projection walks each vertex inward along the direction the cloth already
    faces, so a tube around a finger lands on that finger with its ring intact.

    Three things stop it tearing, each of which was a strip in the render before it existed:
      * a vertex whose inward ray misses falls back to the nearest surface instead of staying put;
      * the DISPLACEMENTS are smoothed over the mesh graph before they are applied, so neighbours move
        together rather than one ring sliding past the next;
      * each pass moves only `step` of the way, so a crossed ray cannot throw a vertex a whole tube away.
    """
    moves = []
    hits, falls = 0, 0
    normals = vertex_normals(points, polys)
    for p, n in zip(points, normals):
        target = None
        hit = body_bvh.ray_cast(p - n * 0.0015, -n, limit)
        if hit[0] is not None:
            target = hit[0] + n * clearance
            hits += 1
        else:
            hit = body_bvh.ray_cast(p + n * 0.0015, n, limit)
            if hit[0] is not None:
                target = hit[0] - n * clearance
                hits += 1
        if target is None:
            near = body_bvh.find_nearest(p, limit)
            if near[0] is None:
                moves.append(Vector((0.0, 0.0, 0.0)))
                continue
            target = near[0] + near[1] * clearance
            falls += 1
        move = (target - p) * step
        if move.length > max_move:
            move = move.normalized() * max_move
        moves.append(move)
    for _ in range(max(0, passes)):
        merged = []
        for i, move in enumerate(moves):
            if not adjacency[i]:
                merged.append(move)
                continue
            acc = Vector((0.0, 0.0, 0.0))
            for j in adjacency[i]:
                acc += moves[j]
            merged.append(move.lerp(acc / len(adjacency[i]), 0.5))
        moves = merged
    return [p + move for p, move in zip(points, moves)], hits, falls


def shrink_toward_skeleton(points, segments, factor):
    """Pull every vertex toward the nearest bone by `factor`, which tightens the shell without tearing it.

    Unlike the projection passes this cannot cut a tube apart: each vertex moves along its own radius and the
    move is a small fraction of that radius, so neighbouring rings stay in order. It is deliberately a
    GLOBAL-ish deformation rather than a surface fit - the acceptance target is a glove that encloses the hand
    at a few millimetres, and a coherent shell 4 mm out reads as a fitted glove where a per-vertex projection
    that loses 30% of its rays reads as shards.
    """
    out = []
    for p in points:
        q, distance, name = nearest_segment(p, segments)
        out.append(q + (p - q) * factor)
    return out


def fit_extents(points, hand, skin, margin=0.005, floor=0.55, ceiling=1.35):
    """Squash the glove's bounding box in the HAND's own frame onto the hand's with a margin.

    Every per-vertex projection tried here failed the same way: a glove vertex that misses its ray while its
    neighbour hits one moves a whole tube's width relative to it, and the shell renders as shards. An
    anisotropic scale in the hand's frame cannot do that - it is one affine transform per hand, so the mesh
    stays a shell. It is coarse (it cannot put one glove finger on one body finger) but it makes the glove
    ENCLOSE the hand, which is the property every previous version lacked, and it leaves a coherent surface
    for a small conform to finish.
    """
    d = hand["direction"]
    t = hand["thumb_side"]
    n = d.cross(t)
    wrist = hand["wrist"]

    def local(p):
        return (p - wrist).dot(d), (p - wrist).dot(t), (p - wrist).dot(n)

    hand_c = [local(p) for p in skin]
    glove_c = [local(p) for p in points if (p - wrist).dot(d) >= -0.01]
    if not hand_c or not glove_c:
        return list(points), (1.0, 1.0, 1.0)
    scales, shifts = [], []
    for axis in range(3):
        h_lo = min(c[axis] for c in hand_c)
        h_hi = max(c[axis] for c in hand_c)
        g_lo = min(c[axis] for c in glove_c)
        g_hi = max(c[axis] for c in glove_c)
        span = g_hi - g_lo
        scale = ((h_hi - h_lo) + 2.0 * margin) / span if span > 1e-6 else 1.0
        scale = max(floor, min(ceiling, scale))
        scales.append(scale)
        # keep the two centres on top of each other where the axis is not the hand's length
        shifts.append(((h_lo + h_hi) * 0.5 - (g_lo + g_hi) * 0.5 * scale) if axis else 0.0)
    out = []
    for p in points:
        c = local(p)
        moved = wrist + d * (c[0] * scales[0]) + t * (c[1] * scales[1] + shifts[1]) \
            + n * (c[2] * scales[2] + shifts[2])
        out.append(moved)
    return out, tuple(scales)


def segment_tubes(points, adjacency, wrist, axis, threshold, minimum=8):
    """Split a posed glove's hand into its finger tubes by cutting the mesh at the knuckles.

    The glove's fingers are joined at the palm, so a whole-mesh island count cannot find them. Cutting the
    mesh at a plane past the knuckles and taking the components of what is left can: past that plane the
    fingers are separate, and each component is one tube.
    """
    band = [i for i, p in enumerate(points) if (p - wrist).dot(axis) >= threshold]
    wanted = set(band)
    seen, components = set(), []
    for start in band:
        if start in seen:
            continue
        stack, group = [start], []
        seen.add(start)
        while stack:
            i = stack.pop()
            group.append(i)
            for j in adjacency[i]:
                if j in wanted and j not in seen:
                    seen.add(j)
                    stack.append(j)
        if len(group) >= minimum:
            components.append(sorted(group))
    return components


def pose_tubes(points, tubes, fingers, radius, wrist=None, direction=None, palm_length=0.09,
               mode="membership"):
    """Pose each glove finger tube onto its own body finger, then blend at the knuckles.

    This is the operation the earlier passes were standing in for. A rigid placement cannot work here:
    measured after the best rigid pose, the body's fingertips are still 16-66 mm from the nearest glove
    vertex because the glove is authored with its fingers together and straight while this hand's are spread
    and drooping. Projecting each vertex onto the nearest skin then collapses every tube onto the palm - which
    is exactly the "bare fingers, boxing-glove palm" render.

    So each tube is treated as a limb: its own axis is aligned to its finger's axis, pivoting at its own base,
    and the mesh is blended between the palm (unchanged) and each tube by distance to that tube's axis. One
    transform per finger means the tube cannot be cut in half, and the weight blend means the knuckle cannot
    tear.
    """
    limbs = []
    for tube, (b_base, b_tip) in zip(tubes, fingers):
        g_base = Vector(tube["base"])
        g_tip = Vector(tube["tip"])
        axis_g = g_tip - g_base
        axis_b = b_tip - b_base
        if axis_g.length < 1e-6 or axis_b.length < 1e-6:
            continue
        component = tube.get("component") or []
        tree = KDTree(len(component)) if component else None
        if tree is not None:
            for index, vertex in enumerate(component):
                tree.insert(points[vertex], index)
            tree.balance()
        limbs.append(dict(a=g_base, b=g_tip,
                          rotation=axis_g.normalized().rotation_difference(axis_b.normalized()),
                          scale=axis_b.length / axis_g.length,
                          anchor=b_base, tree=tree))
    if wrist is not None and direction is not None:
        # THE PALM IS A LIMB TOO, with the identity transform: without it every palm vertex would take the
        # nearest finger's transform and the whole hand would swing with one finger.
        limbs.append(dict(a=wrist, b=wrist + direction * palm_length,
                          rotation=Quaternion((1.0, 0.0, 0.0, 0.0)), scale=1.0,
                          anchor=wrist, tree=None))

    out = []
    for p in points:
        weights, targets = [], []
        for limb in limbs:
            if mode == "membership" and limb["tree"] is not None:
                distance = limb["tree"].find(p)[2]
                weight = max(0.0, 1.0 - distance / radius) ** 2
            elif mode == "membership":
                weight = 0.0
            else:
                _q, distance = nearest_on_segment(p, limb["a"], limb["b"])
                weight = 1.0 / (max(distance, 0.002) ** 3)
            if weight > 1e-9:
                weights.append(weight)
                targets.append(limb["anchor"] + limb["rotation"] @ ((p - limb["a"]) * limb["scale"]))
        if mode == "membership":
            palm = max(0.0, 1.0 - sum(weights))
            total = sum(weights) + palm
            blended = Vector((0.0, 0.0, 0.0))
            for weight, target in zip(weights, targets):
                blended += target * weight
            out.append((blended + p * palm) / total if total > 1e-9 else p)
            continue
        if not weights:
            out.append(p)
            continue
        total = sum(weights)
        blended = Vector((0.0, 0.0, 0.0))
        for weight, target in zip(weights, targets):
            blended += target * weight
        out.append(blended / total)
    return out, len(limbs)


def tube_axis(points, component, wrist, direction, knuckle_distance, proximal=0.25):
    """One glove finger as an axis: its tip, and the axis extended back to the knuckle plane.

    The tube is cut AT the knuckles, so its proximal vertices are already mid-finger; rotating about that cut
    would fold the finger. The axis is therefore extended backwards along itself to where it crosses the
    knuckle plane, and that point is the pivot.
    """
    along = [(points[i] - wrist).dot(direction) for i in component]
    tip_index = max(range(len(component)), key=lambda k: along[k])
    low, high = min(along), max(along)
    band = max(1e-6, (high - low) * proximal)
    near = [component[k] for k in range(len(component)) if along[k] <= low + band]
    centroid = sum((points[i] for i in near), Vector()) / len(near)
    tip = points[component[tip_index]]
    axis = tip - centroid
    if axis.length < 1e-6:
        return dict(base=centroid, tip=tip)
    axis.normalize()
    denominator = axis.dot(direction)
    if abs(denominator) < 1e-6:
        base = centroid
    else:
        factor = (knuckle_distance - (centroid - wrist).dot(direction)) / denominator
        base = centroid + axis * factor
    return dict(base=base, tip=tip, component=list(component))


def grow_tubes(points, seeds, adjacency, wrist, direction, floor):
    """Grow each finger tube proximally until the knuckle plane, where the fingers merge with the palm.

    Segmenting only the DISTAL part of a finger loses the cloth between its cut and the knuckle. Leaving that
    cloth on the palm while the distal part is posed onto the finger is what produced the ragged flaps
    between the fingers: the two pieces moved by different transforms. Growing to the knuckle plane keeps one
    tube per finger with one transform.
    """
    owner = {}
    # MARK EVERY SEED BEFORE ANY FLOOD. Marking each seed inside its own loop let the first flood swallow the
    # other three seeds, which then grew to nothing and the fit refused itself with "1 fingers".
    for index, seed in enumerate(seeds):
        for i in seed:
            owner.setdefault(i, index)
    for index, seed in enumerate(seeds):
        stack = list(seed)
        while stack:
            i = stack.pop()
            for j in adjacency[i]:
                if j in owner:
                    continue
                if (points[j] - wrist).dot(direction) < floor:
                    continue
                owner[j] = index
                stack.append(j)
    groups = [[] for _ in seeds]
    for i, index in owner.items():
        groups[index].append(i)
    return [sorted(group) for group in groups if len(group) >= 8]


def assign_cost(tube_tips, fingertips):
    """Sum of the greedy one-to-one nearest distances - the number a wrong roll cannot keep small."""
    pairs = sorted(((fingertips[j] - tip).length, i, j)
                   for i, tip in enumerate(tube_tips) for j in range(len(fingertips)))
    used_i, used_j, cost = set(), set(), 0.0
    for distance, i, j in pairs:
        if i in used_i or j in used_j:
            continue
        used_i.add(i)
        used_j.add(j)
        cost += distance
    return cost


def fit_tubes_full(base_pts, local_adj, wrist_g, dir_g, thumb_g, reach, hand, box):
    """The whole glove fit: segment the source into five finger tubes, choose the roll by TUBE assignment,
    pose the shell, then pose each tube onto its finger.

    Everything before this used a roll criterion that could not see the differences that matter (coverage
    cannot tell palm from back, so it settled on whichever side hid more skin), and segmented the tubes AFTER
    the pose, which is too late: the tube tips are the only landmarks that know where each glove finger has
    to go, and they have to be read in the glove's own frame.
    """
    knuckle_plane = 0.44
    finger_seeds = segment_tubes(base_pts, local_adj, wrist_g, dir_g, reach * 0.62, minimum=8)
    thumb_seeds = segment_tubes(base_pts, local_adj, wrist_g, dir_g, reach * 0.42, minimum=10)
    thumb_seed = max(thumb_seeds, key=len) if len(thumb_seeds) == 1 else (
        min(thumb_seeds, key=len) if len(thumb_seeds) >= 2 else None)
    if thumb_seed is None:
        return None, "no thumb component"
    finger_seeds = [c for c in finger_seeds if not (set(c) & set(thumb_seed))]
    if len(finger_seeds) != 4:
        return None, "expected 4 finger components, got %d" % len(finger_seeds)

    finger_groups = grow_tubes(base_pts, finger_seeds, local_adj, wrist_g, dir_g, reach * 0.52)
    # THE THUMB IS NOT GROWN. Its seed is already the whole thumb tube, and growing it to a lower floor
    # floods the palm - measured: a 42-vertex seed became 299 vertices and swallowed the other fingers' bases.
    thumb_group = [list(thumb_seed)]
    say("      fit debug: seeds %s -> groups %s; thumb seed %d"
        % ([len(s) for s in finger_seeds], [len(g) for g in finger_groups], len(thumb_seed)))
    if len(finger_groups) != 4 or not thumb_group:
        return None, "grown tubes failed (%d fingers, %d thumb)" % (len(finger_groups), len(thumb_group))
    groups = finger_groups + [thumb_group[0]]

    tip_indices = [max(g, key=lambda i: (base_pts[i] - wrist_g).dot(dir_g)) for g in groups]
    tips_source = [base_pts[i] for i in tip_indices]
    best = None
    for factor in [float(v) for v in box["scales"].split(",")]:
        for roll in range(int(box["roll-from"]), int(box["roll-to"]) + 1, int(box["roll-step"])):
            posed_tips = pose_frame(tips_source, wrist_g, dir_g, thumb_g, hand["wrist"],
                                    hand["direction"], hand["thumb_side"],
                                    (hand["length"] / reach) * factor, roll)
            cost = assign_cost(posed_tips, hand["tips"])
            if best is None or cost < best[0]:
                best = (cost, roll, factor)
    cost, roll, factor = best
    scale = (hand["length"] / reach) * factor
    placed = pose_frame(base_pts, wrist_g, dir_g, thumb_g, hand["wrist"], hand["direction"],
                        hand["thumb_side"], scale, roll)

    posed_tubes = [tube_axis(placed, group, hand["wrist"], hand["direction"],
                             hand["length"] * knuckle_plane)
                   for group in groups]
    # pair by tip distance, one-to-one, so a thumb can only be paired with a thumb
    pairs = sorted(((hand["tips"][j] - tube["tip"]).length, i, j)
                   for i, tube in enumerate(posed_tubes) for j in range(5))
    used_i, used_j, assigned = set(), set(), []
    for distance, i, j in pairs:
        if i in used_i or j in used_j:
            continue
        used_i.add(i)
        used_j.add(j)
        assigned.append((i, j, distance))
    ordered = [posed_tubes[i] for i, _j, _d in assigned]
    fingers = [(hand["bases"][j], hand["tips"][j]) for _i, j, _d in assigned]
    if box.get("fit-mode", "pose") == "spread":
        pairs = [(tube["base"], finger[0]) for tube, finger in zip(ordered, fingers)]
        placed = affine_spread(placed, pairs, hand["wrist"], hand["direction"], hand["length"],
                               strength=float(box.get("spread-strength", "1.0")),
                               lam=float(box.get("spread-lambda", "0.02")))
        made = len(pairs)
    else:
        placed, made = pose_tubes(placed, ordered, fingers, radius=float(box["tube-radius"]),
                                  wrist=hand["wrist"], direction=hand["direction"],
                                  mode=box.get("weights", "membership"))
    info = dict(roll=roll, factor=factor, cost=cost, limbs=made,
                pairs=[(i, j, round(d, 4)) for i, j, d in assigned],
                groups=[len(g) for g in groups])
    return placed, info


def affine_spread(points, pairs, wrist, direction, hand_length, strength=1.0, lam=0.02):
    """Spread the glove's knuckle line onto the hand's with ONE regularised affine, blended up the hand.

    The per-tube pose is a different transform per finger, which is exactly what a coarse mesh cannot carry:
    neighbouring vertices on the web get transforms that differ by 30 degrees, and 1.5 cm vertex spacing turns
    that into spikes. An affine estimated from the five (glove tube base -> body finger base) pairs has the
    same *spread* effect - it moves each knuckle toward its finger - but it is a single smooth map, so no
    vertex can be thrown against its neighbour. It is ridge-regularised toward the identity so five points
    cannot make it shear wildly.
    """
    if len(pairs) < 5:
        return points
    G = numpy.asarray([[g.x, g.y, g.z, 1.0] for g, _b in pairs])
    B = numpy.asarray([[b.x, b.y, b.z] for _g, b in pairs])
    identity = numpy.asarray([[1.0, 0.0, 0.0, 0.0], [0.0, 1.0, 0.0, 0.0], [0.0, 0.0, 1.0, 0.0]])
    normal = G.T @ G + lam * numpy.eye(4)
    transform = numpy.linalg.solve(normal, G.T @ B + lam * identity.T).T      # 3 x 4
    out = []
    for p in points:
        along = (p - wrist).dot(direction) / max(1e-6, hand_length)
        blend = min(1.0, max(0.0, (along - 0.30) / 0.25))
        blend = blend * blend * (3.0 - 2.0 * blend) * strength
        if blend <= 0.0:
            out.append(p)
            continue
        target = Vector((transform @ numpy.asarray([p.x, p.y, p.z, 1.0])).tolist())
        out.append(p.lerp(target, blend))
    return out


def subdivide_mesh(points, polys, cuts=1):
    """One level of simple subdivision, in memory, on the posed glove."""
    import bmesh
    mesh = bpy.data.meshes.new("~glove_sub")
    mesh.from_pydata([tuple(p) for p in points], [], [tuple(p) for p in polys])
    mesh.update()
    bm = bmesh.new()
    bm.from_mesh(mesh)
    bmesh.ops.subdivide_edges(bm, edges=bm.edges[:], cuts=cuts, use_grid_fill=True)
    bm.to_mesh(mesh)
    bm.free()
    pts = [Vector(v.co) for v in mesh.vertices]
    pls = [tuple(p.vertices) for p in mesh.polygons]
    bpy.data.meshes.remove(mesh)
    return pts, pls


def smooth_scalar(values, adjacency, passes):
    for _ in range(max(0, passes)):
        merged = []
        for i, value in enumerate(values):
            if not adjacency[i]:
                merged.append(value)
                continue
            total = 0.0
            for j in adjacency[i]:
                total += values[j]
            merged.append(value * 0.5 + (total / len(adjacency[i])) * 0.5)
        values = merged
    return values


def retarget(placed, polys, hand, box):
    """Subdivide, then pose each glove finger tube onto its finger with a SMOOTHED weight field.

    Measured why both halves were needed. Without subdivision, the five tube transforms differ by ~30 degrees
    and the web between two fingers is one vertex wide, so the blend is a spike and the shell tears. Without a
    smoothed field, a hard membership boundary puts that same discontinuity at the tube edge. Smoothing the
    membership weights over the mesh for `--weight-smooth` passes spreads the transition over several
    centimetres of the now-denser mesh, which is what a partition of unity needs to stay continuous.
    """
    cuts = int(box.get("subdiv", "1"))
    pts, pls = subdivide_mesh(placed, polys, cuts)
    adjacency_local = adjacency(len(pts), pls)
    wrist, direction, length = hand["wrist"], hand["direction"], hand["length"]
    cut = length * float(box.get("knuckle", "0.72"))
    seeds = segment_tubes(pts, adjacency_local, wrist, direction, cut, minimum=10)
    thumb_seeds = segment_tubes(pts, adjacency_local, wrist, direction, length * 0.42, minimum=12)
    thumb_seed = min(thumb_seeds, key=len) if len(thumb_seeds) >= 2 else (
        thumb_seeds[0] if thumb_seeds else None)
    if thumb_seed is None:
        return None, None, "no thumb component after subdivision"
    fingers = [c for c in seeds if not (set(c) & set(thumb_seed))]
    if len(fingers) != 4:
        return None, None, "expected 4 finger components, got %d" % len(fingers)
    groups = grow_tubes(pts, fingers, adjacency_local, wrist, direction, cut - length * 0.10) + [list(thumb_seed)]
    if len(groups) != 5:
        return None, None, "grown tubes failed"

    tubes = [tube_axis(pts, group, wrist, direction, length * 0.44) for group in groups]
    for index, (group, tube) in enumerate(zip(groups, tubes)):
        along = [(pts[i] - wrist).dot(direction) for i in group]
        lateral = []
        for i in group:
            rel = pts[i] - wrist
            rel -= direction * rel.dot(direction)
            lateral.append((rel.dot(hand["thumb_side"]), rel.dot(direction.cross(hand["thumb_side"]))))
        say("        seg %d n=%-4d along %.3f..%.3f  thumb-offset %.3f..%.3f  normal-offset %.3f..%.3f"
            % (index, len(group), min(along), max(along),
               min(v[0] for v in lateral), max(v[0] for v in lateral),
               min(v[1] for v in lateral), max(v[1] for v in lateral)))
    pairs = sorted(((hand["tips"][j] - tube["tip"]).length, i, j)
                   for i, tube in enumerate(tubes) for j in range(5))
    used_i, used_j, assigned = set(), set(), []
    for distance, i, j in pairs:
        if i in used_i or j in used_j:
            continue
        used_i.add(i)
        used_j.add(j)
        assigned.append((i, j, distance))
    assigned.sort()

    limbs = []
    for i, j, _d in assigned:
        tube = tubes[i]
        g_base, g_tip = tube["base"], tube["tip"]
        b_base, b_tip = hand["bases"][j], hand["tips"][j]
        axis_g, axis_b = g_tip - g_base, b_tip - b_base
        if axis_g.length < 1e-6 or axis_b.length < 1e-6:
            continue
        rotation = axis_g.normalized().rotation_difference(axis_b.normalized())
        # CLAMP BOTH. A tube paired with the wrong finger wants a 90-degree rotation and a x2 scale, and that
        # is what tore the shell into spikes (measured: 837 vertices inside the body). Bounding the move keeps
        # a mistake local instead of letting one bad pair drag a third of the glove.
        angle = rotation.angle
        if angle > 0.6:
            rotation = Quaternion((1.0, 0.0, 0.0, 0.0)).slerp(rotation, 0.6 / angle)
        scale = max(0.85, min(1.25, axis_b.length / axis_g.length))
        limbs.append(dict(group=groups[i], rotation=rotation, scale=scale,
                          g_base=g_base, b_base=b_base))

    weights = []
    for limb in limbs:
        member = set(limb["group"])
        weights.append(smooth_scalar([1.0 if i in member else 0.0 for i in range(len(pts))],
                                     adjacency_local, int(box.get("weight-smooth", "12"))))
    # RENORMALISE THE SMOOTHED WEIGHTS. Diffusion decays every maximum, so after 12 passes no vertex keeps
    # weight 1 and the whole glove only moves a fraction of the way - measured, that is a crumpled shell on
    # the wrist with the fingers still bare. Dividing each vertex's weights by its own peak restores full
    # strength at a tube's core while KEEPING the smoothed falloff at its edge, which is the partition of
    # unity the blend needs.
    for index in range(len(pts)):
        peak = max(weight[index] for weight in weights) if weights else 0.0
        if peak > 1e-6:
            for weight in weights:
                weight[index] = min(1.0, weight[index] / peak)
    out = []
    for index, point in enumerate(pts):
        total = sum(weight[index] for weight in weights)
        palm = max(0.0, 1.0 - min(1.0, total))
        accum = point * palm
        for limb, weight in zip(limbs, weights):
            target = limb["b_base"] + limb["rotation"] @ ((point - limb["g_base"]) * limb["scale"])
            accum += target * weight[index]
        out.append(accum / max(1e-9, total + palm))
    return out, pls, dict(verts=len(pts), faces=len(pls), pairs=[(i, j, round(d, 4)) for i, j, d in assigned])


def rebuild_hand_shell(points, normals, polys, arm, side, clearance, cuff_length, body_bvh=None,
                       offset_mode="normal"):
    """A glove built FROM the hand: the hand's own surface, offset along its normals.

    Every deformation route failed because the glove's authored finger layout has no correspondence with this
    hand's. This route sidesteps correspondence entirely: the glove becomes the hand's surface pushed out by
    `clearance`, so enclosure, stand-off, penetration and symmetry hold by construction instead of by tuning.
    The cuff is the forearm band within `cuff_length` of the wrist, which is where a glove opening belongs.
    """
    mw = arm.matrix_world
    bones = arm.data.bones
    prefix = side[:-4] if side.endswith("Hand") else side
    wrist = mw @ bones[side + "Hand"].head_local
    segments = []
    for name in [side + "Hand"] + [n for n in bones.keys() if n.startswith(prefix + "HandFinger")]:
        segments.append((mw @ bones[name].head_local, mw @ bones[name].tail_local))
    selected = set()
    for index, point in enumerate(points):
        best = min(nearest_on_segment(point, a, b)[1] for a, b in segments)
        if best <= 0.055:
            selected.add(index)
    forearm = bones.get(prefix + "ForeArm")
    if forearm is not None:
        a = mw @ forearm.head_local
        for index, point in enumerate(points):
            if index in selected:
                continue
            distance = nearest_on_segment(point, a, wrist)[1]
            if distance <= 0.075 and (point - wrist).length <= cuff_length:
                selected.add(index)
    faces = [poly for poly in polys if all(i in selected for i in poly)]
    if not faces:
        return None, None
    # CLOSE THE HOLES. Selecting whole faces only keeps faces whose EVERY vertex is in the hand set, so a face
    # straddling the boundary is dropped and the render shows a white gap through the glove at the wrist and
    # between two fingers. Growing the selection by two face rings - bounded by distance to the hand bones so
    # it cannot walk up the arm - closes them.
    for _ in range(2):
        extra = set()
        for poly in polys:
            if not any(i in selected for i in poly):
                continue
            for i in poly:
                if i in selected:
                    continue
                best = min(nearest_on_segment(points[i], a, b)[1] for a, b in segments)
                if best <= 0.095:
                    extra.add(i)
        if not extra:
            break
        selected |= extra
    faces = [poly for poly in polys if all(i in selected for i in poly)]
    used = sorted({i for poly in faces for i in poly})
    remap = {g: l for l, g in enumerate(used)}
    # OFFSET RADIALLY FROM THE BONE, not along the body's vertex normals.
    #
    # The first version used `v.normal`. The render showed the glove BEHIND the skin in patches, because this
    # body's normals are not reliably outward - and a garment offset inward is inside the hand. The direction
    # from the nearest bone to the vertex is outward by construction for a limb, which is the same argument
    # `route_sleeves` uses to wrap a sleeve.
    out_points = []
    offset_segments = list(segments)
    if forearm is not None:
        offset_segments.append((mw @ forearm.head_local, wrist))
    # WINDING-CONSISTENT NORMALS, computed from the polygons rather than read off the mesh.
    #
    # `v.normal` on this body is not usable for an offset: UMA carries custom split normals, and the first
    # shell built on them put the glove BEHIND the skin in patches. Summing the polygons' own Newell normals
    # gives the geometric outward direction, which is what an offset needs.
    consistent = vertex_normals(points, polys)
    for g in used:
        point = points[g]
        best = None
        for a, b in offset_segments:
            q, distance = nearest_on_segment(point, a, b)
            if best is None or distance < best[1]:
                best = (q, distance)
        radial = (point - best[0]) if best is not None else Vector((0.0, 0.0, 0.0))
        if radial.length < 1e-6:
            radial = consistent[g]
        radial = radial.normalized()
        direction = consistent[g]
        if direction.length < 1e-6 or direction.dot(radial) < 0.0:
            direction = radial
        if offset_mode == "radial":
            # RADIAL INFLATION. `p = Q + radial * (|p-Q| + clearance)` cannot end up inside the skin at any
            # vertex, whatever the crease does, because the resulting radius is the original radius plus the
            # clearance by construction. A surface-normal offset can: at a fold the normal points across the
            # fold, and the measured result was gaps of up to 3 mm where the glove sat inside the skin line.
            placed = best[0] + radial * (best[1] + clearance)
        else:
            placed = point + direction * clearance
        # enforcement pass: never leave a vertex closer than the clearance, along the body's face normal.
        # Two alternatives were measured and both were worse: flipping the normal to agree with the radial
        # direction (finger parity 75-86 % -> 33-73 %) and snapping to the clearance sphere around the nearest
        # point (-> 43-75 %). The plain face-normal push is what produced the best glove.
        if body_bvh is not None:
            hit = body_bvh.find_nearest(placed, 0.06)
            if hit[0] is not None and hit[1] is not None:
                normal = Vector(hit[1])
                if normal.length > 1e-6:
                    normal.normalize()
                    signed = (placed - hit[0]).dot(normal)
                    if signed < clearance:
                        placed = placed + normal * (clearance - signed)
        out_points.append(placed)
    out_polys = [tuple(remap[i] for i in poly) for poly in faces]
    return out_points, out_polys


def smooth_points(points, polys, passes, boundary_hold=True):
    """One or two Laplacian passes, so the offset shell does not simply copy the body's faceting."""
    adjacency_local = adjacency(len(points), polys)
    boundary = set()
    edges = {}
    for poly in polys:
        for i in range(len(poly)):
            a, b = poly[i], poly[(i + 1) % len(poly)]
            key = (a, b) if a < b else (b, a)
            edges[key] = edges.get(key, 0) + 1
    for (a, b), count in edges.items():
        if count == 1:
            boundary.add(a)
            boundary.add(b)
    out = list(points)
    for _ in range(max(0, passes)):
        merged = list(out)
        for i, point in enumerate(out):
            if boundary_hold and i in boundary:
                continue
            if not adjacency_local[i]:
                continue
            acc = Vector((0.0, 0.0, 0.0))
            for j in adjacency_local[i]:
                acc += out[j]
            merged[i] = point.lerp(acc / len(adjacency_local[i]), 0.4)
        out = merged
    return out


def clear_penetration(points, body_bvh, clearance, limit=0.12):
    pushed = 0
    out = []
    for p in points:
        hit = body_bvh.find_nearest(p, limit)
        if hit[0] is None:
            out.append(p)
            continue
        loc, nor, _index, distance = hit
        inside = (p - loc).dot(nor)
        if inside < clearance:
            delta = (loc + nor * clearance) - p
            if delta.length > 0.03:
                delta = delta.normalized() * 0.03
            out.append(p + delta)
            pushed += 1
        else:
            out.append(p)
    return out, pushed


# ----------------------------------------------------------------------------- fit


def basis(direction, thumb):
    d = direction.normalized()
    t = thumb - d * thumb.dot(d)
    t.normalize()
    n = d.cross(t)
    return Matrix(((d.x, t.x, n.x), (d.y, t.y, n.y), (d.z, t.z, n.z)))


def pose_frame(points, wrist_g, dir_g, thumb_g, wrist_b, dir_b, thumb_b, scale, roll_deg=0.0):
    rot = basis(dir_b, thumb_b) @ basis(dir_g, thumb_g).transposed()
    if roll_deg:
        rot = Quaternion(dir_b, math.radians(roll_deg)).to_matrix() @ rot
    return [wrist_b + (rot @ ((p - wrist_g) * scale)) for p in points]


def pose(points, wrist_g, dir_g, wrist_b, dir_b, roll_deg, scale):
    base = dir_g.rotation_difference(dir_b)
    rot = Quaternion(dir_b, math.radians(roll_deg)) @ base
    return [wrist_b + (rot @ ((p - wrist_g) * scale)) for p in points]


def score(placed, surface, landmarks, skin, skin_normals, local_tris):
    """Coverage first, landmarks second, surface distance last.

    The glove is a CLOSED shell larger than the hand, so a surface-distance score cannot tell a correct roll
    from a 180-degree one: the hand is inside the shell either way. What a wrong roll does do is leave skin
    exposed - the palm, or the back of the hand, has no cloth outside it - so the primary term is a ray cast
    outward from every hand-skin vertex: no hit means that patch of hand is bare.
    """
    glove_bvh = BVHTree.FromPolygons([tuple(p) for p in placed], local_tris, all_triangles=True, epsilon=0.0)
    bare = 0
    for point, normal in zip(skin, skin_normals):
        origin = point + normal * 0.0015
        hit = glove_bvh.ray_cast(origin, normal, 0.06)
        if hit[0] is None:
            bare += 1
    landmark_cost = 0.0
    for point in landmarks:
        landmark_cost += min(min((point - q).length for q in placed), 0.06)
    glove_cost = 0.0
    for p in placed:
        hit = surface.nearest(p, 0.12)
        glove_cost += min(hit[3] if hit is not None else 0.12, 0.05)
    return (10.0 * bare / max(1, len(skin)) + landmark_cost / max(1, len(landmarks))
            + 0.4 * glove_cost / max(1, len(placed))), bare


def world_identity(obj):
    """Put `obj` in world space: no parent, identity transform, no armature deform.

    THE GLOVE IS GENERATED IN WORLD SPACE and used to be written back through
    `fitted.matrix_world.inverted() @ point`. That is correct only if `matrix_world` is current - and in a
    scripted run it is not: the object is parented to the rig with object scale 0.01 and a x100
    `matrix_parent_inverse`, and the value read here can be the un-evaluated basis (0.01) while the real
    transform is 1.0. Measured on build 76: the padded source came out 16 mm across (100x small), the fit then
    reported "596 of 596 vertices > 2 mm inside", stand-off 0.0816 m and "moves 0.0000 m when LeftArm turns
    30 deg" - four failing checks, none of which points at the transform.

    Writing world points directly and leaving an IDENTITY object removes the inversion, and therefore the whole
    class of failure. It is also the contract every downstream stage already wants: the retopo measures in world
    space and `EquipClothesOnUmaBody.bake_object_transform` becomes a no-op instead of a second chance to apply
    the wrong matrix.
    """
    obj.parent = None
    obj.parent_type = "OBJECT"
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.matrix_basis = Matrix.Identity(4)
    obj.matrix_world = Matrix.Identity(4)
    removed = [m.type for m in obj.modifiers]
    obj.modifiers.clear()          # the mesh is baked world-space; an ARMATURE would deform it a second time
    bpy.context.view_layer.update()
    return removed


def main(argv):
    box = options(argv, {"out": "clothes-fit/gloves/dev/dev.blend", "report": "", "conform": "1",
                         "standoff": "0.004", "iterations": "5", "smooth": "4", "relax": "4",
                         "source": "Swat Gloves", "roll-step": "5", "scales": "1.00,1.02,1.04",
                         "shifts": "-0.008,0.0,0.008", "roll-from": "-20", "roll-to": "20",
                         "method": "radial", "hand-clearance": "0.004", "smooth-moves": "2",
                         "project-iterations": "2", "project-step": "0.8",
                         "toward-iterations": "3", "toward-factor": "0.88", "aniso-margin": "0.004",
                         "segment": "0", "knuckle": "0.62", "tube-radius": "0.030", "conform-move": "0.03",
                         "weights": "membership", "fit-mode": "pose", "shell-clearance": "0.004", "cuff-length": "0.040", "shell-smooth": "2", "offset": "normal",
                         "spread-strength": "1.0", "spread-lambda": "0.02"})
    depsgraph = bpy.context.evaluated_depsgraph_get()
    src = bpy.data.objects.get(box["source"])
    if src is None:
        raise SystemExit("source object %r missing" % box["source"])
    raw = [src.matrix_world @ v.co for v in src.data.vertices]
    polys = [tuple(p.vertices) for p in src.data.polygons]
    adj = adjacency(len(raw), polys)
    units = glove_units(raw, polys, adj, "source")
    say("SOURCE %s verts=%d polys=%d units=%d" % (src.name, len(raw), len(polys), len(units)))

    for body_name, arm_name, garment in (("UMA_Human_Male", "Hips", "Swat Gloves_M"),
                                         ("UMA_Human_Female", "Hips_Female", "Swat Gloves_F")):
        body = bpy.data.objects.get(body_name)
        arm = bpy.data.objects.get(arm_name)
        fitted = bpy.data.objects.get(garment)
        if body is None or arm is None or fitted is None:
            say("SKIP %s/%s/%s missing" % (body_name, arm_name, garment))
            continue
        surface, body_points, body_normals = body_surface(body, depsgraph)
        hands = sorted([hand_frame(arm, "Left"), hand_frame(arm, "Right")], key=lambda h: h["wrist"].x)
        say("-" * 94)
        say("BODY %s   fitted=%s matrix_world scale=%.4f"
            % (body_name, garment, fitted.matrix_world.to_scale().x))
        # glove units, ordered left-to-right in the source, paired with the hands left-to-right
        units_sorted = sorted(units, key=lambda item: item[0]["centre"].x)
        moved = [None] * len(raw)
        replaced = []
        for unit, hand in zip(units_sorted, hands):
            rim, members = unit
            local_polys = polys_of_members(members, polys)
            local_tris = triangulate(local_polys)
            wrist_g, dir_g, thumb_g, reach = glove_frame(raw, rim, members, body_name[-4:], adj,
                                                     box.get('thumb-from', 'lateral'))
            scale = hand["length"] / reach
            base_pts = [raw[i] for i in members]
            # only the HAND is scored for coverage: forearm skin belongs to the cuff, and demanding cloth
            # over it would push the glove up the arm to cover what a gauntlet is allowed to leave open.
            skin, skin_normals = [], []
            for point, normal in zip(body_points, body_normals):
                offset = point - hand["wrist"]
                if offset.length <= 0.095 and offset.dot(hand["direction"]) >= -0.005:
                    skin.append(point)
                    skin_normals.append(normal)
            best, ranking = None, []
            for factor in [float(v) for v in box["scales"].split(",")]:
                for shift in [float(v) for v in box["shifts"].split(",")]:
                    for roll in range(int(box["roll-from"]), int(box["roll-to"]) + 1, int(box["roll-step"])):
                        cand = pose_frame(base_pts, wrist_g, dir_g, thumb_g,
                                          hand["wrist"] + hand["direction"] * shift,
                                          hand["direction"], hand["thumb_side"], scale * factor, roll)
                        cost, bare = score(cand, surface, hand["landmarks"], skin, skin_normals, local_tris)
                        ranking.append((cost, roll, factor, shift, bare))
                        if best is None or cost < best[0]:
                            best = (cost, roll, factor, shift, cand, bare)
            ranking.sort()
            cost, roll, factor, shift, placed, bare = best
            say("      %s placed: roll=%+d deg scale=%.4f (x%.3f) shift=%+.3f m score=%.4f bare=%d/%d"
                % (hand["side"], roll, scale * factor, factor, shift, cost, bare, len(skin)))
            say("      %s runners-up: %s" % (hand["side"],
                                             ", ".join("r%+d/x%.2f/s%+.2f/b%d=%.4f" % (r[1], r[2], r[3], r[4], r[0])
                                                       for r in ranking[1:4])))
            # TUBE ALIGNMENT, before any deformation: is each body fingertip already inside the glove?
            # This is the number that decides whether a conform can work at all - a tube that is 3 cm off
            # its finger is collapsed onto the palm by any nearest-surface projection.
            tips = []
            for index, point in enumerate(hand["tips"]):
                nearest = min((point - q).length for q in placed)
                tips.append("%d:%.3f" % (index + 1, nearest))
            say("      %s fingertip -> nearest glove vertex: %s m" % (hand["side"], " ".join(tips)))
            method = box["method"]
            if box.get("segment", "0") == "1":
                local_adj = local_adjacency(members, adj)
                for threshold in (0.45, 0.55, 0.65):
                    tubes = segment_tubes(placed, local_adj, hand["wrist"], hand["direction"],
                                          hand["length"] * threshold)
                    sizes = sorted((len(t) for t in tubes), reverse=True)
                    say("      segment at %.2f hand length: %d tube(s) sizes %s"
                        % (threshold, len(tubes), sizes[:8]))
                    for tube in sorted(tubes, key=len, reverse=True)[:6]:
                        tip = max(tube, key=lambda i: (placed[i] - hand["wrist"]).dot(hand["direction"]))
                        centroid = sum((placed[i] for i in tube), Vector()) / len(tube)
                        say("        tube n=%-3d tip=(%+.3f,%+.3f,%+.3f) centroid=(%+.3f,%+.3f,%+.3f)"
                            % (len(tube), placed[tip].x, placed[tip].y, placed[tip].z,
                               centroid.x, centroid.y, centroid.z))
            if box.get("centre", "1") == "1":
                # THE RIGID POSE LEAVES A LATERAL OFFSET. Seating the cuff rim on the wrist bone pins the
                # glove's CUFF to the wrist but not its HAND to the hand: measured on the male, the glove's
                # hand region then sits 2-3 cm toward the little-finger side, which is exactly far enough to
                # put its finger tubes between the body's fingers. Centring the two hand regions removes it.
                glove_hand = [p for p in placed
                              if -0.01 <= (p - hand["wrist"]).dot(hand["direction"]) <= 0.9 * hand["length"]]
                if glove_hand and skin:
                    glove_c = sum(glove_hand, Vector()) / len(glove_hand)
                    skin_c = sum(skin, Vector()) / len(skin)
                    offset = skin_c - glove_c
                    offset -= hand["direction"] * offset.dot(hand["direction"]) * 0.5
                    placed = [p + offset for p in placed]
                    say("      centred: offset (%+.3f,%+.3f,%+.3f) m" % (offset.x, offset.y, offset.z))
            if method in ("fit", "fit-conform"):
                local_adj3 = local_adjacency(members, adj)
                fitted_pts, info = fit_tubes_full(base_pts, local_adj3, wrist_g, dir_g, thumb_g, reach, hand, box)
                if fitted_pts is None:
                    say("      fit REFUSED (%s) - keeping the rigid pose" % info)
                else:
                    placed = fitted_pts
                    say("      fit: roll=%+d deg x%.3f assignment cost %.4f m, tubes %s, pairs %s"
                        % (info["roll"], info["factor"], info["cost"], info["groups"],
                           " ".join("t%d->F%02d:%.3f" % (i, j + 1, d) for i, j, d in info["pairs"])))
                    if method == "fit-conform":
                        placed, stats = garment_fit.conform(
                            placed, local_polys, surface, standoff=float(box["standoff"]),
                            iterations=4, stiffness=0.85, smooth_passes=4, relax_passes=4,
                            relax_strength=0.5, boundary_scale=0.55, near_limit=0.13,
                            chord_passes=2, chord_gain=0.6, fold_gain=0.3, max_move=0.010)
                        say("      conform: projected=%d worst=%.4f m chords %d->%d folds %d->%d"
                            % (stats["projected"], stats["worst_move"], stats["chords_before"],
                               stats["chords_after"], stats["folds_before"], stats["folds_after"]))
            if method in ("rebuild",):
                ev = body.evaluated_get(depsgraph)
                body_mesh = ev.to_mesh()
                body_matrix = ev.matrix_world.copy()
                rebuild_points = [body_matrix @ v.co for v in body_mesh.vertices]
                rebuild_normals = [(body_matrix.to_3x3() @ v.normal).normalized() for v in body_mesh.vertices]
                rebuild_polys = [tuple(p.vertices) for p in body_mesh.polygons]
                ev.to_mesh_clear()
                shell_points, shell_polys = rebuild_hand_shell(
                    rebuild_points, rebuild_normals, rebuild_polys, arm, hand["side"],
                    float(box["shell-clearance"]), float(box["cuff-length"]), surface.bvh,
                    box.get("offset", "normal"))
                if shell_points is None:
                    say("      rebuild FAILED for %s" % hand["side"])
                else:
                    shell_points = smooth_points(shell_points, shell_polys, int(box["shell-smooth"]))
                    shell_points, _pushed_shell = clear_penetration(
                        shell_points, surface.bvh, float(box["shell-clearance"]) * 0.90)
                    placed, local_polys = shell_points, shell_polys
                    local_tris = triangulate(local_polys)
                    replaced.append((shell_points, shell_polys))
                    say("      rebuild %s: %d verts / %d faces at %.1f mm clearance"
                        % (hand["side"], len(shell_points), len(shell_polys),
                           float(box["shell-clearance"]) * 1000.0))
            if method in ("retarget", "retarget-conform"):
                local_adj4 = local_adjacency(members, adj)
                new_points, new_polys, info = retarget(placed, local_polys, hand, box)
                if new_points is None:
                    say("      retarget REFUSED: %s - keeping the rigid pose" % info)
                else:
                    say("      retarget: %d verts / %d faces, pairs %s"
                        % (info["verts"], info["faces"],
                           " ".join("t%d->F%02d:%.3f" % (i, j + 1, d) for i, j, d in info["pairs"])))
                    placed, local_polys = new_points, new_polys
                    local_tris = triangulate(local_polys)
                    replaced.append((new_points, new_polys))
            if method in ("retarget-conform",):
                placed, stats = garment_fit.conform(
                    placed, local_polys, surface, standoff=float(box["standoff"]),
                    iterations=int(box["iterations"]), stiffness=0.9,
                    smooth_passes=int(box["smooth"]), relax_passes=int(box["relax"]),
                    relax_strength=0.5, boundary_scale=0.55, near_limit=0.16,
                    chord_passes=2, chord_gain=0.6, fold_gain=0.3,
                    max_move=float(box["conform-move"]))
                replaced[-1] = (placed, local_polys)
                say("      conform: projected=%d worst=%.4f m chords %d->%d folds %d->%d"
                    % (stats["projected"], stats["worst_move"], stats["chords_before"],
                       stats["chords_after"], stats["folds_before"], stats["folds_after"]))
            if method in ("aniso", "aniso-project", "aniso-conform"):
                full_hand = [p for p in body_points if (p - hand["wrist"]).length <= 0.24
                             and (p - hand["wrist"]).dot(hand["direction"]) >= -0.01]
                placed, scales = fit_extents(placed, hand, full_hand, margin=float(box["aniso-margin"]))
                placed, pushed = clear_penetration(placed, surface.bvh, float(box["hand-clearance"]) * 0.5)
                say("      aniso: scale (%.3f, %.3f, %.3f), pushed %d out of the body"
                    % (scales[0], scales[1], scales[2], pushed))
            if method in ("conform", "bigconform", "aniso-conform"):
                placed, stats = garment_fit.conform(
                    placed, local_polys, surface, standoff=float(box["standoff"]),
                    iterations=int(box["iterations"]), stiffness=0.9,
                    smooth_passes=int(box["smooth"]), relax_passes=int(box["relax"]),
                    relax_strength=0.5, boundary_scale=0.55, near_limit=0.16,
                    chord_passes=2, chord_gain=0.6, fold_gain=0.3,
                    max_move=float(box["conform-move"]))
                say("      conform: projected=%d worst=%.4f m chords %d->%d folds %d->%d"
                    % (stats["projected"], stats["worst_move"], stats["chords_before"],
                       stats["chords_after"], stats["folds_before"], stats["folds_after"]))
            if method in ("toward", "both"):
                segments = skeleton_segments(arm, hand["side"])
                for iteration in range(int(box["toward-iterations"])):
                    placed = shrink_toward_skeleton(placed, segments, float(box["toward-factor"]))
                    placed, pushed = clear_penetration(placed, surface.bvh, float(box["hand-clearance"]) * 0.5)
                    say("      toward pass %d: factor %.3f, pushed %d out of the body"
                        % (iteration + 1, float(box["toward-factor"]), pushed))
            if method in ("project", "aniso-project"):
                local = local_adjacency(members, adj)
                for iteration in range(int(box["project-iterations"])):
                    placed, hits, falls = project_along_normals(
                        placed, local_polys, surface.bvh, float(box["hand-clearance"]), local,
                        passes=2, step=float(box["project-step"]))
                    say("      project pass %d: %d normal hits, %d nearest-surface fallbacks"
                        % (iteration + 1, hits, falls))
                placed, pushed = clear_penetration(placed, surface.bvh, float(box["hand-clearance"]) * 0.5)
                say("      penetration: pushed %d" % pushed)
            if method in ("radial", "both"):
                segments = skeleton_segments(arm, hand["side"])
                local = local_adjacency(members, adj)
                placed, hits = radial_shrink(placed, segments, surface.bvh, float(box["hand-clearance"]),
                                             local, passes=int(box["smooth-moves"]))
                say("      radial: %d/%d vertices had a skin hit along their own azimuth" % (hits, len(placed)))
                placed, pushed = clear_penetration(placed, surface.bvh, float(box["hand-clearance"]) * 0.5)
                say("      penetration: pushed %d" % pushed)
            if method in ("tubes", "tubes-conform"):
                local_adj2 = local_adjacency(members, adj)
                wrist, direction = hand["wrist"], hand["direction"]
                thumb_components = segment_tubes(placed, local_adj2, wrist, direction,
                                                 hand["length"] * 0.42, minimum=12)
                thumb_component = min(thumb_components, key=len) if len(thumb_components) >= 2 else None
                finger_components = segment_tubes(placed, local_adj2, wrist, direction,
                                                  hand["length"] * float(box["knuckle"]), minimum=8)
                if thumb_component is not None:
                    finger_components = [c for c in finger_components
                                         if not (set(c) & set(thumb_component))]
                say("      tubes: %d finger components, thumb %s"
                    % (len(finger_components), "found" if thumb_component else "MISSING"))
                if len(finger_components) == 4 and thumb_component is not None:
                    tubes = [tube_axis(placed, comp, wrist, direction, hand["length"] * 0.42)
                             for comp in finger_components]
                    tubes.append(tube_axis(placed, thumb_component, wrist, direction,
                                           hand["length"] * 0.30))
                    # PAIR BY DISTANCE, greedily and one-to-one. Ordering the tubes along the knuckle line
                    # was the first version and it is only correct while the roll is correct; the distance
                    # table pairs a thumb with a thumb whatever the roll did, and its residuals say so.
                    pairs = []
                    for t_index, tube in enumerate(tubes):
                        for f_index in range(5):
                            pairs.append(((hand["tips"][f_index] - tube["tip"]).length, t_index, f_index))
                    pairs.sort()
                    assigned, used_tubes, used_fingers = [], set(), set()
                    for distance, t_index, f_index in pairs:
                        if t_index in used_tubes or f_index in used_fingers:
                            continue
                        used_tubes.add(t_index)
                        used_fingers.add(f_index)
                        assigned.append((t_index, f_index, distance))
                    assigned.sort()
                    for t_index, f_index, distance in assigned:
                        say("        tube %d -> Finger%02d  tip residual %.4f m  (glove %.3f / hand %.3f m)"
                            % (t_index, f_index + 1, distance,
                               (tubes[t_index]["tip"] - tubes[t_index]["base"]).length,
                               (hand["tips"][f_index] - hand["bases"][f_index]).length))
                    ordered = [tubes[t_index] for t_index, _f, _d in assigned]
                    fingers = [(hand["bases"][f_index], hand["tips"][f_index])
                               for _t, f_index, _d in assigned]
                    placed, made = pose_tubes(placed, ordered, fingers, radius=float(box["tube-radius"]),
                               wrist=hand["wrist"], direction=hand["direction"],
                               mode=box.get("weights", "membership"))
                    say("      tubes: posed %d limbs" % made)
                    tips = []
                    for index, point in enumerate(hand["tips"]):
                        tips.append("%d:%.3f" % (index + 1, min((point - q).length for q in placed)))
                    say("      %s after posing, fingertip -> nearest glove: %s m"
                        % (hand["side"], " ".join(tips)))
                else:
                    say("      tubes: not 4+1 components - skipped")
            if method in ("tubes-conform",):
                placed, stats = garment_fit.conform(
                    placed, local_polys, surface, standoff=float(box["standoff"]),
                    iterations=4, stiffness=0.85, smooth_passes=4, relax_passes=4,
                    relax_strength=0.5, boundary_scale=0.55, near_limit=0.13,
                    chord_passes=2, chord_gain=0.6, fold_gain=0.3, max_move=0.012)
                say("      conform: projected=%d worst=%.4f m chords %d->%d folds %d->%d"
                    % (stats["projected"], stats["worst_move"], stats["chords_before"],
                       stats["chords_after"], stats["folds_before"], stats["folds_after"]))
            if not replaced:
                for k, i in enumerate(members):
                    moved[i] = placed[k]
        if replaced and len(replaced) == len(units_sorted):
            # A RETARGETED GLOVE IS A DIFFERENT MESH. Subdivision changes the vertex count, so the
            # index-for-index write that keeps weights cannot be used; the object's mesh is rebuilt from the
            # two retargeted units instead. Only done when BOTH hands were retargeted, or one glove would be
            # silently deleted from the deliverable.
            all_points, all_polys = [], []
            for unit_points, unit_polys in replaced:
                base = len(all_points)
                all_points.extend(unit_points)
                all_polys.extend(tuple(i + base for i in poly) for poly in unit_polys)
            mesh = bpy.data.meshes.new(garment + "_retarget")
            # `all_points` is already world space - see world_identity(). Writing it through an inverse matrix
            # was the x100 bug; writing it as-is needs the object to be identity first.
            dropped = world_identity(fitted)
            mesh.from_pydata([tuple(p) for p in all_points], [], all_polys)
            mesh.update()
            for material in fitted.data.materials:
                mesh.materials.append(material)
            fitted.data = mesh
            fitted.data.update()
            say("WROTE %s as a REPLACED mesh: %d verts / %d faces (weights must be rebuilt by the fit)"
                % (garment, len(all_points), len(all_polys)))
            continue
        if any(p is None for p in moved):
            say("SKIP %s: %d vertices unclaimed" % (garment, sum(1 for p in moved if p is None)))
            continue
        # WORLD SPACE, IDENTITY OBJECT. `moved` came out of the rebuild in world coordinates, so it is assigned
        # directly; the object is identity first so nothing re-scales it afterwards.
        dropped = world_identity(fitted)
        for i, point in enumerate(moved):
            fitted.data.vertices[i].co = point
        fitted.data.update()
        lo = [min(v.co[k] for v in fitted.data.vertices) for k in range(3)]
        hi = [max(v.co[k] for v in fitted.data.vertices) for k in range(3)]
        say("WROTE %s %d vertices | world_identity scale=%.4f bbox=(%.3f,%.3f,%.3f)..(%.3f,%.3f,%.3f) "
            "dropped_modifiers=%s"
            % (garment, len(moved), fitted.matrix_world.to_scale().x,
               lo[0], lo[1], lo[2], hi[0], hi[1], hi[2], ",".join(dropped) or "-"))
        # correspondence: with one rigid transform per glove, world edge lengths scale by a constant
        ratios = []
        for i in range(0, len(raw), 13):
            for j in adj[i][:1]:
                a = ((fitted.matrix_world @ Vector(fitted.data.vertices[i].co))
                     - (fitted.matrix_world @ Vector(fitted.data.vertices[j].co))).length
                b = (raw[i] - raw[j]).length
                if b > 1e-6:
                    ratios.append(a / b)
        ratios.sort()
        say("      correspondence ratio median %.4f p5 %.4f p95 %.4f"
            % (numpy.percentile(ratios, 50), numpy.percentile(ratios, 5), numpy.percentile(ratios, 95)))

    if box["out"]:
        os.makedirs(os.path.dirname(os.path.abspath(box["out"])), exist_ok=True)
        bpy.context.preferences.filepaths.save_version = 0
        bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(box["out"]))
        say("SAVED %s" % box["out"])
    say("GLOVE_DEV_DONE")


def polys_of_members(members, polys):
    """The unit's own polygons, renumbered into its local point list - a BVH's indices are local."""
    where = {g: l for l, g in enumerate(members)}
    return [tuple(where[i] for i in poly) for poly in polys if all(i in where for i in poly)]


if __name__ == "__main__":
    tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    main(tail)
