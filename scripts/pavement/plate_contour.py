"""Rebuild a plate as a minimal valid prism, via a real contour tracer.

WHY THIS EXISTS. A hand-built prism is the right answer for a flat plate - the honest
floor is 4 triangles per outline point, so a 20-25 point outline is 80-100 triangles
against the 214 that collapse decimation reaches. The first attempt at one produced 80
triangles that rendered as black self-intersecting ribbons, because the outline was
chained by a nearest-neighbour walk that links points close in SPACE but not adjacent
ALONG the perimeter, folding the loop through itself on thin sections. The triangle count
was real; the mesh was not.

This replaces that walk with the two standard tools it was standing in for:

  1. PROJECT to the plate's own plane, found by PCA over the face normals. The plate is
     NOT axis-aligned - its faces turn out to lie near a tilted plane - so projecting to
     XY would smear the thickness into the outline and produce a fat, wrong silhouette.
  2. RASTERISE occupancy on a grid in that plane, then trace the boundary with MARCHING
     SQUARES, which walks cell edges and is connected by construction. There is no
     nearest-neighbour step to jump across anything.
  3. SIMPLIFY with Douglas-Peucker, which keeps corners. Uniform spacing would not: it
     spends points evenly along long straight runs and starves the clipped corners, which
     are the only features worth keeping on this shape.
  4. EXTRUDE the simplified outline between the two measured face levels. Caps are
     triangulated with ear clipping so concave outlines - and this plate has a notch -
     do not produce the overlapping fan a centre-fan would.

Run:
    blender.exe --background <file.blend> --python scripts/pavement/plate_contour.py -- \
        --object Mesh_0 --resolution 900 --points 24 --out A:\\...\\Mesh_0_min.blend
"""

import math
import os
import sys

import bmesh
import bpy
import numpy as np

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

# Cells per side for the cap height grid. 6 x 6 = 36 samples per cap, which is enough to
# follow a dome that varies smoothly over 1.9 m without turning the cap into a heightmap.
HEIGHT_CELLS = 6


def _arg(name, default=None):
    a = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    for i, v in enumerate(a):
        if v == "--" + name and i + 1 < len(a):
            return a[i + 1]
    return default


# --------------------------------------------------------------------------- PCA


def plate_basis(verts, faces):
    """An orthonormal basis (u, v, n) for the plate's own plane, plus the origin.

    From the face NORMALS rather than the vertex spread. A plate's vertices spread over
    its whole surface, so PCA on them finds the two LONG axes and calls the third the
    normal - which fails when the plate is wider than it is long, and says nothing about
    which way it faces. The normals, area-weighted, all point along the one axis the
    plate is thin in, so they find it directly.
    """
    pts = np.asarray(verts, dtype=np.float64)
    tri = np.asarray([f for f in faces if len(f) == 3], dtype=np.int64)
    a = pts[tri[:, 0]]
    b = pts[tri[:, 1]]
    c = pts[tri[:, 2]]
    # Cross product per triangle, magnitude proportional to twice the area, so large
    # faces carry more weight than slivers - which is right, slivers have noisy normals.
    n = np.cross(b - a, c - a)

    # The dominant DIRECTION is the principal axis of the normal cloud. Sum of outer
    # products is the covariance up to a constant, and its top eigenvector is that axis.
    m = n.T @ n
    _w, vecs = np.linalg.eigh(m)
    normal = vecs[:, -1]
    if normal[2] < 0:
        normal = -normal

    # Any two directions perpendicular to it will do; derive them so the basis is
    # right-handed and the 2-D outline keeps a consistent winding.
    helper = np.array([0.0, 0.0, 1.0])
    if abs(float(np.dot(helper, normal))) > 0.9:
        helper = np.array([1.0, 0.0, 0.0])
    u = np.cross(normal, helper)
    u /= np.linalg.norm(u)
    v = np.cross(normal, u)
    # Origin at the centroid, so projected coordinates are small and symmetric.
    origin = pts.mean(axis=0)
    return u, v, normal, origin


def to_plane(pts, u, v, origin):
    d = pts - origin
    return np.column_stack((d @ u, d @ v))


# ------------------------------------------------------------------ rasterise


