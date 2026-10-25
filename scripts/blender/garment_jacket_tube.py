"""Geometry and per-band tube rebuild for the jacket-only sleeve pass.

MEASURED REASON. The selection and rotation live in `garment_jacket_sleeve.py`; this module supplies the
reverted `garment_sleeve_seat.py` part that measured right on High_Collared (67.5/67.5 % visible, 0/0 inside)
and Plaid (61.2/70.0 %, 0/0): rebuild each ring as a circle at the body's own limb section + 12-20 mm on the
wrist -> elbow -> shoulder path. It also holds the pure vector/graph helpers so `--check` can import the pair
without bpy or mathutils; mathutils is imported only inside the two BVH calls.
"""

import heapq
import math

MAX_RADIUS = 0.140
SECTION_RAYS = 24
SECTION_REACH = 0.30
SECTION_SPREAD = 2.5
CLEAR = 0.016


def _xyz(p):
    return (float(p[0]), float(p[1]), float(p[2]))


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _add(a, b):
    return (a[0] + b[0], a[1] + b[1], a[2] + b[2])


def _mul(a, k):
    return (a[0] * k, a[1] * k, a[2] * k)


def _dot(a, b):
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]


def _cross(a, b):
    return (a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0])


def _length(a):
    return math.sqrt(_dot(a, a))


def _unit(a):
    length = _length(a)
    return _mul(a, 1.0 / length) if length > 1e-12 else (0.0, 0.0, 0.0)


def _same(template, co):
    """Keep Blender's Vector type through a write; a plain tuple stays a tuple for the self-check."""
    return type(template)(co) if hasattr(template, "x") else tuple(co)


def _centroid(points, members):
    total = (0.0, 0.0, 0.0)
    for i in members:
        total = _add(total, _xyz(points[i]))
    return _mul(total, 1.0 / max(1, len(members)))


def _ring(points, members):
    centre = _centroid(points, members)
    radius = sum(_length(_sub(_xyz(points[i]), centre)) for i in members) / float(max(1, len(members)))
    return centre, radius


def graph(tris, nverts):
    """Vertex adjacency and edge-use counts; edge use 1 is a real opening (the cuff)."""
    adjacency = [set() for _ in range(nverts)]
    edge_use = {}
    for face in tris:
        k = len(face)
        for a in range(k):
            i, j = face[a], face[(a + 1) % k]
            adjacency[i].add(j)
            adjacency[j].add(i)
            key = (i, j) if i < j else (j, i)
            edge_use[key] = edge_use.get(key, 0) + 1
    return adjacency, edge_use


def boundary_loops(edge_use):
    """Ordered boundary loops; non-manifold rims simply stop rather than inventing a loop."""
    neighbours = {}
    for (i, j), count in edge_use.items():
        if count == 1:
            neighbours.setdefault(i, set()).add(j)
            neighbours.setdefault(j, set()).add(i)
    loops, seen = [], set()
    for start in sorted(neighbours):
        if start in seen:
            continue
        loop = [start]
        seen.add(start)
        previous, current = None, start
        while True:
            options = [v for v in neighbours[current] if v != previous]
            if not options:
                break
            step = options[0]
            if step == start or step in seen:
                break
            loop.append(step)
            seen.add(step)
            previous, current = current, step
        if len(loop) >= 3:
            loops.append(loop)
    return loops


def geodesic(adjacency, points, seeds):
    """Surface distance from the cuff, so a band's station follows the cloth rather than a ring index."""
    inf = float("inf")
    dist = [inf] * len(points)
    heap = []
    for seed in seeds:
        dist[seed] = 0.0
        heapq.heappush(heap, (0.0, seed))
    while heap:
        here, i = heapq.heappop(heap)
        if here > dist[i] + 1e-12:
            continue
        base = _xyz(points[i])
        for j in adjacency[i]:
            step = here + _length(_sub(_xyz(points[j]), base))
            if step < dist[j] - 1e-12:
                dist[j] = step
                heapq.heappush(heap, (step, j))
    return dist


def _basis(axis):
    ref = _cross(axis, (0.0, 0.0, 1.0))
    if _length(ref) < 1e-6:
        ref = _cross(axis, (1.0, 0.0, 0.0))
    u = _unit(ref)
    return u, _unit(_cross(axis, u))


def _path_point(t, wrist, elbow, shoulder):
    """Point and outward axis at sleeve parameter t: 0 = cuff/wrist, 1 = armhole/shoulder."""
    l1, l2 = _length(_sub(elbow, wrist)), _length(_sub(shoulder, elbow))
    total = max(l1 + l2, 1e-6)
    s = max(0.0, min(1.0, t)) * total
    if s <= l1 and l1 > 1e-9:
        return _add(wrist, _mul(_sub(elbow, wrist), s / l1)), _unit(_sub(wrist, elbow))
    if l2 > 1e-9:
        return _add(elbow, _mul(_sub(shoulder, elbow), (s - l1) / l2)), _unit(_sub(elbow, shoulder))
    return wrist, _unit(_sub(wrist, elbow))


def bvh_origin(co):
    """Blender's BVH wants a Vector; import it lazily so this module stays importable by `--check`."""
    from mathutils import Vector  # noqa: E402
    return Vector(co)


