"""Faces of the cliff kit: deterministic noise, paths, and every piece grid.

Split out of cliff_kit.py so both files stay readable. Nothing here touches bpy; cliff_kit.py
turns these row grids into Blender objects and runs the seam self-check.
"""

import math

# ---------------------------------------------------------------------------
# Configuration
# ---------------------------------------------------------------------------
W = 8.0                          # module width along the face; SHARED period along u
STACK_PERIOD = 8.0               # SHARED period up the face; every height is a multiple
HEIGHTS = (8, 16, 32)
EDGE_BAND = 2.0                  # metres over which per-piece detail fades to the shared border
CORNER_R = 3.0                   # > max outward displacement, so inner corners cannot self-intersect
CAP_D = 4.0
TALUS_D, TALUS_H = 7.0, 3.0
SHARED_OCTAVES = ((4.0, 0.45), (2.0, 0.25), (1.0, 0.12), (0.5, 0.06))  # cells divide W and STACK_PERIOD

SEED = 4100


def set_seed(seed):
    global SEED
    SEED = seed


# ---------------------------------------------------------------------------
# Deterministic, optionally periodic value noise
# ---------------------------------------------------------------------------
def _hash01(ix, iy, seed):
    h = (ix * 374761393 + iy * 668265263 + seed * 1442695041) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFFFF) / 16777216.0


def _smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3.0 - 2.0 * t)


def _vnoise(x, y, px, py, seed):
    """Value noise in [-1, 1]; px/py are periods in lattice cells (0 = not periodic)."""
    x0, y0 = math.floor(x), math.floor(y)
    fx, fy = _smooth(x - x0), _smooth(y - y0)

    def h(i, j):
        return _hash01(i % px if px else i, j % py if py else j, seed)

    a = h(x0, y0) + (h(x0 + 1, y0) - h(x0, y0)) * fx
    b = h(x0, y0 + 1) + (h(x0 + 1, y0 + 1) - h(x0, y0 + 1)) * fx
    return (a + (b - a) * fy) * 2.0 - 1.0


def _fbm(u, v, octaves, seed, pu, pv):
    total = 0.0
    for k, (cell, amp) in enumerate(octaves):
        total += amp * _vnoise(u / cell, v / cell, round(pu / cell) if pu else 0,
                               round(pv / cell) if pv else 0, seed + k)
    return total


def _frac(x):
    return x - math.floor(x)


def shared(u, z):
    """Border displacement (m, + = toward air). Periodic in W along u and STACK_PERIOD in z."""
    tilt = _fbm(u, 0.0, ((4.0, 0.6), (2.0, 0.25)), SEED + 7, W, 0)
    zz = (z + tilt) / STACK_PERIOD
    # Strata: each band's lip leans out, then the next band steps back -> ledges that line up across pieces.
    strata = 0.35 * (_frac(3 * zz) ** 3 - 0.25) + 0.2 * (_frac(5 * zz) ** 3 - 0.25)
    return strata + _fbm(u, z, SHARED_OCTAVES, SEED + 11, W, STACK_PERIOD)


def interior(u, z, seed):
    return (1.0 * _vnoise(u / 3.0, z / 3.0, 0, 0, seed)
            + 0.6 * _vnoise(u / 1.2, z / 5.0, 0, 0, seed + 1)    # vertical jointing
            + 0.25 * _vnoise(u / 0.8, z / 0.8, 0, 0, seed + 2))


def weight(u, z, span, height, bottom=True):
    d = min(u, span - u, height - z, z if bottom else 1e9)
    return _smooth(d / EDGE_BAND)


# ---------------------------------------------------------------------------
# Face paths: at(s) -> (point xy, air normal xy)
# ---------------------------------------------------------------------------
def path_straight(span):
    return (lambda s: ((s - span * 0.5, 0.0), (0.0, -1.0))), span


def path_corner(sigma):
    """sigma +1: turns toward the rock (outer corner); -1: away from it (inner corner)."""
    a, r = W - CORNER_R, CORNER_R
    arc = math.pi * r * 0.5

    def at(s):
        if s <= a:
            return (-W + s, 0.0), (0.0, -1.0)
        if s >= a + arc:
            return (0.0, sigma * (r + s - a - arc)), (sigma, 0.0)
        th = -sigma * math.pi * 0.5 + sigma * (s - a) / r
        tx, ty = -sigma * math.sin(th), sigma * math.cos(th)
        return (-r + r * math.cos(th), sigma * r + r * math.sin(th)), (ty, -tx)

    return at, 2 * a + arc