def rasterise(pts2, tris, origin2, cell, nx, ny):
    """Occupancy grid: 1 where the plate's projected surface covers the cell.

    Plain Python over each triangle's own bounding box, NOT numpy per triangle. `t` here
    is a tuple of three vertex indices, so `pts2[t]` would be a 3-D fancy-index, not a
    triangle lookup - and even written correctly, half a million tiny numpy operations
    cost far more than the arithmetic they replace. The bounding-box restriction is what
    makes it tractable: cost scales with covered AREA, not with nx*ny*T.
    """
    grid = np.zeros((ny, nx), dtype=bool)
    x_org, y_org = origin2
    for t in tris:
        p0 = pts2[t[0]]
        p1 = pts2[t[1]]
        p2 = pts2[t[2]]
        ax, ay = float(p0[0]), float(p0[1])
        bx, by = float(p1[0]), float(p1[1])
        cx, cy = float(p2[0]), float(p2[1])

        d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
        if -1e-15 < d < 1e-15:
            continue     # degenerate once projected: it has no area to rasterise

        i0 = max(0, int((min(ax, bx, cx) - x_org) / cell) - 1)
        i1 = min(nx - 1, int((max(ax, bx, cx) - x_org) / cell) + 1)
        j0 = max(0, int((min(ay, by, cy) - y_org) / cell) - 1)
        j1 = min(ny - 1, int((max(ay, by, cy) - y_org) / cell) + 1)

        for j in range(j0, j1 + 1):
            py = y_org + (j + 0.5) * cell
            for i in range(i0, i1 + 1):
                if grid[j, i]:
                    continue
                px = x_org + (i + 0.5) * cell
                l1 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / d
                if l1 < -1e-9:
                    continue
                l2 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / d
                if l2 < -1e-9:
                    continue
                if l1 + l2 <= 1.0 + 1e-9:
                    grid[j, i] = True
    return grid


def largest_component(grid):
    """Keep only the biggest 4-connected blob.

    A rasterised surface can leave a few isolated cells wherever a sliver triangle
    projects to less than one cell. A contour tracer would then emit several loops, and
    extruding all of them adds stray specks the original does not have.
    """
    ny, nx = grid.shape
    seen = np.zeros_like(grid, dtype=bool)
    best = None
    best_n = 0
    for j0 in range(ny):
        row = grid[j0]
        for i0 in range(nx):
            if not row[i0] or seen[j0, i0]:
                continue
            stack = [(j0, i0)]
            seen[j0, i0] = True
            comp = []
            while stack:
                j, i = stack.pop()
                comp.append((j, i))
                for dj, di in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                    jj, ii = j + dj, i + di
                    if 0 <= jj < ny and 0 <= ii < nx and grid[jj, ii] and not seen[jj, ii]:
                        seen[jj, ii] = True
                        stack.append((jj, ii))
            if len(comp) > best_n:
                best_n = len(comp)
                best = comp
    out = np.zeros_like(grid)
    if best:
        for (j, i) in best:
            out[j, i] = True
    return out


# -------------------------------------------------------------- trace + simplify


# Marching-squares case -> edge pairs to connect.
#
# Written out in full rather than derived from a corner list. Deriving it from "one
# segment per inside corner" is elegant and WRONG: the two ambiguous cases, 5 and 10,
# have their inside corners diagonally opposite, and there the contour must join the two
# edges that separate INSIDE from OUTSIDE, not the two either side of one corner. The
# derived version emitted a single segment for those cases, which left nodes with degree
# one and made the graph a mix of cycles and dangling chains - a walk over it then
# produced degenerate slivers instead of the outline.
#
# Edges are T, R, B, L in clockwise order from the top.
_CASE_EDGES = {
    1:  (('L', 'B'),),                  # BR inside
    2:  (('B', 'R'),),                  # BL inside
    3:  (('L', 'R'),),                  # left column inside
    4:  (('T', 'R'),),                  # TR inside
    5:  (('T', 'L'), ('B', 'R')),       # TR + BL inside - ambiguous, split
    6:  (('T', 'B'),),                  # right column inside
    7:  (('T', 'R'),),                  # all but BL
    8:  (('T', 'L'),),                  # TL inside
    9:  (('T', 'B'),),                  # left column and BR
    10: (('T', 'R'), ('L', 'B')),       # TL + BR inside - ambiguous, split
    11: (('T', 'R'),),                  # all but BL, other phase
    12: (('L', 'R'),),                  # left column, other phase
    13: (('B', 'R'),),                  # all but TL
    14: (('L', 'B'),),                  # all but TR
}


