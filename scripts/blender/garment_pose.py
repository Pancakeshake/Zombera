"""Measured authored sleeve pose for the chest-garment placer.

Scope: pure geometry on `mathutils.Vector` lists and polygon index tuples. Two independent readings of each
sleeve's authored angle below horizontal, so `place_shirt`'s sleeve drop corrects from the garment's OWN
pose instead of assuming a T-pose. Nothing here moves a vertex, reads `bpy`, or depends on the body.

Both methods share one cuff search: boundary loops with >= 8 vertices whose mean radius is >= 3% of the
garment height, the most lateral qualifying loop on each side of `centre_x`. A loop whose boundary is not a
simple 2-regular cycle is skipped (its plane normal would be meaningless).

`centre` fixes the fixed 60-75% |x| band, which is still torso on Police and understated its sleeve. The
torso's lateral end comes from a CROSS-SECTION DEPTH test along x: 2% slices of |x - centre_x|, each slice's
front-to-back (y) extent, walking outward while it stays >= 55% of the median central-torso depth. Two
consecutive thin/empty slices end the torso, and a picked cuff must be outboard of it. The shoulder-joint
proxy is the centre of the sleeve's cross-section 4 boundary rings inboard of the cuff rim, found
topologically so a baggy torso or a hanging sleeve cannot swallow it.

`normal` reads the angle off the cuff loop's plane normal: the loop is ordered into its boundary cycle,
Newell's area-weighted sum gives the normal, oriented outward along (cuff centre - joint), and
angle = asin(-normal.z). Independent of sleeve length in x, so trust it on a cuff-dominated source.

Angles are positive BELOW horizontal. Left is +x (the body's own left). Both methods are always computed and
logged; `method` only decides the returned pair.
"""

import math

from mathutils import Vector

MIN_CUFF_VERTS = 8          # a cuff is an opening, not a stitch hole
MIN_CUFF_RADIUS_FRAC = 0.03  # of garment height; same guard the step-1 probe uses
TORSO_DEPTH_FRAC = 0.55     # slice Y-extent below this fraction of the torso depth = past the torso
THIN_RUN = 2                # consecutive thin slices that end the torso
SLICE_FRAC = 0.02           # slice width as a fraction of the garment's X width


def _say(say, message):
    if say is not None:
        say(message)


def _boundary_edges(tris):
    use = {}
    for poly in tris:
        n = len(poly)
        for a in range(n):
            i, j = poly[a], poly[(a + 1) % n]
            key = (i, j) if i < j else (j, i)
            use[key] = use.get(key, 0) + 1
    return [edge for edge, count in use.items() if count == 1]


def _components(edges):
    neighbours = {}
    for i, j in edges:
        neighbours.setdefault(i, set()).add(j)
        neighbours.setdefault(j, set()).add(i)
    seen, out = set(), []
    for start in neighbours:
        if start in seen:
            continue
        stack, comp = [start], []
        seen.add(start)
        while stack:
            v = stack.pop()
            comp.append(v)
            for n in neighbours[v]:
                if n not in seen:
                    seen.add(n)
                    stack.append(n)
        out.append(sorted(comp))
    return out


def _ordered_loop(comp, adjacency):
    members = set(comp)
    nbrs = {i: sorted(adjacency[i] & members) for i in comp}
    if any(len(row) != 2 for row in nbrs.values()):
        return None
    start, prev, cur = comp[0], None, comp[0]
    order = [start]
    while True:
        a, b = nbrs[cur]
        nxt = a if a != prev else b
        if nxt == start:
            break
        if nxt in order:
            return None
        order.append(nxt)
        prev, cur = cur, nxt
    return order if len(order) == len(comp) else None


def _newell(points, centre):
    total = Vector((0.0, 0.0, 0.0))
    for i, p in enumerate(points):
        q = points[(i + 1) % len(points)]
        total += (p - centre).cross(q - centre)
    return total.normalized() if total.length > 1e-12 else None