def section_radius(bvh, origin, axis):
    """Median body distance around `origin`, or nearest-surface distance when rays cannot close."""
    if bvh is None:
        return None
    origin_v, axis_v = bvh_origin(origin), bvh_origin(axis)
    helper = (0.0, 0.0, 1.0) if abs(axis[2]) < 0.9 else (1.0, 0.0, 0.0)
    e1 = _unit(_cross(axis, helper))
    e2 = _unit(_cross(e1, axis))
    hits = []
    for s in range(SECTION_RAYS):
        ang = 2.0 * math.pi * s / float(SECTION_RAYS)
        direction = _add(_mul(e1, math.cos(ang)), _mul(e2, math.sin(ang)))
        found = bvh.ray_cast(origin_v, bvh_origin(direction), SECTION_REACH)
        if found[0] is not None:
            hits.append(found[3])
    if len(hits) == SECTION_RAYS:
        ordered = sorted(hits)
        median, high = ordered[len(ordered) // 2], ordered[-1]
        if high <= SECTION_SPREAD * max(median, 1e-6):
            return median
    found = bvh.find_nearest(origin_v, 1.0)
    return found[3] if found[0] is not None else None


def rebuild_tube(points, rings, dist, L, sign, body_bvh, say=None, clear=CLEAR, stations=None):
    """Circle each band on the wrist->elbow->shoulder path at its own limb section + `clear`.

    `stations` (0 cuff .. 1 armhole) is the OPT-IN authored-station mapping from `garment_jacket_rings`;
    None keeps the committed geodesic fraction, so every row that does not ask for it is unchanged.
    """
    wrist = _xyz(L["left_hand"] if sign > 0 else L["right_hand"])
    shoulder = _xyz(L["left_arm"] if sign > 0 else L["right_arm"])
    elbow = L.get("left_elbow" if sign > 0 else "right_elbow")
    elbow = _xyz(elbow) if elbow is not None else _mul(_add(wrist, shoulder), 0.5)
    g_armhole = sum(dist[i] for i in rings[-1]) / float(len(rings[-1]))
    ramp = max(1e-6, min(0.55 * g_armhole, 0.20))
    out, radii_used, moved = list(points), [], 0
    for b, members in enumerate(rings[:-1]):
        t = (stations[b] if stations is not None
             else 1.0 - (g_armhole - sum(dist[i] for i in members) / float(len(members))) / max(1e-6, g_armhole))
        axis_pt, axis = _path_point(t, wrist, elbow, shoulder)
        section = section_radius(body_bvh, axis_pt, axis)
        keep_r = _ring(out, members)[1]
        # NEVER SHRINK THE AUTHORED TUBE TO A BAD SECTION. Measured on the male wrist, `find_nearest`
        # returned 18 mm from the bone head while the authored cuff is 45 mm; a 34 mm rebuilt ring put
        # 37 vertices inside the arm. The authored radius is the lower bound.
        radius = min(MAX_RADIUS, max(keep_r, (section + clear) if section is not None else 0.0))
        radii_used.append(radius)
        u, v = _basis(axis)
        angles = {}
        for i in members:
            radial = _sub(_xyz(out[i]), axis_pt)
            angles[i] = math.atan2(_dot(radial, v), _dot(radial, u))
        # CIRCULAR MEAN, not the mean POSITION: a ring's centroid is the axis, so atan2(mean radial) is
        # noise. It made adjacent bands start at unrelated angles and the faces between them twisted -
        # measured on High_Collared as 179/900 face centres inside after the final rebuild.
        base = math.atan2(sum(math.sin(a) for a in angles.values()),
                          sum(math.cos(a) for a in angles.values()))
        ordered = sorted(members, key=lambda i: angles[i])
        for k, i in enumerate(ordered):
            gap = g_armhole - dist[i]
            w = min(1.0, max(0.0, gap / ramp))
            w = w * w * (3.0 - 2.0 * w)
            if w <= 0.0:
                continue
            angle = base + 2.0 * math.pi * float(k) / float(len(ordered))
            direction = _add(_mul(u, math.cos(angle)), _mul(v, math.sin(angle)))
            local = radius
            hit = body_bvh.ray_cast(bvh_origin(axis_pt), bvh_origin(direction), MAX_RADIUS) if body_bvh else (None,)
            if hit[0] is not None:
                local = min(MAX_RADIUS, max(radius, hit[3] + clear))
            target = _add(axis_pt, _mul(direction, local))
            if body_bvh is not None:
                # A RAY FROM THE AXIS CAN EXIT THROUGH A DIFFERENT SURFACE than the vertex faces (the wrist
                # is not round; measured -18 mm at a cuff vertex). Clamp the target itself: if it is inside
                # the body, put it on the nearest skin + `clear` before blending.
                loc, nor, _idx, _dist = body_bvh.find_nearest(bvh_origin(target), 1.0)
                if loc is not None:
                    target_v = bvh_origin(target)
                    if (target_v - loc).dot(nor) < clear:
                        target = _xyz(loc + nor * clear)
            out[i] = _add(_xyz(out[i]), _mul(_sub(target, _xyz(out[i])), w))
            moved += 1
    if say is not None:
        say("      jacket tube %s: %d bands, %d verts rebuilt, radius %.4f-%.4f m"
            % ("left" if sign > 0 else "right", len(rings), moved,
               min(radii_used) if radii_used else 0.0, max(radii_used) if radii_used else 0.0))
    return out
