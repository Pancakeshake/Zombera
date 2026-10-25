"""Face-centre clearance for shaped garments (iteration 14, default OFF).

SCOPE: close the gap the verification's `no body through the cloth` check measures and the per-vertex
`clear_penetration` cannot see. A garment face on this asset spans 5-19 cm, so all three corners can be
verifiably outside the body while the MIDDLE of the face sits inside it: on the female shirt 6 of 1442 face
centres (0.42%) are inside by up to 31.6 mm, and they render as two pale discs on the bust. This module
pushes the centre of such a face out to a stand-off along the body normal and spreads that push over the
face's own vertices (max per vertex, never summed), then carries half of the displacement into their 1-ring
so no step edge appears.

The inside test is the verification's own - `(centre - hit).dot(normal)` from the same BVH - so the fix and
the check agree. It moves POINTS ONLY: vertex count, faces and UVs are untouched, which is what lets the
atlas survive where `--chest-conform`'s subdivision loses it.
"""

from mathutils import Vector


def _rings(faces, count):
    """The 1-ring of each vertex, built from the face list (no edge table needed)."""
    ring = [set() for _ in range(count)]
    for face in faces:
        for i in face:
            if 0 <= i < count:
                ring[i].update(face)
    for i, near in enumerate(ring):
        near.discard(i)
    return ring


def _face_push(points, face, bvh, standoff):
    """Return (delta, inside_depth) for one face, or None when it already stands clear."""
    centre = Vector()
    for i in face:
        centre += points[i]
    centre /= max(1, len(face))
    loc, nor, _idx, _dist = bvh.find_nearest(centre, 1.0)
    if loc is None or nor is None:
        return None
    signed = (centre - loc).dot(nor)
    if signed >= standoff:
        return None
    return nor * (standoff - signed), max(0.0, -signed)


def _push_pass(points, faces, bvh, standoff):
    """One pass: push every face centre that is inside or closer than `standoff`."""
    pushes = [None] * len(points)
    inside = 0
    pushed = 0
    worst_depth = 0.0
    for face in faces:
        hit = _face_push(points, face, bvh, standoff)
        if hit is None:
            continue
        delta, depth = hit
        pushed += 1
        if depth > 0.0:
            inside += 1
            worst_depth = max(worst_depth, depth)
        for i in face:
            if pushes[i] is None or delta.length > pushes[i].length:
                pushes[i] = delta.copy()
    moved = 0
    worst = 0.0
    for i, delta in enumerate(pushes):
        if delta is None:
            continue
        points[i] = points[i] + delta
        moved += 1
        worst = max(worst, delta.length)
    return pushes, {"inside": inside, "pushed": pushed, "worst_depth": worst_depth,
                    "moved": moved, "worst": worst}


def _smooth_ring(points, base, pushes, ring, passes=2):
    """Carry half of the pushed displacement into the 1-ring around each pushed vertex."""
    moved = set()
    worst = 0.0
    for _ in range(passes):
        carry = {}
        for i, delta in enumerate(pushes):
            if delta is None:
                continue
            step = points[i] - base[i]
            for j in ring[i]:
                if pushes[j] is None:
                    carry.setdefault(j, []).append(step)
        for j, steps in carry.items():
            total = Vector()
            for step in steps:
                total += step
            shift = total / len(steps) * 0.5
            points[j] = points[j] + shift
            moved.add(j)
            worst = max(worst, shift.length)
    return len(moved), worst


def clear_face_centres(points, faces, bvh, standoff=0.008, passes=4, say=None):
    """Push inside face CENTRES out to `standoff`, then smooth their 1-ring.

    Returns (points, stats). Each pass logs faces inside, worst depth, vertices moved and worst move.
    Stops early when no face centre is inside the body. Points are copied; faces are never touched.
    """
    say = say or (lambda *_args: None)
    points = list(points)
    count = len(points)
    ring = _rings(faces, count)
    stats = {"passes": 0, "inside": 0, "pushed": 0, "worst_depth": 0.0,
             "moved": 0, "worst": 0.0, "smoothed": 0}
    total = max(0, int(passes))
    for k in range(total):
        base = list(points)
        pushes, row = _push_pass(points, faces, bvh, standoff)
        smoothed = 0
        if row["moved"]:
            smoothed, _worst_shift = _smooth_ring(points, base, pushes, ring, 2)
        stats.update(row)
        stats["passes"] = k + 1
        stats["smoothed"] += smoothed
        say("      face-clear %d/%d: %d face(s) inside (worst %.4f m), %d face(s) pushed, "
            "%d vertex(es) moved (worst %.4f m), %d neighbour(s) smoothed"
            % (k + 1, total, row["inside"], row["worst_depth"], row["pushed"],
               row["moved"], row["worst"], smoothed))
        if row["inside"] == 0:
            break
    return points, stats