def _loop_rows(points, tris, say):
    """Every boundary loop big enough to be an opening, with centre, mean radius and plane normal."""
    edges = _boundary_edges(tris)
    adjacency = {}
    for i, j in edges:
        adjacency.setdefault(i, set()).add(j)
        adjacency.setdefault(j, set()).add(i)
    rows = []
    for comp in _components(edges):
        if len(comp) < MIN_CUFF_VERTS:
            continue
        order = _ordered_loop(comp, adjacency)
        if order is None:
            _say(say, "sleeve angles: skipped a %d-vertex loop that is not a simple boundary cycle"
                 % len(comp))
            continue
        loop = [points[i] for i in order]
        centre = sum(loop, Vector()) / float(len(loop))
        radius = sum((p - centre).length for p in loop) / float(len(loop))
        normal = _newell(loop, centre)
        if normal is None:
            continue
        rows.append({"verts": len(comp), "indices": comp, "centre": centre,
                     "radius": radius, "normal": normal})
    return rows


def _pick_cuffs(rows, cx, height):
    min_radius = MIN_CUFF_RADIUS_FRAC * height
    usable = [row for row in rows if row["verts"] >= MIN_CUFF_VERTS and row["radius"] >= min_radius]
    picked = {}
    for side, name in ((1, "left"), (-1, "right")):
        pool = [row for row in usable if (row["centre"].x - cx) * side > 0]
        if pool:
            picked[name] = max(pool, key=lambda row: abs(row["centre"].x - cx))
    return picked if len(picked) == 2 else None


def _slice_depths(points, cx, step, nbins):
    """Per-slice (y extent, point count) outward from centre_x, with empty slices as (None, 0)."""
    bins = [[] for _ in range(nbins)]
    for p in points:
        b = int(abs(p.x - cx) / step)
        if b < nbins:
            bins[b].append(p)
    depths = []
    for row in bins:
        ys = [p.y for p in row]
        depths.append(((max(ys) - min(ys)) if len(row) >= 2 else None, len(row)))
    return depths