def _count(length, step):
    return max(1, round(length / step))


def face_rows(path, span, height, step, disp):
    at, length = path
    nu, nz = _count(span, step), _count(height, step)
    rows = []
    for i in range(nu + 1):
        u = span * i / nu
        (px, py), (nx, ny) = at(u * length / span)
        col = []
        for j in range(nz + 1):
            z = height * j / nz
            d = disp(u, z)
            col.append((px + nx * d, py + ny * d, z))
        rows.append(col)
    return rows


# ---------------------------------------------------------------------------
# Pieces: name -> (role, span, height, build(step) -> rows)
# ---------------------------------------------------------------------------
def _face(role, span, height, seed):
    path = path_straight(span) if role in ("straight", "overhang") else path_corner(1 if role == "corner_out" else -1)

    def disp(u, z):
        if role != "overhang":
            return shared(u, z) + weight(u, z, span, height) * interior(u, z, seed)
        side = _smooth(min(u, span - u) / EDGE_BAND)
        undercut = -3.0 * (1.0 - _smooth((z - 6.0) / 4.0)) + 1.0 * max(0.0, 1.0 - abs(z - 11.5) / 1.5)
        return shared(u, z) + weight(u, z, span, height, bottom=False) * interior(u, z, seed) + side * undercut

    return lambda step: face_rows(path, span, height, step, disp)


def _overhang_08(seed):
    """The 16 m overhang recipe, undercut compressed into an 8 m face."""
    span = height = W
    path = path_straight(span)

    def disp(u, z):
        side = _smooth(min(u, span - u) / EDGE_BAND)
        undercut = -3.0 * (1.0 - _smooth((z - 3.0) / 2.0)) + max(0.0, 1.0 - abs(z - 6.0))
        return shared(u, z) + weight(u, z, span, height, bottom=False) * interior(u, z, seed) + side * undercut

    return lambda step: face_rows(path, span, height, step, disp)


def _cap_z(u, t, seed):
    lump = 0.25 * _fbm(u, t * CAP_D, ((2.0, 1.0), (1.0, 0.5)), seed, W, 0)
    return 0.45 * math.sin(math.pi * t) * (1 - 0.5 * t) - 0.5 * t * t + lump * math.sin(math.pi * t)


def _cap(seed):
    def build(step):
        nu, nv = _count(W, step), _count(CAP_D, step)
        rows = []
        for i in range(nu + 1):
            u = W * i / nu
            front = -shared(u, 0.0)
            col = []
            for j in range(nv + 1):
                t = j / nv
                col.append((u - W * 0.5, front * (1 - t) + t * CAP_D, _cap_z(u, t, seed)))
            rows.append(col)
        return rows
    return build


def _talus_z(u, t, seed):
    depth = TALUS_D + 1.0
    lump = _fbm(u, t * depth, ((2.0, 0.45), (1.0, 0.25), (0.5, 0.12)), seed, W, 0)
    return TALUS_H * t ** 1.8 - 0.4 * (1 - t) + lump * math.sin(math.pi * t)


def _talus(seed):
    def build(step):
        depth = TALUS_D + 1.0  # starts 1 m behind the face line so it tucks under the face foot
        nu, nv = _count(W, step), _count(depth, step)
        rows = []
        for i in range(nu + 1):
            u = W * i / nu
            col = []
            for j in range(nv + 1):
                t = j / nv  # 0 at the outer toe, 1 behind the face
                col.append((u - W * 0.5, -TALUS_D + t * depth, _talus_z(u, t, seed)))
            rows.append(col)
        return rows
    return build


def _polyline(points):
    """Arclength sampler: fraction of the whole polyline -> (x, y)."""
    segs, total = [], 0.0
    for a, b in zip(points, points[1:]):
        d = math.hypot(b[0] - a[0], b[1] - a[1])
        segs.append((a, b, d))
        total += d

    def at(f):
        s = min(max(f, 0.0), 1.0) * total
        for idx, (a, b, d) in enumerate(segs):
            if s <= d or idx == len(segs) - 1:
                k = 0.0 if d == 0 else s / d
                return (a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k)
            s -= d
        return points[-1]

    return at


_CAP_BACK = {1: ((-W, CAP_D), (-W * 0.5, CAP_D), (-W * 0.5, W)),
             -1: ((-W, CAP_D), (W * 0.5, CAP_D), (W * 0.5, -W))}
_TALUS_BACK = {1: ((-W, 1.0), (-1.0, 1.0), (-1.0, W)),
               -1: ((-W, 1.0), (1.0, 1.0), (1.0, -W))}
