"""Faceted foreshore rock builders shared by rock_kit_foreshore.py.

Pure tuples, no bpy: every builder returns (verts, faces) in metres, Z up,
centred on the XY bounding box by ``ok``. The pieces keep the INTERFACE.md
contract; this module only holds the geometry so both files stay under 500
lines. Everything is deterministic from the seed passed to the factory.
"""

import math
import random

ARCH_OCT = ((3.0, 0.55), (1.5, 0.30), (0.7, 0.15))


# --- Deterministic value noise (same scheme as cliff_kit.py) ---
def _hash01(ix, iy, seed):
    h = (ix * 374761393 + iy * 668265263 + seed * 1442695041) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    h ^= h >> 16
    return (h & 0xFFFFFF) / 16777216.0


def _smooth(t):
    t = min(1.0, max(0.0, t))
    return t * t * (3.0 - 2.0 * t)


def _vnoise(x, y, px, py, seed):
    """Value noise in [-1, 1]; px/py are periods in lattice cells (0 = none)."""
    x0, y0 = math.floor(x), math.floor(y)
    fx, fy = _smooth(x - x0), _smooth(y - y0)

    def h(i, j):
        return _hash01(i % px if px else i, j % py if py else j, seed)

    a = h(x0, y0) + (h(x0 + 1, y0) - h(x0, y0)) * fx
    b = h(x0, y0 + 1) + (h(x0 + 1, y0 + 1) - h(x0, y0 + 1)) * fx
    return (a + (b - a) * fy) * 2.0 - 1.0


def fbm(u, v, octaves, seed, pu=0, pv=0):
    total = 0.0
    for k, (cell, amp) in enumerate(octaves):
        total += amp * _vnoise(u / cell, v / cell,
                               round(pu / cell) if pu else 0,
                               round(pv / cell) if pv else 0, seed + k)
    return total


def _frac(x):
    return x - math.floor(x)