def _torso_end(points, cx, step, nbins, depths, say):
    """Outer |x| of the torso by the cross-section depth test, or None when there is no torso/sleeve split."""
    span = nbins * step
    central = [d for b, (d, _n) in enumerate(depths)
               if d is not None and (b + 0.5) * step <= 0.15 * span]
    if not central:
        _say(say, "sleeve angles: centre method has no central torso slices")
        return None
    central.sort()
    threshold = TORSO_DEPTH_FRAC * central[len(central) // 2]
    torso_bin, thin = None, 0
    for b, (depth, _count) in enumerate(depths):
        if depth is not None and depth >= threshold:
            torso_bin, thin = b, 0
            continue
        thin += 1
        if thin >= THIN_RUN and torso_bin is not None:
            break
    if torso_bin is None or torso_bin >= nbins - THIN_RUN:
        _say(say, "sleeve angles: centre method found no torso end (no thin cross-section outboard)")
        return None
    return (torso_bin + 1) * step


def _mesh_adjacency(tris):
    """Full polygon-edge adjacency (the surface graph the cuff rings are grown over)."""
    adjacency = {}
    for poly in tris:
        n = len(poly)
        for a in range(n):
            i, j = poly[a], poly[(a + 1) % n]
            adjacency.setdefault(i, set()).add(j)
            adjacency.setdefault(j, set()).add(i)
    return adjacency


def _cuff_rings(adjacency, cuff, depth=4):
    """Vertices exactly `depth` graph rings inboard of the cuff loop: the sleeve's shoulder-side section."""
    seen = {i: 0 for i in cuff["indices"]}
    frontier = set(cuff["indices"])
    shell = []
    for level in range(1, depth + 1):
        nxt = set()
        for v in frontier:
            nxt.update(n for n in adjacency[v] if n not in seen)
        for n in nxt:
            seen[n] = level
        shell = sorted(nxt)
        frontier = nxt
    return shell


def _joint_proxy(adjacency, cuff, points):
    """Cross-section centre of the sleeve one section inboard of the cuff rim (the joint proxy).

    Found topologically (4 boundary rings), not at a fixed fraction of the garment width.
    """
    shell = _cuff_rings(adjacency, cuff)
    if len(shell) < 4:
        return None
    few = [points[i] for i in shell]
    ys = [p.y for p in few]
    zs = [p.z for p in few]
    return Vector((sum(p.x for p in few) / len(few),
                   (min(ys) + max(ys)) * 0.5, (min(zs) + max(zs)) * 0.5))


def _centre_angle(joint, cuff):
    """atan2 of the drop from the joint to the cuff centre, positive below horizontal."""
    if joint is None:
        return None
    run = abs(cuff["centre"].x - joint.x)
    if run <= 1e-6:
        return None
    return math.degrees(math.atan2(joint.z - cuff["centre"].z, run))


def _normal_angle(cuff, joint, side):
    """Angle below horizontal of the outward-oriented cuff-plane normal."""
    normal = cuff["normal"].copy()
    outward = (cuff["centre"] - joint) if joint is not None else Vector((float(side), 0.0, 0.0))
    if normal.dot(outward) < 0.0:
        normal = -normal
    return math.degrees(math.asin(max(-1.0, min(1.0, -normal.z))))


def _log_angles(say, centre, normal):
    def text(pair):
        ok = pair["left"] is not None and pair["right"] is not None
        return "%.2f/%.2f" % (pair["left"], pair["right"]) if ok else "n/a"
    _say(say, "sleeve angles: centre L/R %s deg, normal L/R %s deg" % (text(centre), text(normal)))


def sleeve_angles(points, tris, centre_x, method, say):
    """Authored sleeve angle below horizontal per side: {left, right, detail}, or None.

    `method` only selects the returned pair; both methods are always computed and logged. None means the
    two cuffs, or the selected method's two angles, cannot be measured - the caller keeps its old drop.
    """
    pts = [Vector(p) for p in points]
    if len(pts) < MIN_CUFF_VERTS or not tris:
        _say(say, "sleeve angles: too little geometry (%d points, %d polys)" % (len(pts), len(tris)))
        return None
    xs = [p.x for p in pts]
    cx = centre_x if centre_x is not None and min(xs) <= centre_x <= max(xs) \
        else 0.5 * (min(xs) + max(xs))
    zs = [p.z for p in pts]
    height = max(zs) - min(zs)
    rows = _loop_rows(pts, tris, say)
    cuffs = _pick_cuffs(rows, cx, height)
    if cuffs is None:
        _say(say, "sleeve angles: no two qualifying cuff loops (largest loops: %s) - not measured"
             % (", ".join("%dv r%.3f" % (row["verts"], row["radius"])
                          for row in sorted(rows, key=lambda row: row["verts"], reverse=True)[:4])
                or "none"))
        return None
    width = max(xs) - min(xs)
    step = max(0.005, SLICE_FRAC * width)
    nbins = int(width / step) + 1
    depths = _slice_depths(pts, cx, step, nbins)
    torso_end = _torso_end(pts, cx, step, nbins, depths, say)
    if torso_end is not None:
        inside = [name for side, name in ((1, "left"), (-1, "right"))
                  if abs(cuffs[name]["centre"].x - cx) <= torso_end]
        if inside:
            _say(say, "sleeve angles: picked loop(s) %s are not outboard of the torso end (|x-c| %.3f m) -"
                 " no cuff, not measured" % ("/".join(inside), torso_end))
            return None
    adjacency = _mesh_adjacency(tris)
    centre, normal = {}, {}
    for side, name in ((1, "left"), (-1, "right")):
        joint = _joint_proxy(adjacency, cuffs[name], pts)
        centre[name] = _centre_angle(joint, cuffs[name])
        normal[name] = _normal_angle(cuffs[name], joint, side)
    _say(say, "sleeve angles: torso ends at |x-c| %.3f m, cuffs L %.3f/R %.3f m from centre"
         % (torso_end or -1.0, abs(cuffs["left"]["centre"].x - cx),
            abs(cuffs["right"]["centre"].x - cx)))
    _log_angles(say, centre, normal)
    chosen = centre if method == "centre" else normal
    if chosen["left"] is None or chosen["right"] is None:
        _say(say, "sleeve angles: %s method gave no angle on both sides - not measured" % method)
        return None
    return {"left": chosen["left"], "right": chosen["right"],
            "detail": {"method": method, "centre": centre, "normal": normal,
                       "torso_end_m": torso_end, "cx": cx,
                       "cuffs": {name: tuple(cuffs[name]["centre"]) for name in ("left", "right")}}}