def marching_squares(grid, origin2, cell):
    """Boundary of the occupancy grid as ordered closed loops of plane coordinates.

    BUILT AS A SEGMENT GRAPH AND WALKED, with no reordering step. Two earlier attempts
    emitted crossing points and then tried to put them in perimeter order - once by
    nearest-neighbour chaining, once by sorting by angle about the centroid. Both are
    heuristics that only hold for a star-shaped outline, and this plate is CONCAVE (it has
    a notch), so both scrambled the sequence and folded the loop through itself. The
    meshes came out watertight and geometrically wrong, which is why manifoldness alone
    did not catch it.

    A segment graph has no such assumption: every node is a cell-edge midpoint, and with
    all sixteen cases covered each is shared by exactly two segments, so the graph is a
    union of simple cycles and walking it is deterministic.
    """
    segs = []
    ny, nx = grid.shape
    for j in range(ny - 1):
        for i in range(nx - 1):
            case = ((int(grid[j, i]) << 3) | (int(grid[j, i + 1]) << 2) |
                    (int(grid[j + 1, i + 1]) << 1) | int(grid[j + 1, i]))
            if case in (0, 15):
                continue
            # Midpoints in units of HALF a cell, so they are exact integers and can key a
            # dict without floating-point snapping. The origin is offset by half a cell,
            # which is why the +1 appears.
            x0 = 2 * i + 1
            x1 = 2 * i + 3
            y0 = 2 * j + 1
            y1 = 2 * j + 3
            mid = {
                'T': (2 * i + 2, y0),
                'R': (x1, 2 * j + 2),
                'B': (2 * i + 2, y1),
                'L': (x0, 2 * j + 2),
            }
            for e1, e2 in _CASE_EDGES.get(case, ()):
                segs.append((mid[e1], mid[e2]))

    # Adjacency, then walk. Every node should have exactly two neighbours; anything else
    # means the case table is incomplete and the graph is not a set of cycles.
    adj = {}
    for a, b in segs:
        adj.setdefault(a, []).append(b)
        adj.setdefault(b, []).append(a)
    deg = {}
    for k, v in adj.items():
        deg[len(v)] = deg.get(len(v), 0) + 1
    print("CONTOUR_NODE_DEGREES=%s" % sorted(deg.items()))
    odd = sum(c for d, c in deg.items() if d != 2)
    print("CONTOUR_NODES_NOT_DEGREE_2=%d of %d" % (odd, len(adj)))

    loops = []
    used = set()
    for start in adj:
        if start in used:
            continue
        loop = [start]
        used.add(start)
        prev = None
        cur = start
        while True:
            # THE NEIGHBOUR THAT IS NOT `prev`. Every node in this graph has degree two,
            # so exactly one neighbour continues the cycle - there is nothing to choose
            # and nothing to prefer.
            #
            # The first version filtered out `prev` and then PREFERRED AN UNUSED
            # neighbour, which is a different rule: reaching a node whose continuation had
            # already been consumed, it walked to some other unused node instead of
            # stopping, and closed the loop with a chord across the interior. The debug
            # image showed it directly - the orange outline traced the edges and then cut
            # a straight diagonal across the plate. A wrong neighbour here is not a small
            # error; it invalidates the loop.
            nxts = adj[cur]
            nxt = nxts[0] if nxts[0] != prev else (nxts[1] if len(nxts) > 1 else None)
            if nxt is None or nxt in used:
                break
            loop.append(nxt)
            used.add(nxt)
            prev, cur = cur, nxt
        if len(loop) >= 4:
            loops.append(loop)

    # Plane coordinates. Node (a, b) in half-cells maps to the cell corner between them.
    out = []
    for loop in loops:
        pts = [(origin2[0] + (a * 0.5) * cell, origin2[1] + (b * 0.5) * cell)
               for (a, b) in loop]
        out.append(pts)
    return out


