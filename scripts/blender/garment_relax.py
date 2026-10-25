"""Taubin relaxation and boundary pinning for garment conforming.

Scope
-----
This module holds the two relax primitives added for the crop-top fix. It is imported by
`garment_fit.conform` only when the caller asks for Taubin smoothing or boundary pinning, so the
default fit path does not touch it.

Why Taubin
----------
`garment_fit.conform`'s original tangential relax is plain neighbour averaging. That is a Laplacian
smooth, which shrinks an open boundary inward a little on every pass: on the 1500q retopo'd shirt,
`--conform-iterations 24` removed the folds but pulled the hem from the hip up to the ribs. Taubin's
lambda|mu pair alternates a shrinking step with an expanding one, so it smooths the interior without
the net boundary shrink. Both steps are projected onto the body tangent plane, exactly like the
original relax, so the cloth still slides along the skin rather than into it.

Pinning
-------
Pinning is the blunt alternative: hold every vertex within N graph rings of an opening (hem, cuffs,
collar) exactly where it is, and let the relax move only the interior. `boundary_pin_set` returns
that vertex set. Pinned vertices still contribute to their neighbours' averages, so they act as
anchors rather than being deleted.

Everything here is pure geometry: points are `mathutils.Vector`, `adjacency` is a list of neighbour
sets, and `body` is any object exposing `nearest(point) -> (loc, normal, index, dist, direction)`.
"""

from mathutils import Vector


def boundary_pin_set(adjacency, boundary, rings_to_pin):
    """Return the vertices within `rings_to_pin` graph rings of an open boundary.

    `boundary` is an iterable of boundary vertex indices (ring 0). Rings are breadth-first over
    `adjacency`. `rings_to_pin <= 0` returns an empty set: nothing is pinned, which is the default
    the existing fit path relies on.

    The walk is bounded by `rings_to_pin`, so on a 1500-vertex shirt with a value of 2 or 4 it visits
    only the opening neighbourhood, not the whole mesh.
    """
    if rings_to_pin is None or rings_to_pin <= 0:
        return set()

    pinned = set(boundary)
    frontier = list(pinned)
    for _ in range(rings_to_pin):
        nxt = []
        for v in frontier:
            for n in adjacency[v]:
                if n not in pinned:
                    pinned.add(n)
                    nxt.append(n)
        frontier = nxt
        if not frontier:
            break
    return pinned


def _tangential_delta(points, adjacency, body, i):
    """Neighbour-average minus the point, with the body-normal component removed.

    Returns `None` when the vertex has no neighbours. Mirrors the original relax: the normal used is
    the body's nearest-surface normal, and only that component is removed, so the step lies in the
    tangent plane while the stand-off is left alone.
    """
    neighbours = adjacency[i]
    if not neighbours:
        return None

    acc = Vector((0.0, 0.0, 0.0))
    for j in neighbours:
        acc += points[j]
    delta = acc / len(neighbours) - points[i]

    hit = body.nearest(points[i])
    if hit is not None:
        normal = hit[1]
        delta = delta - normal * delta.dot(normal)
    return delta


def _weighted_step(points, adjacency, body, weights, pinned, scale):
    """One Laplacian step of `scale` (signed), scaled per vertex by `weights`.

    Pinned vertices are not written. They are still read as neighbours, so the rest of the mesh is
    smoothed against fixed opening vertices instead of drifting away from them.
    """
    nxt = list(points)
    for i in range(len(points)):
        if i in pinned:
            continue
        delta = _tangential_delta(points, adjacency, body, i)
        if delta is None:
            continue
        factor = scale if weights is None else scale * weights[i]
        nxt[i] = points[i] + delta * factor
    return nxt


def taubin_relax(points, adjacency, body, passes, lam, mu_factor=1.06, weights=None, pinned=None):
    """Taubin lambda|mu smoothing, tangential to the body, with the relax's weight semantics.

    One pass is a positive step of `lam` followed by a negative step of `-lam * mu_factor`, each
    computed from the positions left by the previous step. `lam` is the caller's per-pass relax
    strength and `weights` is the same per-vertex multiplier the original relax uses (`strength`
    folded into the boundary ramp), so the two relaxers are interchangeable at the call site.

    `pinned` is a set of vertex indices held fixed. `mu_factor` above 1.0 makes the expanding step
    slightly larger than the shrinking one and keeps the pass close to volume preserving.

    Input points are not modified in place; the relaxed list is returned.
    """
    pts = [p.copy() for p in points]
    hold = pinned if pinned is not None else set()
    lam = float(lam)
    for _ in range(max(0, passes)):
        pts = _weighted_step(pts, adjacency, body, weights, hold, lam)
        pts = _weighted_step(pts, adjacency, body, weights, hold, -lam * mu_factor)
    return pts