def _center_xy(verts):
    xs = [v[0] for v in verts]
    ys = [v[1] for v in verts]
    cx, cy = (min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5
    if abs(cx) < 1e-12 and abs(cy) < 1e-12:
        return verts
    return [(x - cx, y - cy, z) for x, y, z in verts]


def ok(verts, faces, smooth=False):
    return _center_xy(verts), faces, smooth


def _outline(segs, seed):
    """Per-segment radius factor: 3 noise frequencies plus 3-6 sharp inlets."""
    rng = random.Random(seed + 40)
    notches = [(rng.uniform(0.0, math.tau), rng.uniform(0.10, 0.20),
                rng.uniform(0.14, 0.30)) for _ in range(rng.randint(3, 6))]
    out = []
    for j in range(segs):
        a = math.tau * j / segs
        c, s = math.cos(a), math.sin(a)
        f = 1.0
        f += 0.14 * _vnoise(c * 1.3, s * 1.3, 0, 0, seed + 1)
        f += 0.07 * _vnoise(c * 3.4, s * 3.4, 0, 0, seed + 2)
        f += 0.04 * _vnoise(c * 6.3, s * 6.3, 0, 0, seed + 3)
        for na, depth, width in notches:
            d = abs((a - na + math.pi) % math.tau - math.pi)
            if d < width:
                f -= depth * (1.0 - d / width) ** 1.4
        out.append(f)
    return out


# --- Platform / pool top: tilted terraces, jagged rim, steep broken pools ---
def _pool_cut(dx, dy, pr, seed):
    d = math.hypot(dx, dy)
    if d > pr * 1.3:
        return 0.0
    a = math.atan2(dy, dx)
    c, s = math.cos(a), math.sin(a)
    rim = pr * (1.0 + 0.13 * _vnoise(c * 2.2, s * 2.2, 0, 0, seed)
                + 0.06 * _vnoise(c * 4.7, s * 4.7, 0, 0, seed + 1))
    return _smooth((rim - d) / 0.30)


def _platform_top(rx, ry, top, pools, seed):
    rng = random.Random(seed + 3)
    tilt = math.tan(math.radians(rng.uniform(3.0, 8.0)))
    ang = rng.uniform(0.0, math.tau)
    ca, sa = math.cos(ang), math.sin(ang)
    step = rng.uniform(0.16, 0.24)

    def fn(x, y):
        base = top + tilt * (x * ca + y * sa)
        z = step * math.floor(base / step)
        z += 0.07 * _vnoise(x * 1.4, y * 1.4, 0, 0, seed + 4)
        z += 0.04 * _vnoise(x * 3.7, y * 3.7, 0, 0, seed + 5)
        t = math.hypot(x / rx, y / ry)
        if t > 0.84:
            z -= 0.07 * (1 + int((t - 0.84) / 0.055))
        for px, py, pr, depth in pools:
            cut = _pool_cut(x - px, y - py, pr, seed + int(px * 7 + py * 13))
            if cut > 0.0:
                z -= depth * cut + 0.05 * cut * _vnoise(x * 2.3, y * 2.3, 0, 0, seed + 6)
        return z
    return fn


def _disc(rings, segs, rx, ry, top_fn, zbottom, seed):
    """Jagged radial heightfield with a three-ledge stepped skirt and bottom fan."""
    outline = _outline(segs, seed)
    verts = [(0.0, 0.0, top_fn(0.0, 0.0))]
    rings_idx = []
    for i in range(1, rings + 1):
        t = i / rings
        ring = []
        for j in range(segs):
            a = math.tau * j / segs
            f = 1.0 + (outline[j] - 1.0) * t * t
            x, y = rx * t * f * math.cos(a), ry * t * f * math.sin(a)
            ring.append(len(verts))
            verts.append((x, y, top_fn(x, y)))
        rings_idx.append(ring)

    faces = []
    first = rings_idx[0]
    for j in range(segs):
        faces.append((0, first[j], first[(j + 1) % segs]))
    for i in range(rings - 1):
        a, b = rings_idx[i], rings_idx[i + 1]
        for j in range(segs):
            nj = (j + 1) % segs
            faces.append((a[j], b[j], b[nj], a[nj]))

    top_ring = rings_idx[-1]
    ztop = sum(verts[vi][2] for vi in top_ring) / segs
    out = max(0.20, min(0.50, 0.06 * max(rx, ry)))
    # (height fraction, cumulative outward steps): 3 shelves, sloped drops.
    seq = ((0.18, 0.6), (0.21, 1.6), (0.50, 1.9), (0.53, 2.9),
           (0.80, 3.2), (0.83, 4.2), (1.00, 4.5))
    prev = top_ring
    for k, (f, o) in enumerate(seq):
        ring = []
        for j in range(segs):
            a = math.tau * j / segs
            c, s = math.cos(a), math.sin(a)
            wob = 0.05 * _vnoise(c * 2.7, s * 2.7 + k * 0.9, 0, 0, seed + 8 + k)
            rad = (1.0 + o * out / max(rx, ry)) * (1.0 + (outline[j] - 1.0) * 0.9 + wob)
            z = ztop + (zbottom - ztop) * f
            z += 0.05 * _vnoise(c * 3.1, s * 3.1 + k * 1.3, 0, 0, seed + 20 + k)
            ring.append(len(verts))
            verts.append((rx * rad * c, ry * rad * s, z))
        for j in range(segs):
            nj = (j + 1) % segs
            faces.append((prev[j], ring[j], ring[nj], prev[nj]))
        prev = ring

    bc = len(verts)
    verts.append((0.0, 0.0, zbottom))
    for j in range(segs):
        faces.append((bc, prev[(j + 1) % segs], prev[j]))
    return verts, faces


def platform(rx, ry, top, pools, table):
    def factory(seed):
        fn = _platform_top(rx, ry, top, pools, seed)

        def build(lod):
            rings, segs = table[lod]
            return ok(*_disc(rings, segs, rx, ry, fn, -1.0, seed))
        return build
    return factory


# --- Grid heightfield (reef, shelf) with a jagged plan edge and stepped skirt ---
GRID_SKIRT = {
    "LOD0": ((0.20, 0.6), (0.23, 1.6), (0.55, 1.9), (0.58, 2.9), (1.0, 3.2)),
    "LOD1": ((0.30, 1.0), (0.60, 2.0), (1.0, 2.4)),
    "LOD2": ((0.50, 1.4), (1.0, 2.0)),
    "Collider": ((1.0, 0.6),),
}


def _edge_noise(u, v, period, seed):
    if period:
        n = (0.6 * _vnoise(u, float(v), period, 0, seed)
             + 0.3 * _vnoise(u * 2.0, float(v), period * 2, 0, seed + 1)
             + 0.1 * _vnoise(u * 4.0, float(v), period * 4, 0, seed + 2))
    else:
        n = (0.6 * _vnoise(u / 1.2, float(v), 0, 0, seed)
             + 0.3 * _vnoise(u / 0.6, float(v), 0, 0, seed + 1)
             + 0.1 * _vnoise(u / 0.3, float(v), 0, 0, seed + 2))
    nfac = 3 + seed % 4                       # 3-6 sharp inlets
    dip = math.cos(nfac * math.pi * u / 4.0 + seed * 0.7) - 0.72
    if dip > 0.0:
        n -= 1.2 * dip
    return n


def _grid(nx, ny, xmin, xmax, ymin, ymax, hfn, zbottom, seed=0,
          yjag=0.0, xjag=0.0, period=0, skirt=(), out=0.25, seam=False):
    verts = []
    for iy in range(ny + 1):
        y = ymin + (ymax - ymin) * iy / ny
        for ix in range(nx + 1):
            x = xmin + (xmax - xmin) * ix / nx
            yy, xx = y, x
            if yjag and iy in (0, ny):
                yy += yjag * _edge_noise(x, iy, period, seed + 30) * (-1.0 if iy == 0 else 1.0)
            if xjag and ix in (0, nx):
                xx += xjag * _edge_noise(y, ix, 0, seed + 34) * (-1.0 if ix == 0 else 1.0)
            verts.append((xx, yy, hfn(xx, yy)))
    faces = []
    for iy in range(ny):
        for ix in range(nx):
            a = iy * (nx + 1) + ix
            faces.append((a, a + 1, a + nx + 2, a + nx + 1))

    perim = list(range(nx + 1))
    perim += [iy * (nx + 1) + nx for iy in range(1, ny + 1)]
    perim += [ny * (nx + 1) + ix for ix in range(nx - 1, -1, -1)]
    perim += [iy * (nx + 1) for iy in range(ny - 1, 0, -1)]

    nrm = []
    for i, vi in enumerate(perim):
        p = verts[vi]
        q = verts[perim[i - 1]]
        r = verts[perim[(i + 1) % len(perim)]]
        d1 = (p[0] - q[0], p[1] - q[1])
        d2 = (r[0] - p[0], r[1] - p[1])
        l1 = math.hypot(*d1) or 1.0
        l2 = math.hypot(*d2) or 1.0
        ox = d1[1] / l1 + d2[1] / l2
        oy = -d1[0] / l1 - d2[0] / l2
        ln = math.hypot(ox, oy) or 1.0
        nrm.append((ox / ln, oy / ln))

    prev = perim
    for k, (f, o) in enumerate(skirt):
        ring = []
        for j, vi in enumerate(perim):
            x, y, ztop = verts[vi]
            nx, ny_ = nrm[j]
            if seam and (abs(x - xmin) < 1e-9 or abs(x - xmax) < 1e-9):
                nx = ny_ = 0.0
            off = out * (o + 0.30 * _vnoise(x * 3.1, y * 3.1 + k, 0, 0, seed + 35 + k))
            z = ztop + (zbottom - ztop) * f
            zj = _vnoise(x, y * 2.7 + k, period, 0, seed + 40 + k) if period \
                else _vnoise(x * 2.7, y * 2.7 + k, 0, 0, seed + 40 + k)
            z += 0.05 * zj
            ring.append(len(verts))
            verts.append((x + nx * off, y + ny_ * off, z))
        for j in range(len(perim)):
            nj = (j + 1) % len(perim)
            faces.append((prev[j], ring[j], ring[nj], prev[nj]))
        prev = ring

    bc = len(verts)
    verts.append(((xmin + xmax) * 0.5, (ymin + ymax) * 0.5, zbottom))
    for j in range(len(perim)):
        faces.append((bc, prev[(j + 1) % len(perim)], prev[j]))
    return verts, faces


def _reef_height(seed):
    rng = random.Random(seed + 7)
    ridges = [(-1.25 + 1.25 * k + rng.uniform(-0.15, 0.15),
               rng.uniform(0.45, 1.15), rng.uniform(0.35, 0.65)) for k in range(3)]
    step = rng.uniform(0.16, 0.24)
    tilt = math.tan(math.radians(rng.uniform(3.0, 8.0)))

    def fn(x, y):
        env = _smooth(1.0 - (abs(y) / 2.25) ** 2)
        h = 0.20
        for y0, hh, w in ridges:
            yc = y - y0 - 0.35 * _vnoise(x / 2.0, 0.0, 4, 0, seed + 2)
            h += hh * math.exp(-(yc / w) ** 2) * \
                (0.65 + 0.35 * _vnoise(x / 4.0, y / 2.0, 2, 0, seed + 3))
        h += 0.30 * _vnoise(x / 2.0, y / 2.0, 4, 0, seed + 4)
        h += 0.12 * _vnoise(x, y, 8, 0, seed + 5)          # cell 1.0 m, period 8 m
        raw = h + tilt * y
        z = step * math.floor(raw / step) + 0.07 * _vnoise(x / 0.5, y / 0.5, 16, 0, seed + 6)
        return 0.10 + env * (z - 0.10) + (1.0 - env) * 0.02
    return fn


def reef(table):
    def factory(seed):
        fn = _reef_height(seed)

        def build(lod):
            nx, ny = table[lod]
            return ok(*_grid(nx, ny, -4.0, 4.0, -2.0, 2.0, fn, -1.0,
                             seed=seed, yjag=0.35, period=8,
                             skirt=GRID_SKIRT[lod], out=0.25, seam=True))
        return build
    return factory


def _shelf_height(seed):
    rng = random.Random(seed + 9)
    step = rng.uniform(0.16, 0.24)
    tilt = math.tan(math.radians(rng.uniform(3.0, 8.0)))

    def fn(x, y):
        shift = 0.45 * _vnoise(x / 1.7, 0.0, 0, 0, seed + 10) \
            + 0.25 * _vnoise(x / 0.7, 0.0, 0, 0, seed + 11)
        raw = -0.9 + 2.3 * (y + 3.0 + shift) / 6.0 + tilt * x * 0.35
        z = step * math.floor(raw / step)
        z += 0.10 * _vnoise(x / 1.5, y / 1.5, 0, 0, seed + 12)
        z += 0.05 * _vnoise(x / 0.6, y / 0.6, 0, 0, seed + 13)
        edge = _smooth((y + 2.8) / 0.55)
        return -1.0 + (z + 1.0) * (0.25 + 0.75 * edge)
    return fn


def shelf(table):
    def factory(seed):
        fn = _shelf_height(seed)

        def build(lod):
            nx, ny = table[lod]
            return ok(*_grid(nx, ny, -4.0, 4.0, -3.0, 3.0, fn, -1.0,
                             seed=seed, yjag=0.45, xjag=0.55,
                             skirt=GRID_SKIRT[lod], out=0.30))
        return build
    return factory


# --- Sea stack: faceted footprint, irregular ledges, joint cracks, broken top ---
def _stack_ledge(z, a, seed):
    per = 0.9 + 1.5 * (0.5 + 0.5 * _vnoise(0.0, z * 0.55, 0, 0, seed + 20))
    depth = 0.5 * (0.5 + 0.5 * _vnoise(math.cos(a) * 2.2, math.sin(a) * 2.2, 0, 0, seed + 21))
    s = _frac(z / per + 0.15 * _vnoise(math.cos(a) * 1.4, math.sin(a) * 1.4, 0, 0, seed + 22))
    return depth if s < 0.30 else 0.0


def _polygon(a, n, phase):
    """0 at facet centres, 1 at the corners of an n-sided footprint."""
    sec = math.tau / n
    d = abs((a - phase) % sec - sec * 0.5)
    lo = math.cos(sec * 0.5)
    return (lo / math.cos(d) - lo) / (1.0 - lo)


def _stack(segs, rings, height, radius, lean, seed):
    rng = random.Random(seed + 13)
    nfac = rng.randint(5, 8)
    phase = rng.uniform(0.0, math.tau)
    cracks = {}
    for _ in range(rng.randint(2, 4)):
        j0 = int(round(rng.uniform(0.0, segs))) % segs
        depth = rng.uniform(0.14, 0.22) * radius
        for dj, w in ((0, 1.0), (1, 0.45), (-1, 0.45)):
            j = (j0 + dj) % segs
            cracks[j] = max(cracks.get(j, 0.0), depth * w)

    verts = []
    rings_idx = []
    for k in range(rings):
        t = k / (rings - 1)
        z = -1.0 + (height + 1.0) * t
        drift = 1.0 + 0.10 * _vnoise(0.0, z * 0.35, 0, 0, seed + 14)
        notch = 1.0 - 0.22 * _smooth((z - 0.15) / 0.35) * _smooth((1.9 - z) / 0.35)
        ring = []
        for j in range(segs):
            a = math.tau * j / segs
            c, s = math.cos(a), math.sin(a)
            f = 0.82 + 0.18 * _polygon(a, nfac, phase + 0.25 * z)
            f += 0.10 * _vnoise(c * 2.1, s * 2.1 + z * 0.3, 0, 0, seed + 15)
            f += 0.05 * _vnoise(c * 4.7, s * 4.7 + z * 0.6, 0, 0, seed + 16)
            prof = (1.0 - 0.14 * t) * notch * drift
            r = radius * prof * f * (1.0 + 0.07 * (_frac(z / 1.9) - 0.5))
            r += _stack_ledge(z, a, seed) - cracks.get(j, 0.0)
            zz = z + 0.05 * _vnoise(c * 3.3, s * 3.3 + k, 0, 0, seed + 17)
            if k == rings - 1:
                zz += 0.45 * _vnoise(c * 2.0, s * 2.0, 0, 0, seed + 18)
            ring.append(len(verts))
            verts.append((r * c + lean * z, r * s, zz))
        rings_idx.append(ring)

    faces = []
    for k in range(rings - 1):
        a, b = rings_idx[k], rings_idx[k + 1]
        for j in range(segs):
            nj = (j + 1) % segs
            faces.append((a[j], a[nj], b[nj], b[j]))
    top = rings_idx[-1]
    cx = lean * height
    inner = []
    for j in range(segs):
        a = math.tau * j / segs
        c, s = math.cos(a), math.sin(a)
        x, y, _ = verts[top[j]]
        scale = 0.42 * (1.0 + 0.12 * _vnoise(c * 2.6, s * 2.6, 0, 0, seed + 19))
        zz = height + 0.35 + 0.20 * _vnoise(c * 2.2, s * 2.2, 0, 0, seed + 19)
        inner.append(len(verts))
        verts.append((cx + (x - cx) * scale, y * scale, zz))
    for j in range(segs):
        nj = (j + 1) % segs
        faces.append((top[j], top[nj], inner[nj], inner[j]))
    c = len(verts)
    verts.append((cx + 0.25 * _vnoise(0.0, 1.0, 0, 0, seed + 19),
                  0.25 * _vnoise(2.0, 1.0, 0, 0, seed + 19), height + 0.75))
    for j in range(segs):
        faces.append((c, inner[j], inner[(j + 1) % segs]))
    return verts, faces


def stack_factory(height, radius, lean, table):
    def factory(seed):
        def build(lod):
            segs, rings = table[lod]
            return ok(*_stack(segs, rings, height, radius, lean, seed))
        return build
    return factory


# --- Sea arch: blocky rounded-rect bridge, flared legs, flattish strata deck ---
def _arch(nseg, nring, seed):
    verts = []
    rows = []
    for i in range(nseg + 1):
        t = i / nseg
        th = math.pi * (1.0 - t)
        px, pz = 7.0 * math.cos(th), -1.0 + 8.5 * math.sin(th)
        tx, tz = 7.0 * math.sin(th), -8.5 * math.cos(th)
        ln = math.hypot(tx, tz)
        ux, uz = tz / ln, -tx / ln          # U = Y x T
        end = min(t, 1.0 - t)
        flare = 1.0 + 0.50 * max(0.0, (0.18 - end) / 0.18) ** 1.2
        w, h = 2.0 * flare, 1.5 * (1.0 + 0.20 * (flare - 1.0) / 0.50)
        crown = _smooth((0.25 - abs(t - 0.5)) / 0.18)
        row = []
        for j in range(nring):
            a = math.tau * j / nring
            c, s = math.cos(a), math.sin(a)
            cy = math.copysign(abs(s) ** 0.14, s)
            cu = math.copysign(abs(c) ** 0.14, c)
            band = _smooth((-cu - 0.35) / 0.65) * crown
            f = 1.0 + (1.0 - 0.7 * band) * (
                0.58 * fbm(cy * 1.7 + pz * 0.4, cu * 1.7 + px * 0.4, ARCH_OCT, seed)
                + 0.09 * _vnoise(cy * 3.1 + pz * 0.9, cu * 3.1 + px * 0.9, 0, 0, seed + 62))
            oy, ox = w * cy * f, h * cu * f
            z = pz + uz * ox
            z += 0.16 * (_frac((px + oy + pz) / 0.9) - 0.5) * band
            row.append(len(verts))
            verts.append((px + ux * ox, oy, z))
        rows.append(row)

    faces = []
    for i in range(nseg):
        a, b = rows[i], rows[i + 1]
        for j in range(nring):
            nj = (j + 1) % nring
            faces.append((a[j], a[nj], b[nj], b[j]))
    first, last = rows[0], rows[-1]
    c0 = len(verts)
    verts.append((-7.0, 0.0, -1.0))
    for j in range(nring):
        faces.append((c0, first[(j + 1) % nring], first[j]))
    c1 = len(verts)
    verts.append((7.0, 0.0, -1.0))
    for j in range(nring):
        faces.append((c1, last[j], last[(j + 1) % nring]))
    return verts, faces


def arch_factory(table):
    def factory(seed):
        def build(lod):
            nseg, nring = table[lod]
            return ok(*_arch(nseg, nring, seed))
        return build
    return factory