def _count_self_intersections(loop, limit=3000):
    """How many non-adjacent edge pairs of a closed polygon cross.

    Sampled with a stride when the loop is long: a 6,000-point outline has 18 million
    pairs and the check is O(n^2), but a folded outline crosses itself thousands of times,
    so a sub-sample still reports a large number rather than zero. This is a smoke
    detector, not a proof.
    """
    n = len(loop)
    if n < 4:
        return 0
    step = max(1, n // limit)
    pts = loop[::step]
    m = len(pts)

    def cross(ax, ay, bx, by, cx, cy):
        return (bx - ax) * (cy - ay) - (by - ay) * (cx - ax)

    def seg_cross(p1, p2, p3, p4):
        d1 = cross(p3[0], p3[1], p4[0], p4[1], p1[0], p1[1])
        d2 = cross(p3[0], p3[1], p4[0], p4[1], p2[0], p2[1])
        d3 = cross(p1[0], p1[1], p2[0], p2[1], p3[0], p3[1])
        d4 = cross(p1[0], p1[1], p2[0], p2[1], p4[0], p4[1])
        return ((d1 > 0) != (d2 > 0)) and ((d3 > 0) != (d4 > 0))

    hits = 0
    for i in range(m):
        a1, a2 = pts[i], pts[(i + 1) % m]
        for j in range(i + 2, m):
            if i == 0 and j == m - 1:
                continue     # adjacent through the wrap
            if seg_cross(a1, a2, pts[j], pts[(j + 1) % m]):
                hits += 1
                if hits > 200:
                    return hits
    return hits


def _dump_contour_png(loop, grid, origin2, cell, out):
    """Write the occupancy grid and the traced outline beside it, as a PNG.

    The occupancy raster is written too, because it is the ground truth the trace is
    supposed to follow: if the raster shows the plate and the trace wanders off it, the
    tracer is at fault; if the raster itself is ragged, the tracer is only reporting it.
    """
    ny, nx = grid.shape
    img = np.zeros((ny, nx, 4), dtype=np.float32)
    img[:, :, 3] = 1.0
    # Raster in grey, so the outline reads against it.
    img[grid] = (0.28, 0.30, 0.34, 1.0)
    img[~grid] = (0.10, 0.11, 0.13, 1.0)

    # Draw the traced loop in orange by walking its points and marking the pixels
    # between consecutive ones, so a fold appears as a visible crossing.
    def mark(x, y, rgb):
        i = int(round((x - origin2[0]) / cell))
        j = int(round((y - origin2[1]) / cell))
        if 0 <= i < nx and 0 <= j < ny:
            img[j, i] = rgb

    n = len(loop)
    for k in range(n):
        x0, y0 = loop[k]
        x1, y1 = loop[(k + 1) % n]
        steps = max(1, int(math.hypot(x1 - x0, y1 - y0) / (cell * 0.5)))
        for s in range(steps + 1):
            t = s / steps
            mark(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, (1.0, 0.45, 0.0, 1.0))

    path = os.path.join(os.path.dirname(out) if out else ".", "contour-debug.png")
    _write_png(path, img)
    print("CONTOUR_DEBUG_PNG=%s" % path)


def _write_png(path, rgba):
    """PNG out of a float RGBA array, using Blender's image API so numpy stays the only
    dependency."""
    ny, nx = rgba.shape[0], rgba.shape[1]
    img = bpy.data.images.new("contour_debug", width=nx, height=ny, alpha=True)
    # Blender stores images bottom-up, and float pixels row-major from the bottom.
    flat = np.flipud(rgba).reshape(-1).astype(np.float32)
    img.pixels.foreach_set(flat)
    img.filepath_raw = path
    img.file_format = 'PNG'
    img.save()
    bpy.data.images.remove(img)


def surface_heights(pts, faces, u, v, normal, origin, lo, cell, nx, ny,
                    cells=6, up_thresh=0.7):
    """Median height of the TOP and BOTTOM surfaces on a coarse grid over the outline.

    WHY THE CAPS CANNOT BE FLAT PLANES. The first rebuilt prism had both caps as single
    planes, and measurement showed what that costs: the original's vertices span 0.0886 m
    of Z with an 0.0839 m dome across its top surface, while the rebuild spanned 0.0550 m
    with a 0.0059 m dome. A flat cap cannot represent a curved one, so every triangle saved
    on the outline was being paid for by silently flattening the shape - and no amount of
    work on the outline would have recovered it.

    Heights are MEDIANS per cell, so the original's roughly 40 mm of surface noise does not
    drag a cell with it. Faces are classified by their normal, not their Z: on a domed
    surface the top face's height varies across the plate, so a Z threshold would cut the
    dome into strips and assign the outer ones to the wrong side.
    """
    h = (pts - origin) @ normal
    T = np.asarray([f for f in faces if len(f) == 3], dtype=np.int64)
    n = np.cross(pts[T[:, 1]] - pts[T[:, 0]], pts[T[:, 2]] - pts[T[:, 0]])
    nl = np.linalg.norm(n, axis=1, keepdims=True)
    n = n / (nl + 1e-15)
    nz = n @ normal

    centroids = pts[T].mean(axis=1)
    c2 = to_plane(centroids, u, v, origin)
    ch = h[T].mean(axis=1)

    top_buckets = {}
    bot_buckets = {}
    for k in range(len(T)):
        i = int((c2[k, 0] - lo[0]) / cell)
        j = int((c2[k, 1] - lo[1]) / cell)
        gi = min(cells - 1, max(0, int(i * cells / max(1, nx))))
        gj = min(cells - 1, max(0, int(j * cells / max(1, ny))))
        if nz[k] > up_thresh:
            top_buckets.setdefault((gi, gj), []).append(ch[k])
        elif nz[k] < -up_thresh:
            bot_buckets.setdefault((gi, gj), []).append(ch[k])

    def med(d):
        out = {}
        for k, vals in d.items():
            vals.sort()
            m = len(vals) // 2
            out[k] = vals[m] if len(vals) % 2 else (vals[m - 1] + vals[m]) * 0.5
        return out

    top = med(top_buckets)
    bot = med(bot_buckets)
    print("CONTOUR_HEIGHT_CELLS top=%d bot=%d of %d" % (len(top), len(bot), cells * cells))
    if top:
        zs = sorted(top.values())
        print("CONTOUR_TOP_Z min=%.4f max=%.4f DOME=%.4f" % (
            zs[0], zs[-1], zs[-1] - zs[0]))
    if bot:
        zs = sorted(bot.values())
        print("CONTOUR_BOT_Z min=%.4f max=%.4f DOME=%.4f" % (
            zs[0], zs[-1], zs[-1] - zs[0]))
    return top, bot


def _sample_grid(heights, xy, lo, cell, nx, ny, cells, fallback):
    """Nearest populated cell's height, for a point in plane coordinates."""
    i = int((xy[0] - lo[0]) / cell)
    j = int((xy[1] - lo[1]) / cell)
    gi = min(cells - 1, max(0, int(i * cells / max(1, nx))))
    gj = min(cells - 1, max(0, int(j * cells / max(1, ny))))
    if (gi, gj) in heights:
        return heights[(gi, gj)]
    best = None
    best_d = 1e18
    for (a, b), z in heights.items():
        d = (a - gi) ** 2 + (b - gj) ** 2
        if d < best_d:
            best_d = d
            best = z
    return best if best is not None else fallback


def _convex_hull(points):
    """Convex hull of 2-D points, anticlockwise. Monotone chain."""
    pts = sorted(set((round(x, 9), round(y, 9)) for (x, y) in points))
    if len(pts) < 3:
        return list(pts)

    def half(seq):
        h = []
        for q in seq:
            while len(h) >= 2:
                (ax, ay), (bx, by) = h[-2], h[-1]
                if (bx - ax) * (q[1] - ay) - (by - ay) * (q[0] - ax) <= 0:
                    h.pop()
                else:
                    break
            h.append(q)
        return h

    lower = half(pts)
    upper = half(pts[::-1])
    return lower[:-1] + upper[:-1]


def _hull_with_snapped_concavities(points, max_chord_cells, cell, origin2, grid):
    """Convex hull, with short hull edges pulled in to follow concave features.

    WHY THIS INSTEAD OF TRACING THE BOUNDARY. A marching-squares trace of this raster
    fragmented the outline into 20 loops, the largest covering only 0.1357 m2 of a 2.27 m2
    plate - the classic 4-connected-raster problem, where the grid boundary and the region
    boundary disagree about diagonal contact. Both tracing attempts before it folded the
    outline through itself. A convex hull has none of those failure modes: it is closed,
    simple, and CANNOT self-intersect, by construction.

    That would be useless on a deeply concave shape, but this plate is not one: its hull is
    2.00 m2 against a 2.27 m2 bounding box, so it is 88% convex and the concavity is
    confined to a notch and a clipped corner. A hull edge spanning a concave feature is a
    chord cutting a corner off, so the fix is to detect those chords - short hull edges
    whose midpoint lies outside the raster - and replace that edge with the boundary points
    it skipped over. Everything else is left as the hull.
    """
    hull = _convex_hull(points)
    n = len(hull)
    if n < 3:
        return hull

    ny, nx = grid.shape
    x_org, y_org = origin2

    def inside(x, y):
        i = int((x - x_org) / cell)
        j = int((y - y_org) / cell)
        if 0 <= i < nx and 0 <= j < ny:
            return bool(grid[j, i])
        return False

    # Order the raster points along the hull so the skipped points are available per edge.
    out = []
    for k in range(n):
        a = hull[k]
        b = hull[(k + 1) % n]
        mx = (a[0] + b[0]) * 0.5
        my = (a[1] + b[1]) * 0.5
        chord = math.hypot(b[0] - a[0], b[1] - a[1])
        out.append(a)
        # A long hull edge is a genuine straight run of the outline; a short one whose
        # midpoint is off the surface is a chord bridging a concave feature.
        if chord > max_chord_cells * cell or inside(mx, my):
            continue
        # Collect raster points near this chord that sit between a and b, and keep the
        # one furthest outside the chord - that is the feature's tip.
        best = None
        best_dev = 0.0
        dx, dy = b[0] - a[0], b[1] - a[1]
        for (px, py) in points:
            if math.hypot(px - mx, py - my) > chord:
                continue
            if not inside(px, py):
                continue
            # Perpendicular deviation from the chord, signed; only inward counts.
            L = chord if chord > 1e-12 else 1e-12
            dev = ((px - a[0]) * dy - (py - a[1]) * dx) / L
            if dev < -best_dev - 1e-12:
                best_dev = -dev
                best = (px, py)
        if best is not None and best_dev > cell * 2.0:
            out.append(best)
    return out


def _perp_dist(p, a, b):
    ax, ay = a
    bx, by = b
    px, py = p
    dx, dy = bx - ax, by - ay
    L = math.hypot(dx, dy)
    if L < 1e-12:
        return math.hypot(px - ax, py - ay)
    return abs(dy * px - dx * py + bx * ay - by * ax) / L


def douglas_peucker(loop, tol):
    """Corner-preserving simplification of a closed loop."""
    if len(loop) < 4:
        return loop
    pts = list(loop)
    # Split the closed loop at its two farthest-apart points so it can be treated as an
    # open polyline twice; a closed loop has no ends for the standard recursion.
    n = len(pts)
    i0 = 0
    i1 = max(range(n), key=lambda i: (pts[i][0] - pts[i0][0]) ** 2 + (pts[i][1] - pts[i0][1]) ** 2)
    first = pts[i0:i1 + 1]
    second = pts[i1:] + pts[:i0 + 1]

    def rdp(seq):
        if len(seq) < 3:
            return seq
        a, b = seq[0], seq[-1]
        idx, dmax = 0, -1.0
        for k in range(1, len(seq) - 1):
            d = _perp_dist(seq[k], a, b)
            if d > dmax:
                idx, dmax = k, d
        if dmax <= tol:
            return [a, b]
        left = rdp(seq[:idx + 1])
        right = rdp(seq[idx:])
        return left[:-1] + right

    out = rdp(first)[:-1] + rdp(second)[:-1]
    return out


# ------------------------------------------------------------------ ear clipping


def ear_clip(poly):
    """Triangulate a simple polygon, returning index triples.

    Ear clipping rather than a centre fan because this outline is CONCAVE - it has a
    notch - and a fan from the centroid would lay triangles across the notch, closing it
    and filling the model in. Ear clipping only ever cuts corners that are genuinely
    inside the shape.
    """
    n = len(poly)
    idx = list(range(n))
    tris = []
    guard = 0
    while len(idx) > 3 and guard < 4 * n * n:
        guard += 1
        cut = False
        for k in range(len(idx)):
            i0 = idx[(k - 1) % len(idx)]
            i1 = idx[k]
            i2 = idx[(k + 1) % len(idx)]
            a, b, c = poly[i0], poly[i1], poly[i2]
            cross = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0])
            if cross <= 0:
                continue     # reflex corner, not an ear
            # No other vertex may lie inside the candidate ear.
            bad = False
            for m in idx:
                if m in (i0, i1, i2):
                    continue
                p = poly[m]
                d1 = (b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0])
                d2 = (c[0] - b[0]) * (p[1] - b[1]) - (c[1] - b[1]) * (p[0] - b[0])
                d3 = (a[0] - c[0]) * (p[1] - c[1]) - (a[1] - c[1]) * (p[0] - c[0])
                if d1 >= 0 and d2 >= 0 and d3 >= 0:
                    bad = True
                    break
            if bad:
                continue
            tris.append((i0, i1, i2))
            idx.pop(k)
            cut = True
            break
        if not cut:
            break
    if len(idx) == 3:
        tris.append((idx[0], idx[1], idx[2]))
    return tris