_TALUS_TOE = {1: ((-W, -TALUS_D), (TALUS_D, -TALUS_D), (TALUS_D, W)),
              -1: ((-W, -TALUS_D), (-TALUS_D, -TALUS_D), (-TALUS_D, -W))}


def _cap_corner(sigma, seed):
    """Cap bent around a corner: front row on the corner top edge, back row on the 4 m L."""
    back = _polyline(_CAP_BACK[sigma])

    def build(step):
        at, length = path_corner(sigma)
        span = 2 * W
        nu, nv = _count(span, step), _count(CAP_D, step)
        rows = []
        for i in range(nu + 1):
            u = span * i / nu
            (px, py), (nx, ny) = at(u * length / span)
            d = shared(u, 0.0)
            fx, fy = px + nx * d, py + ny * d
            bx, by = back(i / nu)
            col = []
            for j in range(nv + 1):
                t = j / nv
                col.append((fx + (bx - fx) * t, fy + (by - fy) * t, _cap_z(u, t, seed)))
            rows.append(col)
        return rows
    return build


def _talus_corner(sigma, seed):
    """Talus wrapped around a corner: toe polyline out, back polyline 1 m inside the face."""
    back, toe = _polyline(_TALUS_BACK[sigma]), _polyline(_TALUS_TOE[sigma])

    def build(step):
        span, depth = 2 * W, TALUS_D + 1.0
        nu, nv = _count(span, step), _count(depth, step)
        rows = []
        for i in range(nu + 1):
            u = span * i / nu
            tx, ty = toe(i / nu)
            bx, by = back(i / nu)
            col = []
            for j in range(nv + 1):
                t = j / nv
                col.append((tx + (bx - tx) * t, ty + (by - ty) * t, _talus_z(u, t, seed)))
            rows.append(col)
        return rows
    return build


def _end(seed, free_left):
    """8 m straight tapering to ~1 m at the free end; the other side keeps the shared profile."""
    span, height = W, 16.0
    path = path_straight(span)

    def build(step):
        at, length = path
        nu, nz = _count(span, step), _count(height, step)
        rows = []
        for i in range(nu + 1):
            u = span * i / nu
            f = u / span if not free_left else 1.0 - u / span
            ht = 1.0 + 15.0 * _smooth(f)
            (px, py), (nx, ny) = at(u * length / span)
            col = []
            for j in range(nz + 1):
                z = ht * j / nz
                d = shared(u, z) + weight(u, z, span, ht) * interior(u, z, seed)
                col.append((px + nx * d, py + ny * d, z))
            rows.append(col)
        return rows
    return build


def piece_table():
    table = []
    roles = (("Straight", "straight"), ("CornerOut", "corner_out"), ("CornerIn", "corner_in"))
    for r, (label, role) in enumerate(roles):
        span = W if role == "straight" else 2 * W
        for h, height in enumerate(HEIGHTS):
            seed = SEED + 100 * r + h
            table.append(("SM_Cliff_%s_%02d" % (label, height), role, span, height, _face(role, span, height, seed)))
    table.append(("SM_Cliff_Overhang_16", "overhang", 16.0, 16, _face("overhang", 16.0, 16, SEED + 400)))
    table.append(("SM_Cliff_Cap_08", "cap", W, 0, _cap(SEED + 500)))
    table.append(("SM_Cliff_Talus_08", "talus", W, 0, _talus(SEED + 600)))
    for h, height in enumerate(HEIGHTS):
        table.append(("SM_Cliff_StraightB_%02d" % height, "straight", W, height,
                      _face("straight", W, height, SEED + 700 + h)))
    table.append(("SM_Cliff_Overhang_08", "overhang", W, 8, _overhang_08(SEED + 703)))
    table.append(("SM_Cliff_CapCornerOut_08", "cap_corner_out", 2 * W, 0, _cap_corner(1, SEED + 500)))
    table.append(("SM_Cliff_CapCornerIn_08", "cap_corner_in", 2 * W, 0, _cap_corner(-1, SEED + 500)))
    table.append(("SM_Cliff_TalusCornerOut_08", "talus_corner_out", 2 * W, 0, _talus_corner(1, SEED + 600)))
    table.append(("SM_Cliff_TalusCornerIn_08", "talus_corner_in", 2 * W, 0, _talus_corner(-1, SEED + 600)))
    table.append(("SM_Cliff_EndL_16", "cliff_end", W, 16, _end(SEED + 708, True)))
    table.append(("SM_Cliff_EndR_16", "cliff_end", W, 16, _end(SEED + 709, False)))
    return table