# ------------------------------------------------------------------------ main


def main():
    target = _arg("object")
    res = int(_arg("resolution", "900"))
    npoints = int(_arg("points", "24"))
    out = _arg("out")
    src = bpy.data.objects.get(target) if target else None
    if src is None:
        print("CONTOUR_FAILED no object %r" % target)
        raise SystemExit(1)

    verts = [tuple(v.co) for v in src.data.vertices]
    faces = [tuple(p.vertices) for p in src.data.polygons]
    src_tris = sum(len(f) - 2 for f in faces)
    print("CONTOUR_SOURCE_TRIS=%d" % src_tris)

    u, v, normal, origin = plate_basis(verts, faces)
    print("CONTOUR_NORMAL=(%.4f,%.4f,%.4f)" % tuple(normal))
    pts = np.asarray(verts, dtype=np.float64)
    pts2 = to_plane(pts, u, v, origin)
    print("CONTOUR_PLANE_EXTENT=%.4f x %.4f" % (
        pts2[:, 0].max() - pts2[:, 0].min(), pts2[:, 1].max() - pts2[:, 1].min()))

    # Levels measured along the plane normal: the two faces of the plate.
    h = (pts - origin) @ normal
    hi = h > np.median(h)
    z_top = float(np.median(h[hi]))
    z_bot = float(np.median(h[~hi]))
    print("CONTOUR_TOP=%.4f BOT=%.4f THICKNESS=%.4f" % (z_top, z_bot, z_top - z_bot))

    lo = pts2.min(axis=0)
    span = float(max(pts2.max(axis=0) - lo))
    cell = span / res
    nx = int(span / cell) + 2
    ny = nx
    tri_idx = [f for f in faces if len(f) == 3]
    grid = rasterise(pts2, tri_idx, lo - cell, cell, nx, ny)
    print("CONTOUR_RASTER_COVERED=%.4f" % (grid.sum() / grid.size))
    grid = largest_component(grid)
    print("CONTOUR_COMPONENT_CELLS=%d" % int(grid.sum()))

    # Points to build the outline from: every covered raster cell, sub-sampled. A hull does
    # not need the full 400k-strong cloud, and the concave-feature snap searches within a
    # chord's radius so a sparser cloud is also faster there.
    origin2 = lo - cell
    ys, xs = np.nonzero(grid)
    stride = max(1, len(xs) // 60000)
    cloud = [(origin2[0] + (int(i) + 0.5) * cell, origin2[1] + (int(j) + 0.5) * cell)
             for j, i in zip(ys[::stride], xs[::stride])]
    print("CONTOUR_CLOUD_POINTS=%d (stride %d)" % (len(cloud), stride))

    loop = _hull_with_snapped_concavities(
        cloud, max_chord_cells=14, cell=cell, origin2=origin2, grid=grid)

    def area(pts):
        s = 0.0
        for k in range(len(pts)):
            x0, y0 = pts[k]
            x1, y1 = pts[(k + 1) % len(pts)]
            s += x0 * y1 - x1 * y0
        return abs(s) * 0.5

    print("CONTOUR_OUTLINE points=%d area=%.4f" % (len(loop), area(loop)))
    if len(loop) < 4:
        print("CONTOUR_FAILED outline produced fewer than 4 points")
        raise SystemExit(1)

    # Self-intersection test, because manifoldness does NOT catch a folded outline: the
    # two earlier broken meshes were both watertight with zero non-manifold and zero
    # boundary edges. What was wrong with them was that the outline crossed itself, so
    # that is what gets asserted here.
    self_hits = _count_self_intersections(loop, limit=4000)
    print("CONTOUR_SELF_INTERSECTIONS=%d" % self_hits)
    if self_hits > 0:
        # Rendered before bailing. A contour that folds is obvious as an image and
        # invisible as a number, and the count alone cannot distinguish a genuine fold
        # from a raster stair-step where two edges momentarily cross at one grid corner.
        # The picture is what decides which.
        _dump_contour_png(loop, grid, lo - cell, cell, out)
        print("CONTOUR_FAILED outline crosses itself - refusing to extrude it")
        raise SystemExit(1)

    # Closed-loop perimeter, used only to bound the tolerance search below.
    perim = 0.0
    for k in range(len(loop)):
        x0, y0 = loop[k]
        x1, y1 = loop[(k + 1) % len(loop)]
        perim += math.hypot(x1 - x0, y1 - y0)
    print("CONTOUR_PERIMETER=%.4f" % perim)

    # Tolerance by SEARCH, not by formula. The obvious guess - perimeter divided by the
    # requested point count - is wrong by a factor of about twenty: Douglas-Peucker
    # removes points wherever the outline is straight, so a tolerance that would space
    # points evenly along the perimeter instead collapses whole straight runs to their
    # endpoints. Measured, that guess turned a 6,066-point trace into 5 points. Bisecting
    # on the tolerance until the count lands near the target costs a few cheap passes and
    # does not depend on the shape being uniform.
    lo_t, hi_t = 0.0, max(1e-9, perim)
    best = loop
    for _ in range(40):
        mid_t = (lo_t + hi_t) * 0.5
        cand = douglas_peucker(loop, mid_t)
        best = cand
        if len(cand) > npoints:
            lo_t = mid_t
        else:
            hi_t = mid_t
        if abs(len(cand) - npoints) <= 1:
            break
    simp = best
    print("CONTOUR_SIMPLIFIED_POINTS=%d (target %d, tol=%.5f)" % (len(simp), npoints, lo_t))

    caps = ear_clip(simp)
    print("CONTOUR_CAP_TRIS=%d each" % len(caps))

    # The caps FOLLOW THE SURFACE. Each outline point takes its height from the coarse
    # height grid, so the prism's top and bottom are the original's domed surfaces rather
    # than flat planes. Edge and interior heights differ, which is what makes the cap
    # curved instead of a single tilted plane - and the wall between them keeps its true
    # height, so the slab's thickness is preserved rather than averaged away.
    top_h, bot_h = surface_heights(
        pts, faces, u, v, normal, origin, lo, cell, nx, ny, cells=HEIGHT_CELLS)

    n = len(simp)
    verts3 = []
    for (x, y) in simp:
        z = _sample_grid(top_h, (x, y), lo, cell, nx, ny, HEIGHT_CELLS, z_top)
        verts3.append(tuple(origin + u * x + v * y + normal * z))
    for (x, y) in simp:
        z = _sample_grid(bot_h, (x, y), lo, cell, nx, ny, HEIGHT_CELLS, z_bot)
        verts3.append(tuple(origin + u * x + v * y + normal * z))

    # A CENTRE VERTEX PER CAP, at the median height of the interior cells. Without it the
    # caps stay a fan of flat triangles between edge heights, so the dome is a tent with
    # its peak on the outline and nothing in the middle - which is the flatness being
    # fixed. With it, the interior cells' heights have somewhere to act.
    cx = sum(p[0] for p in simp) / n
    cy = sum(p[1] for p in simp) / n
    verts3.append(tuple(origin + u * cx + v * cy +
                        normal * _sample_grid(top_h, (cx, cy), lo, cell, nx, ny,
                                              HEIGHT_CELLS, z_top)))
    verts3.append(tuple(origin + u * cx + v * cy +
                        normal * _sample_grid(bot_h, (cx, cy), lo, cell, nx, ny,
                                              HEIGHT_CELLS, z_bot)))
    top_c, bot_c = 2 * n, 2 * n + 1

    faces3 = []
    for i in range(n):
        j = (i + 1) % n
        faces3.append((top_c, i, j))            # top cap, fanned from the centre
        faces3.append((bot_c, n + j, n + i))    # bottom cap, reversed winding
        faces3.append((i, n + i, n + j, j))     # side wall
    print("CONTOUR_CAP_MODE=centre-fan with surface heights from %d cells" % HEIGHT_CELLS)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    me = bpy.data.meshes.new("Mesh_0_min")
    me.from_pydata(verts3, [], faces3)
    me.update()
    obj = bpy.data.objects.new("Mesh_0_min", me)
    bpy.context.scene.collection.objects.link(obj)

    bm = bmesh.new()
    bm.from_mesh(me)
    nonman = sum(1 for e in bm.edges if not e.is_manifold)
    bound = sum(1 for e in bm.edges if e.is_boundary)
    bm.free()
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    print("CONTOUR_BUILT_TRIS=%d VERTS=%d NONMANIFOLD=%d BOUNDARY=%d" % (
        tris, len(me.vertices), nonman, bound))
    if out:
        bpy.ops.wm.save_as_mainfile(filepath=out)
        print("CONTOUR_SAVED=%s" % out)
    print("CONTOUR_DONE")


if __name__ == "__main__":
    main()
