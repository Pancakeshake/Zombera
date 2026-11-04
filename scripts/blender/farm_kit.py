"""
Procedural farm kit for the farming / cooking loop - headless Blender.

Everything is generated from a fixed seed in metres, resting on Z=0 with the
origin at the ground centre of the footprint. No image textures: named materials
with plain base colours so Unity can own the final look. Low poly, lightly worn
by deterministic vertex jitter.

Assets: three growth stages each of potato / carrot / corn / tomato, a planted
mound, a tilled 3x3 m plot, a rain barrel, a corrugated rain tank, an open-frame
petrol generator and unlit/lit campfires. Plant meshes are sized for a 3x3 m plot
drawn 9 times, so each footprint is clamped to 0.88 m.

Run:
  blender --background --python scripts/blender/farm_kit.py -- --out <kit dir>

Outputs:
  <kit>/fbx/<Asset>.fbx
  <kit>/kit-report.json          (rewritten after every asset)
"""

import bpy
import json
import math
import os
import random
import sys
import zlib

SEED = 20260412
TAU = math.pi * 2.0

# name: (base colour, roughness, metallic, emission strength)
# Colours are authored as linear scene values; the preview renders them with the
# Standard view transform so what is in the report is what the sheet shows.
PALETTE = {
    "Soil":              ((0.115, 0.075, 0.045), 1.00, 0.00, 0.0),
    "Leaf_Green":        ((0.075, 0.160, 0.045), 0.85, 0.00, 0.0),
    "Leaf_Green_Dark":   ((0.045, 0.100, 0.032), 0.88, 0.00, 0.0),
    "Leaf_Green_Light":  ((0.120, 0.220, 0.060), 0.82, 0.00, 0.0),
    "Stem_Green":        ((0.060, 0.130, 0.040), 0.86, 0.00, 0.0),
    "Potato_Flower":     ((0.850, 0.860, 0.800), 0.72, 0.00, 0.0),
    "Flower_Centre":     ((0.750, 0.600, 0.120), 0.80, 0.00, 0.0),
    "Carrot_Orange":     ((0.620, 0.220, 0.030), 0.78, 0.00, 0.0),
    "Corn_Stalk":        ((0.150, 0.180, 0.055), 0.84, 0.00, 0.0),
    "Corn_Leaf":         ((0.100, 0.190, 0.045), 0.84, 0.00, 0.0),
    "Corn_Leaf_Dry":     ((0.220, 0.200, 0.070), 0.88, 0.00, 0.0),
    "Corn_Cob":          ((0.550, 0.420, 0.120), 0.72, 0.00, 0.0),
    "Corn_Silk":         ((0.450, 0.300, 0.100), 0.85, 0.00, 0.0),
    "Tomato_Leaf":       ((0.065, 0.140, 0.040), 0.86, 0.00, 0.0),
    "Tomato_Fruit":      ((0.450, 0.035, 0.020), 0.42, 0.00, 0.0),
    "Tomato_Fruit_Unripe": ((0.180, 0.240, 0.050), 0.55, 0.00, 0.0),
    "Stake_Wood":        ((0.180, 0.120, 0.070), 0.90, 0.00, 0.0),
    "Twine":             ((0.320, 0.260, 0.160), 0.95, 0.00, 0.0),
    "Wood_Barrel":       ((0.160, 0.100, 0.055), 0.90, 0.00, 0.0),
    "Metal_Hoop":        ((0.100, 0.090, 0.080), 0.55, 0.90, 0.0),
    "Metal_Galv":        ((0.340, 0.360, 0.370), 0.42, 0.85, 0.0),
    "Metal_Rust":        ((0.180, 0.090, 0.040), 0.85, 0.30, 0.0),
    "Metal_Dark":        ((0.060, 0.065, 0.070), 0.50, 0.70, 0.0),
    "Fuel_Tank_Red":     ((0.280, 0.040, 0.025), 0.45, 0.20, 0.0),
    "Rubber":            ((0.020, 0.020, 0.020), 0.95, 0.00, 0.0),
    "Stone":             ((0.160, 0.160, 0.155), 0.95, 0.00, 0.0),
    "Stone_Dark":        ((0.090, 0.090, 0.088), 0.95, 0.00, 0.0),
    "Ash":               ((0.100, 0.095, 0.085), 1.00, 0.00, 0.0),
    "Charcoal":          ((0.028, 0.026, 0.024), 0.95, 0.00, 0.0),
    "Flame":             ((1.000, 0.280, 0.020), 0.30, 0.00, 6.0),
    "Ember":             ((1.000, 0.120, 0.010), 0.40, 0.00, 3.0),
}

SMOOTH_SUFFIX_DEFAULT = False


def rng_for(name):
    """Stable per-asset RNG. Python's hash() is salted per process, so never use it."""
    return random.Random(SEED ^ zlib.crc32(name.encode("utf-8")))


def vec(x, y, z):
    return (float(x), float(y), float(z))


def lerp3(a, b, t):
    return (a[0] + (b[0] - a[0]) * t,
            a[1] + (b[1] - a[1]) * t,
            a[2] + (b[2] - a[2]) * t)


def path_point(pts, t):
    """Point at normalised arc-ish parameter t along a polyline (segments even)."""
    n = len(pts) - 1
    if n <= 0:
        return pts[0]
    f = max(0.0, min(0.999999, t)) * n
    i = int(f)
    return lerp3(pts[i], pts[i + 1], f - i)


# ---------------------------------------------------------------- geometry

class Geo(object):
    """Vertex / face / material / smooth accumulator."""

    def __init__(self):
        self.v = []
        self.f = []
        self.mat = []
        self.smooth = []

    def emit(self, verts, faces, mat, smooth=False):
        base = len(self.v)
        for p in verts:
            self.v.append((float(p[0]), float(p[1]), float(p[2])))
        for face in faces:
            self.f.append(tuple(base + i for i in face))
            self.mat.append(mat)
            self.smooth.append(smooth)

    def emit_multi(self, verts, faces, mats, smooths):
        """Emit one chunk with per-face materials.

        Used by the carrot fronds so the stem and its leaflets can share real
        vertices: a leaflet emitted through separate emit() calls would be a
        separate mesh island even when it overlaps the stem.
        """
        base = len(self.v)
        for p in verts:
            self.v.append((float(p[0]), float(p[1]), float(p[2])))
        for face, mat, smooth in zip(faces, mats, smooths):
            self.f.append(tuple(base + i for i in face))
            self.mat.append(mat)
            self.smooth.append(smooth)
        return base


def add_box(g, x0, x1, y0, y1, z0, z1, mat, smooth=False):
    v = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
         (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4),
         (2, 3, 7, 6), (3, 0, 4, 7), (1, 2, 6, 5)]
    g.emit(v, f, mat, smooth)


def add_rock(g, centre, size, rng, mat, yaw=0.0, jitter=0.22):
    """An eight-corner blob. Reads as a field stone at low poly; flat shaded."""
    cx, cy, cz = centre
    sx, sy, sz = size
    signs = [(-1, -1, -1), (1, -1, -1), (1, 1, -1), (-1, 1, -1),
             (-1, -1, 1), (1, -1, 1), (1, 1, 1), (-1, 1, 1)]
    ca, sa = math.cos(yaw), math.sin(yaw)
    v = []
    for kx, ky, kz in signs:
        x = kx * sx * 0.5 * (1.0 + rng.uniform(-jitter, jitter))
        y = ky * sy * 0.5 * (1.0 + rng.uniform(-jitter, jitter))
        z = kz * sz * 0.5 * (1.0 + rng.uniform(-jitter, jitter))
        v.append((cx + x * ca - y * sa, cy + x * sa + y * ca, cz + z))
    f = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4),
         (2, 3, 7, 6), (3, 0, 4, 7), (1, 2, 6, 5)]
    g.emit(v, f, mat, False)


def _basis(d, ref=(0.0, 1.0, 0.0)):
    dx, dy, dz = d
    L = math.sqrt(dx * dx + dy * dy + dz * dz) or 1.0
    dx, dy, dz = dx / L, dy / L, dz / L
    if abs(dx * ref[0] + dy * ref[1] + dz * ref[2]) > 0.95:
        ref = (1.0, 0.0, 0.0)
    ux = dy * ref[2] - dz * ref[1]
    uy = dz * ref[0] - dx * ref[2]
    uz = dx * ref[1] - dy * ref[0]
    L = math.sqrt(ux * ux + uy * uy + uz * uz) or 1.0
    ux, uy, uz = ux / L, uy / L, uz / L
    vx = dy * uz - dz * uy
    vy = dz * ux - dx * uz
    vz = dx * uy - dy * ux
    return (ux, uy, uz), (vx, vy, vz), (dx, dy, dz)


def add_tube(g, pts, radii, sides, mat, cap_start=True, cap_end=True,
             smooth=True, phase=0.0):
    """Swept low-poly tube. Ring basis keeps +d as the outward face normal axis."""
    if isinstance(radii, (int, float)):
        radii = [float(radii)] * len(pts)
    rings = []
    for i, p in enumerate(pts):
        if len(pts) == 1:
            d = (0.0, 0.0, 1.0)
        elif i == 0:
            d = (pts[1][0] - p[0], pts[1][1] - p[1], pts[1][2] - p[2])
        elif i == len(pts) - 1:
            d = (p[0] - pts[-2][0], p[1] - pts[-2][1], p[2] - pts[-2][2])
        else:
            d = (pts[i + 1][0] - pts[i - 1][0],
                 pts[i + 1][1] - pts[i - 1][1],
                 pts[i + 1][2] - pts[i - 1][2])
        u, v, _ = _basis(d)
        r = radii[i]
        ring = []
        for j in range(sides):
            a = phase + TAU * j / sides
            ring.append((p[0] + (u[0] * math.cos(a) + v[0] * math.sin(a)) * r,
                         p[1] + (u[1] * math.cos(a) + v[1] * math.sin(a)) * r,
                         p[2] + (u[2] * math.cos(a) + v[2] * math.sin(a)) * r))
        rings.append(ring)

    verts = []
    for ring in rings:
        verts.extend(ring)
    faces = []
    for i in range(len(rings) - 1):
        a = i * sides
        b = (i + 1) * sides
        for j in range(sides):
            k = (j + 1) % sides
            faces.append((a + j, a + k, b + k, b + j))
    if cap_start:
        faces.append(tuple(reversed(range(0, sides))))
    if cap_end:
        base = (len(rings) - 1) * sides
        faces.append(tuple(base + j for j in range(sides)))
    g.emit(verts, faces, mat, smooth)


def add_disc(g, centre, radius, sides, mat, up=True, smooth=False):
    cx, cy, cz = centre
    verts = [(cx, cy, cz)]
    for j in range(sides):
        a = TAU * j / sides
        verts.append((cx + math.cos(a) * radius, cy + math.sin(a) * radius, cz))
    faces = []
    for j in range(sides):
        k = (j + 1) % sides
        if up:
            faces.append((0, 1 + j, 1 + k))
        else:
            faces.append((0, 1 + k, 1 + j))
    g.emit(verts, faces, mat, smooth)


def add_sphere(g, centre, radius, mat, slices=6, stacks=3, squash=1.0,
               smooth=True):
    cx, cy, cz = centre
    rings = []
    for i in range(1, stacks):
        phi = -math.pi * 0.5 + math.pi * i / stacks
        rr = math.cos(phi) * radius
        z = math.sin(phi) * radius * squash
        rings.append([(cx + rr * math.cos(TAU * j / slices),
                       cy + rr * math.sin(TAU * j / slices),
                       cz + z) for j in range(slices)])
    verts = [(cx, cy, cz - radius * squash)]
    for ring in rings:
        verts.extend(ring)
    top = len(verts)
    verts.append((cx, cy, cz + radius * squash))

    faces = []
    for j in range(slices):
        k = (j + 1) % slices
        faces.append((0, 1 + k, 1 + j))
    for r in range(len(rings) - 1):
        a = 1 + r * slices
        b = 1 + (r + 1) * slices
        for j in range(slices):
            k = (j + 1) % slices
            faces.append((a + j, a + k, b + k, b + j))
    last = 1 + (len(rings) - 1) * slices
    for j in range(slices):
        k = (j + 1) % slices
        faces.append((top, last + j, last + k))
    g.emit(verts, faces, mat, smooth)


def add_leaf(g, base, yaw, length, width, fold, mat, pitch=0.2, droop=0.02,
             double=True):
    """Folded, double-sided leaf: five verts, four triangles per side."""
    b = (base[0], base[1], base[2])
    cp, sp = math.cos(pitch), math.sin(pitch)
    cy, sy = math.cos(yaw), math.sin(yaw)
    d = (cy * cp, sy * cp, sp)
    side = (-sy, cy, 0.0)
    up = (d[1] * side[2] - d[2] * side[1],
          d[2] * side[0] - d[0] * side[2],
          d[0] * side[1] - d[1] * side[0])
    mid = (b[0] + d[0] * length * 0.45 + up[0] * fold,
           b[1] + d[1] * length * 0.45 + up[1] * fold,
           b[2] + d[2] * length * 0.45 + up[2] * fold)
    left = (b[0] + d[0] * length * 0.45 - side[0] * width * 0.5,
            b[1] + d[1] * length * 0.45 - side[1] * width * 0.5,
            b[2] + d[2] * length * 0.45 - side[2] * width * 0.5)
    right = (b[0] + d[0] * length * 0.45 + side[0] * width * 0.5,
             b[1] + d[1] * length * 0.45 + side[1] * width * 0.5,
             b[2] + d[2] * length * 0.45 + side[2] * width * 0.5)
    tip = (b[0] + d[0] * length, b[1] + d[1] * length,
           b[2] + d[2] * length - droop)
    verts = [b, mid, left, right, tip]
    faces = [(0, 1, 2), (0, 3, 1), (2, 1, 4), (1, 3, 4)]
    g.emit(verts, faces, mat, False)
    if double:
        g.emit(verts, [tuple(reversed(f)) for f in faces], mat, False)


def add_blade(g, base, yaw, length, width, rise, droop, fold, mat, segs=4,
              double=True):
    """Long grass/corn blade: three vertex rows (edge, raised rib, edge)."""
    b = (base[0], base[1], base[2])
    d = (math.cos(yaw), math.sin(yaw), 0.0)
    lat = (-math.sin(yaw), math.cos(yaw), 0.0)
    L, C, R = [], [], []
    for i in range(segs + 1):
        t = float(i) / segs
        rad = length * t
        z = rise * math.sin(t * math.pi * 0.55) - droop * (t ** 2.4)
        p = (b[0] + d[0] * rad, b[1] + d[1] * rad, b[2] + z)
        w = width * (1.0 - 0.92 * (t ** 0.7))
        lift = fold * (1.0 - 0.6 * t)
        L.append((p[0] + lat[0] * w, p[1] + lat[1] * w, p[2]))
        R.append((p[0] - lat[0] * w, p[1] - lat[1] * w, p[2]))
        C.append((p[0], p[1], p[2] + lift))
    verts = L + C + R
    n = segs
    faces = []
    for i in range(n):
        faces.append((i, n + 1 + i, n + 2 + i, i + 1))
        faces.append((2 * n + 2 + i, 2 * n + 3 + i, n + 2 + i, n + 1 + i))
    g.emit(verts, faces, mat, False)
    if double:
        g.emit(verts, [tuple(reversed(f)) for f in faces], mat, False)


def add_carrot_frond(g, base, yaw, height, reach, ring_ts, leaf_specs,
                     stem_radius, leaf_length, leaf_width, leaf_shape,
                     leaf_mats, rng):
    """One carrot frond: a visible three-sided stem carrying real leaflets.

    The stem is swept from the crown at the soil, rising and arching outward.
    Each leaflet is built on a chord of a stem ring in the upper two thirds: its
    two base vertices are actual stem vertices, so the stem and every leaflet
    share geometry and form one island. The blade leans up and outward on that
    chord, which keeps it readable from above instead of standing as a vertical
    fin. Returns the indices the kit report needs to verify the final mesh.
    """
    bx, by, bz = base
    cy, sy = math.cos(yaw), math.sin(yaw)
    lat = (-sy, cy, 0.0)
    sides = 3

    pts = []
    for t in ring_ts:
        r = reach * (t ** 1.65)
        pts.append((bx + cy * r, by + sy * r, bz + height * t))

    rings = []
    centers = []
    phase = rng.uniform(0.0, TAU)
    r_base, r_tip = stem_radius
    n = len(pts)
    for i, p in enumerate(pts):
        if i == 0:
            d = (pts[1][0] - p[0], pts[1][1] - p[1], pts[1][2] - p[2])
        elif i == n - 1:
            d = (p[0] - pts[-2][0], p[1] - pts[-2][1], p[2] - pts[-2][2])
        else:
            d = (pts[i + 1][0] - pts[i - 1][0],
                 pts[i + 1][1] - pts[i - 1][1],
                 pts[i + 1][2] - pts[i - 1][2])
        u, v, _ = _basis(d)
        rad = r_base + (r_tip - r_base) * (float(i) / (n - 1))
        ring = []
        for j in range(sides):
            a = phase + TAU * j / sides
            ring.append((p[0] + (u[0] * math.cos(a) + v[0] * math.sin(a)) * rad,
                         p[1] + (u[1] * math.cos(a) + v[1] * math.sin(a)) * rad,
                         p[2] + (u[2] * math.cos(a) + v[2] * math.sin(a)) * rad))
        rings.append(ring)
        centers.append(p)

    verts = []
    for ring in rings:
        verts.extend(ring)
    faces = []
    mats = []
    smooths = []
    for i in range(n - 1):
        a = i * sides
        b = (i + 1) * sides
        for j in range(sides):
            k = (j + 1) % sides
            faces.append((a + j, a + k, b + k, b + j))
            mats.append("Stem_Green")
            smooths.append(True)
    tip_base = (n - 1) * sides
    for j in range(1, sides - 1):
        faces.append((tip_base, tip_base + j, tip_base + j + 1))
        mats.append("Stem_Green")
        smooths.append(True)

    stem_edges = []
    for i in range(n):
        for j in range(sides):
            stem_edges.append((i * sides + j, i * sides + (j + 1) % sides))
    for i in range(n - 1):
        for j in range(sides):
            stem_edges.append((i * sides + j, (i + 1) * sides + j))

    stem_count = len(verts)
    leaflet_groups = []
    for k, (ring_i, side_sign) in enumerate(leaf_specs):
        c = centers[ring_i]
        best_j = 0
        best_score = -1e9
        for j in range(sides):
            j2 = (j + 1) % sides
            m = ((rings[ring_i][j][0] + rings[ring_i][j2][0]) * 0.5,
                 (rings[ring_i][j][1] + rings[ring_i][j2][1]) * 0.5,
                 (rings[ring_i][j][2] + rings[ring_i][j2][2]) * 0.5)
            score = side_sign * ((m[0] - c[0]) * lat[0] +
                                 (m[1] - c[1]) * lat[1])
            if score > best_score:
                best_score = score
                best_j = j
        j2 = (best_j + 1) % sides
        i0 = ring_i * sides + best_j
        i1 = ring_i * sides + j2
        p0 = verts[i0]
        p1 = verts[i1]
        mid = ((p0[0] + p1[0]) * 0.5, (p0[1] + p1[1]) * 0.5,
               (p0[2] + p1[2]) * 0.5)
        ex = p1[0] - p0[0]
        ey = p1[1] - p0[1]
        ez = p1[2] - p0[2]
        el = math.sqrt(ex * ex + ey * ey + ez * ez) or 1.0
        ex, ey, ez = ex / el, ey / el, ez / el
        ox = mid[0] - c[0]
        oy = mid[1] - c[1]
        oz = mid[2] - c[2]
        ol = math.sqrt(ox * ox + oy * oy + oz * oz) or 1.0
        ox, oy, oz = ox / ol, oy / ol, oz / ol
        dx = ox * 0.45 + lat[0] * side_sign * 0.55
        dy = oy * 0.45 + lat[1] * side_sign * 0.55
        dz = oz * 0.30 + 0.40
        dl = math.sqrt(dx * dx + dy * dy + dz * dz) or 1.0
        dx, dy, dz = dx / dl, dy / dl, dz / dl
        length = leaf_length * rng.uniform(0.84, 1.16)
        if leaf_shape == "quad":
            half_w = leaf_width * rng.uniform(0.85, 1.15)
            p2 = len(verts)
            verts.append((mid[0] + dx * length + ex * half_w,
                          mid[1] + dy * length + ey * half_w,
                          mid[2] + dz * length + ez * half_w))
            p3 = len(verts)
            verts.append((mid[0] + dx * length - ex * half_w,
                          mid[1] + dy * length - ey * half_w,
                          mid[2] + dz * length - ez * half_w))
            group = [i0, i1, p2, p3]
            mat = leaf_mats[(k + ring_i) % len(leaf_mats)]
            faces.append((i0, i1, p2))
            mats.append(mat)
            smooths.append(False)
            faces.append((i0, p2, p3))
            mats.append(mat)
            smooths.append(False)
            faces.append((i0, p2, i1))
            mats.append(mat)
            smooths.append(False)
            faces.append((i0, p3, p2))
            mats.append(mat)
            smooths.append(False)
        else:
            tip_i = len(verts)
            verts.append((mid[0] + dx * length,
                          mid[1] + dy * length,
                          mid[2] + dz * length))
            group = [i0, i1, tip_i]
            mat = leaf_mats[(k + ring_i) % len(leaf_mats)]
            faces.append((i0, i1, tip_i))
            mats.append(mat)
            smooths.append(False)
            faces.append((i0, tip_i, i1))
            mats.append(mat)
            smooths.append(False)
        leaflet_groups.append(group)

    emit_base = g.emit_multi(verts, faces, mats, smooths)
    return {
        "stem": [emit_base + i for i in range(stem_count)],
        "stem_edges": [(emit_base + a, emit_base + b) for a, b in stem_edges],
        "leaflets": [[emit_base + i for i in group]
                     for group in leaflet_groups],
    }


def add_flower(g, centre, radius, mat_petal, mat_core, rng):
    c = centre
    for i in range(5):
        a = TAU * i / 5.0 + rng.uniform(-0.10, 0.10)
        dx, dy = math.cos(a), math.sin(a)
        p0 = (c[0] + dx * 0.004, c[1] + dy * 0.004, c[2])
        p1 = (c[0] + dx * radius - dy * radius * 0.38,
              c[1] + dy * radius + dx * radius * 0.38, c[2] + 0.002)
        p2 = (c[0] + dx * radius + dy * radius * 0.38,
              c[1] + dy * radius - dx * radius * 0.38, c[2] + 0.002)
        g.emit([p0, p1, p2], [(0, 1, 2)], mat_petal, False)
        g.emit([p0, p1, p2], [(0, 2, 1)], mat_petal, False)
    add_disc(g, (c[0], c[1], c[2] + 0.005), radius * 0.22, 5, mat_core, up=True)
    add_disc(g, (c[0], c[1], c[2] + 0.005), radius * 0.22, 5, mat_core, up=False)


# ---------------------------------------------------------------- crops

def build_mound(rng):
    g = Geo()
    add_tube(g, [(0.01, 0.0, 0.0), (0.0, 0.0, 0.085)],
             [0.255, 0.090], 7, "Soil", cap_start=True, cap_end=True,
             smooth=False)
    add_rock(g, (0.21, 0.10, 0.030), (0.13, 0.11, 0.07), rng, "Soil", 0.6)
    return g


def build_potato(stage, rng):
    g = Geo()
    if stage == "Sprout":
        pts = [(0.0, 0.0, 0.0), (0.007, 0.004, 0.09), (0.014, 0.002, 0.17)]
        add_tube(g, pts, [0.011, 0.008, 0.005], 3, "Stem_Green")
        for i in range(6):
            a = TAU * i / 6.0 + rng.uniform(-0.35, 0.35)
            z = 0.055 + 0.020 * i
            add_leaf(g, (0.006, 0.002, z), a,
                     0.105 - 0.004 * i, 0.060, 0.008,
                     "Leaf_Green" if i % 2 == 0 else "Leaf_Green_Dark",
                     pitch=rng.uniform(0.10, 0.34), droop=0.018)
    elif stage == "Growing":
        for s in range(3):
            a0 = TAU * s / 3.0 + 0.30 + rng.uniform(-0.15, 0.15)
            top = 0.30 + rng.uniform(-0.02, 0.03)
            pts = [(0.0, 0.0, 0.0),
                   (0.030 * math.cos(a0), 0.030 * math.sin(a0), top * 0.40),
                   (0.080 * math.cos(a0), 0.080 * math.sin(a0), top * 0.75),
                   (0.115 * math.cos(a0), 0.115 * math.sin(a0), top)]
            add_tube(g, pts, [0.014, 0.011, 0.008, 0.005], 3, "Stem_Green")
            for k in range(5):
                t = 0.34 + 0.155 * k
                p = path_point(pts, t)
                a = a0 + (1.0 if k % 2 else -1.0) * rng.uniform(0.8, 1.5)
                add_leaf(g, p, a, 0.105 + 0.018 * rng.random(), 0.058, 0.008,
                         "Leaf_Green" if (k + s) % 2 == 0 else "Leaf_Green_Dark",
                         pitch=rng.uniform(0.10, 0.35), droop=0.022)
        p = (0.0, 0.0, 0.05)
        add_leaf(g, p, 2.4, 0.12, 0.065, 0.009, "Leaf_Green_Light",
                 pitch=0.45, droop=0.02)
    else:
        tops = []
        for s in range(4):
            a0 = TAU * s / 4.0 + 0.45 + rng.uniform(-0.15, 0.15)
            top = 0.36 + rng.uniform(0.0, 0.05)
            pts = [(0.0, 0.0, 0.0),
                   (0.035 * math.cos(a0), 0.035 * math.sin(a0), top * 0.38),
                   (0.095 * math.cos(a0), 0.095 * math.sin(a0), top * 0.72),
                   (0.135 * math.cos(a0), 0.135 * math.sin(a0), top)]
            add_tube(g, pts, [0.015, 0.012, 0.008, 0.005], 3, "Stem_Green")
            tops.append(pts[-1])
            for k in range(6):
                t = 0.30 + 0.135 * k
                p = path_point(pts, t)
                a = a0 + (1.0 if (k + s) % 2 else -1.0) * rng.uniform(0.7, 1.7)
                add_leaf(g, p, a, 0.115 + 0.025 * rng.random(), 0.062, 0.009,
                         "Leaf_Green" if (k + s) % 2 == 0 else "Leaf_Green_Light",
                         pitch=rng.uniform(0.05, 0.40), droop=0.025)
        add_leaf(g, (0.02, 0.0, 0.07), 5.0, 0.14, 0.075, 0.010,
                 "Leaf_Green_Dark", pitch=0.55, droop=0.03)
        add_leaf(g, (0.02, 0.0, 0.09), 1.9, 0.13, 0.070, 0.010,
                 "Leaf_Green", pitch=0.60, droop=0.03)
        for i in (0, 2):
            add_flower(g, (tops[i][0], tops[i][1], tops[i][2] + 0.012),
                       0.040, "Potato_Flower", "Flower_Centre", rng)
    return g


def build_carrot(stage, rng):
    g = Geo()
    meta = {"fronds": []}
    leaf_mats = ("Leaf_Green", "Leaf_Green_Light", "Leaf_Green_Dark")

    if stage == "Mature":
        # Only the top of the root shows: roughly 0.05 m across, closed on top
        # so the fronds appear to spring from an orange shoulder at the soil.
        add_tube(g, [(0.0, 0.0, 0.0), (0.0, 0.0, 0.036)],
                 [0.026, 0.019], 6, "Carrot_Orange", cap_start=True,
                 cap_end=True, smooth=True)
        base_z = 0.030
        crown_r = 0.010
        yaws = [0.10, 0.95, 1.80, 2.75, 3.75, 5.00]
        heights = [0.300, 0.288, 0.306, 0.294, 0.302, 0.283]
        reaches = [0.175, 0.195, 0.165, 0.185, 0.150, 0.200]
        ring_ts = (0.0, 0.35, 0.55, 0.75, 1.0)
        leaf_specs = ((1, 1), (2, -1), (3, 1), (3, -1))
        stem_radius = (0.0085, 0.0045)
        leaf_length = 0.095
        leaf_width = 0.020
        leaf_shape = "quad"
    elif stage == "Growing":
        base_z = 0.0
        crown_r = 0.006
        yaws = [0.25, 1.85, 3.15, 4.70]
        heights = [0.190, 0.200, 0.185, 0.195]
        reaches = [0.095, 0.110, 0.085, 0.105]
        ring_ts = (0.0, 0.45, 0.75, 1.0)
        leaf_specs = ((1, 1), (2, -1), (2, 1))
        stem_radius = (0.0065, 0.0038)
        leaf_length = 0.070
        leaf_width = 0.016
        leaf_shape = "quad"
    else:
        base_z = 0.0
        crown_r = 0.004
        yaws = [0.50, 2.30, 4.40]
        heights = [0.125, 0.115, 0.130]
        reaches = [0.050, 0.042, 0.058]
        ring_ts = (0.0, 0.50, 1.0)
        leaf_specs = ((1, 1), (1, -1))
        stem_radius = (0.0055, 0.0032)
        leaf_length = 0.050
        leaf_width = 0.0
        leaf_shape = "tri"

    meta["foliage_face_start"] = len(g.f)
    for i in range(len(yaws)):
        yaw = yaws[i] + rng.uniform(-0.18, 0.18)
        h = heights[i] * rng.uniform(0.97, 1.03)
        r = reaches[i] * rng.uniform(0.92, 1.08)
        crown_a = yaw + rng.uniform(-0.55, 0.55)
        crown_rad = crown_r * rng.uniform(0.30, 1.0)
        base = (math.cos(crown_a) * crown_rad,
                math.sin(crown_a) * crown_rad, base_z)
        meta["fronds"].append(add_carrot_frond(
            g, base, yaw, h, r, ring_ts, leaf_specs, stem_radius,
            leaf_length, leaf_width, leaf_shape, leaf_mats, rng))
    g.carrot = meta
    return g


def add_ear(g, base, yaw, tilt, length, radius, rng):
    d = (math.cos(yaw) * math.sin(tilt), math.sin(yaw) * math.sin(tilt),
         math.cos(tilt))
    pts = [base,
           (base[0] + d[0] * length * 0.35, base[1] + d[1] * length * 0.35,
            base[2] + d[2] * length * 0.35),
           (base[0] + d[0] * length * 0.72, base[1] + d[1] * length * 0.72,
            base[2] + d[2] * length * 0.72),
           (base[0] + d[0] * length, base[1] + d[1] * length,
            base[2] + d[2] * length)]
    add_tube(g, pts, [0.012, radius, radius * 0.95, radius * 0.45], 6,
             "Corn_Cob", cap_start=True, cap_end=True, smooth=True)
    for k in (-1, 1):
        add_blade(g, (base[0] - d[0] * 0.04, base[1] - d[1] * 0.04,
                      base[2] - d[2] * 0.04),
                  yaw + k * 0.85, length * 0.62, radius * 0.85,
                  0.035, 0.015, 0.008, "Corn_Leaf", segs=2, double=True)
    tip = pts[-1]
    for j in range(3):
        a = TAU * j / 3.0 + 0.4
        p0 = tip
        p1 = (tip[0] + math.cos(a) * 0.035, tip[1] + math.sin(a) * 0.035,
              tip[2] + 0.045)
        p2 = (tip[0] + math.cos(a) * 0.012, tip[1] + math.sin(a) * 0.012,
              tip[2] + 0.020)
        g.emit([p0, p1, p2], [(0, 1, 2)], "Corn_Silk", False)
        g.emit([p0, p1, p2], [(0, 2, 1)], "Corn_Silk", False)


def build_corn(stage, rng):
    g = Geo()
    if stage == "Sprout":
        h, sides, nseg = 0.30, 3, 2
        leaves = [(0.10, 0.20, 0.055), (0.17, 0.23, 0.050)]
        ears = []
        tassel = False
    elif stage == "Growing":
        h, sides, nseg = 1.05, 4, 4
        leaves = [(0.24, 0.33, 0.050), (0.40, 0.37, 0.052),
                  (0.56, 0.36, 0.050), (0.72, 0.33, 0.048),
                  (0.88, 0.29, 0.045)]
        ears = []
        tassel = True
    else:
        h, sides, nseg = 1.72, 5, 5
        leaves = [(0.30, 0.42, 0.052), (0.50, 0.40, 0.052),
                  (0.72, 0.38, 0.050), (0.94, 0.36, 0.050),
                  (1.14, 0.33, 0.048), (1.32, 0.29, 0.046),
                  (1.48, 0.25, 0.044)]
        ears = [(1.02, 0.9, 0.55), (1.24, 3.9, 0.60)]
        tassel = True

    pts = [(0.0, 0.0, 0.0),
           (0.012, 0.006, h * 0.30),
           (0.014, 0.010, h * 0.62),
           (0.010, 0.006, h * 0.86),
           (0.006, 0.002, h)]
    if nseg < 4:
        pts = [pts[0], pts[2], pts[4]]
    elif nseg < 5:
        pts = [pts[0], pts[1], pts[3], pts[4]]
    add_tube(g, pts, [0.030, 0.023, 0.016, 0.013, 0.011][:len(pts)], sides,
             "Corn_Stalk", cap_start=True, cap_end=True, smooth=True)

    for i, (z, length, width) in enumerate(leaves):
        p = path_point(pts, z / h)
        a = TAU * i / max(1, len(leaves)) + rng.uniform(-0.25, 0.25) + 0.6
        mat = "Corn_Leaf" if i % 3 else "Corn_Leaf_Dry"
        add_blade(g, p, a, length * rng.uniform(0.94, 1.06), width,
                  0.10 + 0.01 * i, 0.13 + 0.02 * i, 0.016, mat, segs=4,
                  double=True)

    if tassel:
        top = pts[-1]
        for j in range(7):
            a = TAU * j / 7.0
            tilt = 0.55 if j % 2 else 0.30
            ln = 0.115 + 0.02 * rng.random()
            tip = (top[0] + math.cos(a) * math.sin(tilt) * ln,
                   top[1] + math.sin(a) * math.sin(tilt) * ln,
                   top[2] + math.cos(tilt) * ln)
            add_tube(g, [top, tip], [0.0075, 0.0015], 3, "Corn_Silk",
                     cap_start=False, cap_end=False, smooth=True)

    for z, yaw, tilt in ears:
        p = path_point(pts, z / h)
        add_ear(g, (p[0], p[1], p[2]), yaw, tilt, 0.24, 0.036, rng)
    return g


def build_tomato(stage, rng):
    g = Geo()
    if stage == "Sprout":
        h, nseg, branches, nleaves, fruits = 0.30, 2, 0, 4, 0
    elif stage == "Growing":
        h, nseg, branches, nleaves, fruits = 0.88, 4, 2, 14, 2
    else:
        h, nseg, branches, nleaves, fruits = 1.25, 6, 4, 16, 5

    add_tube(g, [(0.030, 0.0, 0.0), (0.034, 0.004, h)],
             [0.017, 0.012], 4, "Stake_Wood", cap_start=True, cap_end=True,
             smooth=True)

    pts = []
    for i in range(nseg + 1):
        t = float(i) / nseg
        a = 1.1 + t * 5.2
        r = 0.045 if stage != "Sprout" else 0.020
        pts.append((0.0 + math.cos(a) * r, 0.0 + math.sin(a) * r, h * t))
    add_tube(g, pts, [0.011 - 0.004 * (float(i) / nseg) for i in range(len(pts))],
             3, "Stem_Green", cap_start=True, cap_end=True, smooth=True)

    if stage == "Sprout":
        for i in range(4):
            a = TAU * i / 4.0 + 0.7
            p = path_point(pts, 0.35 + 0.20 * i)
            add_leaf(g, p, a, 0.095, 0.055, 0.007, "Tomato_Leaf",
                     pitch=0.25, droop=0.02)
    else:
        branch_tips = []
        for s in range(branches):
            t = 0.42 + 0.145 * s
            p0 = path_point(pts, t)
            a = 1.3 + t * 5.0 + s * 0.4
            ln = 0.22 + 0.03 * rng.random()
            p1 = (p0[0] + math.cos(a) * ln * 0.55,
                  p0[1] + math.sin(a) * ln * 0.55, p0[2] + 0.06)
            p2 = (p0[0] + math.cos(a) * ln, p0[1] + math.sin(a) * ln,
                  p0[2] + 0.10)
            add_tube(g, [p0, p1, p2], [0.008, 0.006, 0.004], 3,
                     "Stem_Green", cap_start=False, cap_end=True, smooth=True)
            branch_tips.append(p2)
            for k in range(3):
                add_leaf(g, p2, a + (k - 1) * 0.9,
                         0.115 + 0.02 * rng.random(), 0.058, 0.008,
                         "Tomato_Leaf", pitch=0.15, droop=0.03)
        for i in range(nleaves - branches * 3):
            p = path_point(pts, 0.20 + 0.06 * i)
            a = 0.4 + i * 1.7
            add_leaf(g, p, a, 0.105, 0.052, 0.007, "Tomato_Leaf",
                     pitch=0.10, droop=0.025)

        spots = []
        for s in range(min(fruits, len(branch_tips))):
            p = branch_tips[s]
            spots.append((p[0] + 0.02, p[1] - 0.01, p[2] - 0.05))
        while len(spots) < fruits:
            t = 0.44 + 0.07 * len(spots)
            p = path_point(pts, t)
            spots.append((p[0] + 0.13, p[1] + 0.02, p[2] - 0.04))
        for i, p in enumerate(spots):
            mat = "Tomato_Fruit" if stage == "Mature" else "Tomato_Fruit_Unripe"
            add_sphere(g, p, 0.047, mat, slices=6, stacks=3, squash=0.88)
            for k in range(3):
                a = TAU * k / 3.0
                q = (p[0] + math.cos(a) * 0.030, p[1] + math.sin(a) * 0.030,
                     p[2] + 0.038)
                c = (p[0], p[1], p[2] + 0.052)
                g.emit([p, q, c], [(0, 1, 2)], "Tomato_Leaf", False)
                g.emit([p, q, c], [(0, 2, 1)], "Tomato_Leaf", False)
    return g


# ---------------------------------------------------------------- farm pieces

def build_plot(rng):
    g = Geo()
    # Soil slab under the rows.
    add_box(g, -1.44, 1.44, -1.44, 1.44, 0.0, 0.045, "Soil")
    # Low timber edge (same Soil material on purpose: wet is a material swap).
    add_box(g, -1.50, 1.50, -1.50, -1.43, 0.0, 0.085, "Soil")
    add_box(g, -1.50, 1.50, 1.43, 1.50, 0.0, 0.085, "Soil")
    add_box(g, -1.50, -1.43, -1.43, 1.43, 0.0, 0.085, "Soil")
    add_box(g, 1.43, 1.50, -1.43, 1.43, 0.0, 0.085, "Soil")

    n = 8
    for row in range(7):
        yc = -1.14 + row * 0.38 + rng.uniform(-0.012, 0.012)
        L, P, R = [], [], []
        for i in range(n + 1):
            x = -1.38 + i * (2.76 / n)
            h = 0.050 + rng.uniform(-0.008, 0.008)
            L.append((x, yc - 0.15 + rng.uniform(-0.008, 0.008), 0.045))
            R.append((x, yc + 0.15 + rng.uniform(-0.008, 0.008), 0.045))
            P.append((x, yc + rng.uniform(-0.010, 0.010), 0.045 + h))
        verts = L + P + R
        faces = []
        for i in range(n):
            faces.append((i, i + 1, n + 2 + i, n + 1 + i))
            faces.append((n + 1 + i, n + 2 + i, 2 * n + 3 + i, 2 * n + 2 + i))
        faces.append((0, n + 1, 2 * n + 2))
        faces.append((n, 2 * n + 2, n + 1))
        g.emit(verts, faces, "Soil", False)

    for k in range(10):
        a = rng.uniform(0, TAU)
        r = rng.uniform(0.2, 1.25)
        add_rock(g, (math.cos(a) * r, math.sin(a) * r, 0.052),
                 (rng.uniform(0.05, 0.12), rng.uniform(0.05, 0.12),
                  rng.uniform(0.02, 0.045)), rng, "Soil", rng.uniform(0, 3.0))
    return g


def build_barrel(rng):
    g = Geo()
    sides = 18
    zs = [0.015, 0.10, 0.45, 0.80, 0.985]
    rs = [0.325, 0.388, 0.400, 0.390, 0.330]
    add_tube(g, [(0.0, 0.0, z) for z in zs], rs, sides, "Wood_Barrel",
             cap_start=True, cap_end=False, smooth=True)

    for z0 in (0.16, 0.72):
        add_tube(g, [(0.0, 0.0, z0), (0.0, 0.0, z0 + 0.045)],
                 [0.408, 0.410], sides, "Metal_Hoop", cap_start=True,
                 cap_end=True, smooth=True)

    # Funnel lid: outer + inner cone shell closed by two rims.
    z_out, z_in = 1.075, 1.063
    a0, a1 = 0.345, 0.095
    b0, b1 = 0.330, 0.082
    outer0 = [(math.cos(TAU * j / sides) * a0,
               math.sin(TAU * j / sides) * a0, 0.985) for j in range(sides)]
    outer1 = [(math.cos(TAU * j / sides) * a1,
               math.sin(TAU * j / sides) * a1, z_out) for j in range(sides)]
    inner0 = [(math.cos(TAU * j / sides) * b0,
               math.sin(TAU * j / sides) * b0, 0.997) for j in range(sides)]
    inner1 = [(math.cos(TAU * j / sides) * b1,
               math.sin(TAU * j / sides) * b1, z_in) for j in range(sides)]
    verts = outer0 + outer1 + inner0 + inner1
    o0, o1, i0, i1 = 0, sides, 2 * sides, 3 * sides
    faces = []
    for j in range(sides):
        k = (j + 1) % sides
        faces.append((o0 + j, o0 + k, o1 + k, o1 + j))
        faces.append((i0 + k, i0 + j, i1 + j, i1 + k))
        faces.append((o1 + j, o1 + k, i1 + k, i1 + j))
        faces.append((i0 + j, i0 + k, o0 + k, o0 + j))
    g.emit(verts, faces, "Metal_Galv", True)

    # Inlet pipe through the funnel centre.
    add_tube(g, [(0.0, 0.0, 0.99), (0.0, 0.0, 1.10)],
             [0.070, 0.070], 10, "Metal_Dark", cap_start=False, cap_end=False,
             smooth=True)
    add_disc(g, (0.0, 0.0, 1.099), 0.068, 8, "Metal_Dark", up=True)
    add_box(g, -0.36, -0.30, -0.02, 0.02, 0.83, 0.87, "Metal_Dark")
    return g


def build_tank(rng):
    g = Geo()
    sides = 20
    z0, z1 = 0.16, 2.05
    rings = 11
    pts, radii = [], []
    for i in range(rings):
        t = float(i) / (rings - 1)
        z = z0 + (z1 - z0) * t
        r = 0.976 if i % 2 == 0 else 1.000
        pts.append((0.0, 0.0, z))
        radii.append(r)
    add_tube(g, pts, radii, sides, "Metal_Galv", cap_start=False, cap_end=False,
             smooth=False)
    add_disc(g, (0.0, 0.0, z0), 1.0, sides, "Metal_Galv", up=False)

    # Shallow dome + hatch.
    dome = [(1.00, 2.05), (0.97, 2.09), (0.80, 2.13), (0.50, 2.155)]
    dpts = [(0.0, 0.0, z) for _, z in dome]
    add_tube(g, dpts, [r for r, _ in dome], sides, "Metal_Galv",
             cap_start=False, cap_end=False, smooth=True)
    add_disc(g, (0.0, 0.0, 2.155), 0.50, sides, "Metal_Galv", up=True)
    add_tube(g, [(0.0, 0.0, 2.15), (0.0, 0.0, 2.20)],
             [0.20, 0.20], 8, "Metal_Dark", cap_start=False, cap_end=True,
             smooth=True)
    add_box(g, -0.10, 0.10, -0.015, 0.015, 2.20, 2.225, "Metal_Dark")

    # Two banding hoops.
    for zc in (0.34, 1.72):
        add_tube(g, [(0.0, 0.0, zc), (0.0, 0.0, zc + 0.05)],
                 [1.012, 1.012], sides, "Metal_Hoop", cap_start=True,
                 cap_end=True, smooth=True)

    # Low stand: four legs, a skirt ring and four braces.
    for sx in (-1, 1):
        for sy in (-1, 1):
            add_box(g, sx * 0.62 - 0.05, sx * 0.62 + 0.05,
                    sy * 0.62 - 0.05, sy * 0.62 + 0.05, 0.0, z0 + 0.01,
                    "Metal_Rust")
            add_box(g, sx * 0.62 - 0.02, sx * 0.62 + 0.02,
                    sy * 0.62 - 0.02, sy * 0.62 + 0.02, z0, z0 + 0.14,
                    "Metal_Rust")
    add_tube(g, [(0.0, 0.0, 0.0), (0.0, 0.0, 0.06)], [1.010, 1.010], sides,
             "Metal_Rust", cap_start=False, cap_end=False, smooth=True)

    # Inlet above the dome.
    add_tube(g, [(0.52, 0.0, 2.10), (0.52, 0.0, 2.195)],
             [0.055, 0.055], 8, "Metal_Dark", cap_start=False, cap_end=False,
             smooth=True)
    add_tube(g, [(0.52, 0.0, 2.195), (0.52, 0.0, 2.205)],
             [0.075, 0.075], 8, "Metal_Dark", cap_start=False, cap_end=True,
             smooth=True)

    # Tap near the bottom, on the +X side (kept inside the 2 m footprint).
    add_tube(g, [(0.93, 0.0, 0.36), (1.00, 0.0, 0.36), (1.00, 0.0, 0.25)],
             [0.050, 0.045, 0.040], 8, "Metal_Dark", cap_start=False,
             cap_end=True, smooth=True)
    add_box(g, 0.95, 1.005, -0.03, 0.03, 0.40, 0.44, "Metal_Rust")
    add_tube(g, [(1.00, 0.03, 0.36), (1.00, 0.095, 0.36)],
             [0.045, 0.045], 8, "Metal_Dark", cap_start=True, cap_end=True,
             smooth=True)
    return g


def build_generator(rng):
    g = Geo()
    hx, hy, ztop = 0.50, 0.45, 0.70
    # Rubber feet.
    for sx in (-1, 1):
        for sy in (-1, 1):
            add_box(g, sx * 0.42 - 0.05, sx * 0.42 + 0.05,
                    sy * 0.36 - 0.05, sy * 0.36 + 0.05, 0.0, 0.03, "Rubber")
    # Frame: bottom rails, posts, top rails (3.6 cm square tube).
    for sy in (-1, 1):
        add_box(g, -hx, hx, sy * 0.432 - 0.018, sy * 0.432 + 0.018,
                0.030, 0.066, "Metal_Rust")
        add_box(g, -hx, hx, sy * 0.432 - 0.018, sy * 0.432 + 0.018,
                0.664, 0.700, "Metal_Rust")
    for sx in (-1, 1):
        add_box(g, sx * 0.482 - 0.018, sx * 0.482 + 0.018,
                -0.414, 0.414, 0.030, 0.066, "Metal_Rust")
        add_box(g, sx * 0.482 - 0.018, sx * 0.482 + 0.018,
                -0.414, 0.414, 0.664, 0.700, "Metal_Rust")
        for sy in (-1, 1):
            add_box(g, sx * 0.482 - 0.018, sx * 0.482 + 0.018,
                    sy * 0.432 - 0.018, sy * 0.432 + 0.018, 0.066, 0.664,
                    "Metal_Rust")

    # Fuel tank inside the top of the frame.
    add_box(g, -0.34, 0.34, -0.26, 0.26, 0.49, 0.69, "Fuel_Tank_Red")
    add_box(g, -0.35, -0.33, -0.20, -0.18, 0.49, 0.70, "Metal_Dark")
    add_box(g, 0.33, 0.35, -0.20, -0.18, 0.49, 0.70, "Metal_Dark")
    add_tube(g, [(0.22, 0.12, 0.685), (0.22, 0.12, 0.700)],
             [0.050, 0.050], 8, "Metal_Dark", cap_start=False, cap_end=True,
             smooth=True)
    add_box(g, -0.36, -0.30, -0.02, 0.02, 0.55, 0.59, "Metal_Dark")

    # Finned engine cylinder along X.
    ex = [-0.18, -0.12, -0.06, 0.00, 0.06, 0.12, 0.18]
    er = [0.115, 0.145, 0.118, 0.148, 0.118, 0.145, 0.108]
    add_tube(g, [(x, -0.05, 0.31) for x in ex], er, 8, "Metal_Dark",
             cap_start=True, cap_end=True, smooth=True)
    add_box(g, -0.31, -0.17, -0.18, 0.12, 0.17, 0.47, "Metal_Dark")
    add_box(g, -0.12, 0.06, -0.16, 0.10, 0.44, 0.50, "Metal_Rust")

    # Recoil starter, rope and T-handle.
    add_tube(g, [(0.18, -0.05, 0.31), (0.245, -0.05, 0.31)],
             [0.100, 0.100], 8, "Metal_Dark", cap_start=True, cap_end=True,
             smooth=True)
    add_tube(g, [(0.24, -0.05, 0.40), (0.31, -0.13, 0.51)],
             [0.010, 0.010], 4, "Rubber", cap_start=True, cap_end=True,
             smooth=True)
    add_box(g, 0.28, 0.37, -0.16, -0.13, 0.50, 0.53, "Rubber")

    # Exhaust and muffler.
    add_tube(g, [(0.02, -0.18, 0.40), (0.02, -0.30, 0.44),
                 (0.02, -0.34, 0.54)], [0.024, 0.024, 0.020], 6, "Metal_Rust",
             cap_start=True, cap_end=True, smooth=True)
    add_box(g, 0.00, 0.04, -0.38, -0.30, 0.53, 0.60, "Metal_Rust")

    # Air filter and control panel.
    add_box(g, -0.05, 0.09, 0.07, 0.17, 0.42, 0.50, "Metal_Dark")
    add_box(g, -0.24, 0.14, -0.418, -0.398, 0.25, 0.42, "Metal_Rust")
    for x in (-0.15, -0.02):
        add_tube(g, [(x, -0.40, 0.355), (x, -0.428, 0.355)],
                 [0.035, 0.035], 6, "Metal_Dark", cap_start=False,
                 cap_end=True, smooth=True)
    for x in (0.06, 0.11):
        add_box(g, x, x + 0.025, -0.424, -0.404, 0.35, 0.38, "Metal_Dark")
    return g


def build_campfire(lit, rng):
    g = Geo()
    add_disc(g, (0.0, 0.0, 0.010), 0.285, 10, "Ash")
    for i in range(11):
        a = TAU * i / 11.0 + rng.uniform(-0.05, 0.05)
        r = 0.33 + rng.uniform(-0.012, 0.012)
        add_rock(g, (math.cos(a) * r, math.sin(a) * r, 0.046),
                 (rng.uniform(0.13, 0.17), rng.uniform(0.10, 0.13),
                  rng.uniform(0.075, 0.10)),
                 rng, "Stone" if i % 3 else "Stone_Dark",
                 yaw=a + rng.uniform(-0.3, 0.3))
    logs = [(0.15, 0.62, 0.085, 0.045), (1.05, 0.60, 0.115, 0.043),
            (1.85, 0.58, 0.145, 0.045), (2.55, 0.55, 0.105, 0.040),
            (3.30, 0.50, 0.185, 0.038)]
    for i, (a, ln, zc, rad) in enumerate(logs):
        cx, cy = math.cos(a), math.sin(a)
        p0 = (-cx * ln * 0.5, -cy * ln * 0.5, zc - 0.015)
        p1 = (cx * ln * 0.5, cy * ln * 0.5, zc + 0.015)
        mid = ((p0[0] + p1[0]) * 0.5 + rng.uniform(-0.02, 0.02),
               (p0[1] + p1[1]) * 0.5 + rng.uniform(-0.02, 0.02),
               (p0[2] + p1[2]) * 0.5 + 0.012)
        mat = "Charcoal" if i % 2 else "Wood_Barrel"
        add_tube(g, [p0, mid, p1], [rad, rad * 1.05, rad], 6, mat,
                 cap_start=True, cap_end=True, smooth=True)

    if lit:
        for i in range(7):
            a = TAU * i / 7.0 + rng.uniform(-0.2, 0.2)
            r = rng.uniform(0.02, 0.075)
            h = rng.uniform(0.22, 0.40)
            base = Vector3(math.cos(a) * r, math.sin(a) * r, 0.075)
            tip_off = (rng.uniform(-0.03, 0.03), rng.uniform(-0.03, 0.03))
            add_flame(g, base, h, rng.uniform(0.045, 0.075),
                      tip_off, "Flame")
        for i in range(8):
            a = TAU * i / 8.0 + 0.3
            r = rng.uniform(0.06, 0.24)
            add_rock(g, (math.cos(a) * r, math.sin(a) * r, 0.030),
                     (rng.uniform(0.05, 0.09), rng.uniform(0.05, 0.09),
                      rng.uniform(0.025, 0.045)), rng, "Ember",
                     yaw=a, jitter=0.3)
    return g


def Vector3(x, y, z):
    return (x, y, z)


def add_flame(g, base, height, radius, tip_off, mat):
    sides = 5
    pts = [base,
           (base[0] + tip_off[0] * 0.4, base[1] + tip_off[1] * 0.4,
            base[2] + height * 0.45),
           (base[0] + tip_off[0], base[1] + tip_off[1], base[2] + height)]
    radii = [radius, radius * 0.85, 0.004]
    add_tube(g, pts, radii, sides, mat, cap_start=True, cap_end=False,
             smooth=True)


# ---------------------------------------------------------------- reporting

CROP_HEIGHTS = {
    "Crop_potato_Sprout": (0.12, 0.35),
    "Crop_potato_Growing": (0.22, 0.55),
    "Crop_potato_Mature": (0.30, 0.70),
    "Crop_carrot_Sprout": (0.12, 0.40),
    "Crop_carrot_Growing": (0.18, 0.60),
    "Crop_carrot_Mature": (0.28, 0.60),
    "Crop_corn_Sprout": (0.15, 0.45),
    "Crop_corn_Growing": (0.70, 1.30),
    "Crop_corn_Mature": (1.60, 1.95),
    "Crop_tomato_Sprout": (0.12, 0.40),
    "Crop_tomato_Growing": (0.55, 1.05),
    "Crop_tomato_Mature": (1.00, 1.45),
}

SPECS = []


def _crop(name, budget, builder):
    zlo, zhi = CROP_HEIGHTS[name]
    SPECS.append(dict(name=name, budget=budget, build=builder, plant=True,
                      jitter=0.0025,
                      x=(0.05, 0.90), y=(0.05, 0.90), z=(zlo, zhi)))


_crop("Crop_potato_Sprout", 80, lambda r: build_potato("Sprout", r))
_crop("Crop_potato_Growing", 200, lambda r: build_potato("Growing", r))
_crop("Crop_potato_Mature", 350, lambda r: build_potato("Mature", r))
_crop("Crop_carrot_Sprout", 60, lambda r: build_carrot("Sprout", r))
_crop("Crop_carrot_Growing", 150, lambda r: build_carrot("Growing", r))
_crop("Crop_carrot_Mature", 280, lambda r: build_carrot("Mature", r))
_crop("Crop_corn_Sprout", 80, lambda r: build_corn("Sprout", r))
_crop("Crop_corn_Growing", 250, lambda r: build_corn("Growing", r))
_crop("Crop_corn_Mature", 500, lambda r: build_corn("Mature", r))
_crop("Crop_tomato_Sprout", 80, lambda r: build_tomato("Sprout", r))
_crop("Crop_tomato_Growing", 250, lambda r: build_tomato("Growing", r))
_crop("Crop_tomato_Mature", 450, lambda r: build_tomato("Mature", r))

SPECS.extend([
    dict(name="Crop_mound", budget=40, build=build_mound, plant=True,
         jitter=0.004,
         x=(0.20, 0.60), y=(0.20, 0.60), z=(0.05, 0.18)),
    dict(name="Farm_plot", budget=600, build=build_plot, plant=False,
         jitter=0.004,
         x=(2.90, 3.10), y=(2.90, 3.10), z=(0.08, 0.13)),
    dict(name="Rain_barrel", budget=900, build=build_barrel, plant=False,
         jitter=0.0025,
         x=(0.75, 0.90), y=(0.75, 0.90), z=(1.00, 1.15)),
    dict(name="Rain_tank", budget=1500, build=build_tank, plant=False,
         jitter=0.002,
         x=(1.90, 2.15), y=(1.90, 2.15), z=(2.05, 2.30)),
    dict(name="Generator", budget=1500, build=build_generator, plant=False,
         jitter=0.0015,
         x=(0.95, 1.08), y=(0.85, 0.96), z=(0.66, 0.76)),
    dict(name="Campfire_Unlit", budget=700,
         build=lambda r: build_campfire(False, r), plant=False, jitter=0.003,
         x=(0.65, 0.95), y=(0.65, 0.95), z=(0.15, 0.55)),
    dict(name="Campfire_Lit", budget=800,
         build=lambda r: build_campfire(True, r), plant=False, jitter=0.003,
         x=(0.65, 0.95), y=(0.65, 0.95), z=(0.45, 1.05)),
])


def finalise(g, spec):
    rng = rng_for(spec["name"] + "_jitter")
    amp = spec["jitter"]
    if amp > 0.0:
        g.v = [(x + rng.uniform(-amp, amp), y + rng.uniform(-amp, amp),
                z + rng.uniform(-amp, amp)) for (x, y, z) in g.v]

    xs = [p[0] for p in g.v]
    ys = [p[1] for p in g.v]
    zs = [p[2] for p in g.v]
    clamped = False
    if spec["plant"]:
        span = max(max(xs) - min(xs), max(ys) - min(ys))
        if span > 0.88:
            s = 0.88 / span
            g.v = [(x * s, y * s, z * s) for (x, y, z) in g.v]
            xs = [p[0] for p in g.v]
            ys = [p[1] for p in g.v]
            zs = [p[2] for p in g.v]
            clamped = True

    dx = -(min(xs) + max(xs)) * 0.5
    dy = -(min(ys) + max(ys)) * 0.5
    dz = -min(zs)
    g.v = [(x + dx, y + dy, z + dz) for (x, y, z) in g.v]
    return dict(shift=(dx, dy, dz), clamped=clamped)


def get_material(name):
    mat = bpy.data.materials.get(name)
    if mat is not None:
        return mat
    colour, rough, metal, emit = PALETTE[name]
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf is not None:
        bsdf.inputs["Base Color"].default_value = colour + (1.0,)
        bsdf.inputs["Roughness"].default_value = rough
        bsdf.inputs["Metallic"].default_value = metal
        if emit > 0.0:
            try:
                bsdf.inputs["Emission Color"].default_value = colour + (1.0,)
                bsdf.inputs["Emission Strength"].default_value = emit
            except KeyError:
                pass
    mat.diffuse_color = colour + (1.0,)
    return mat


def build_object(name, g):
    me = bpy.data.meshes.new(name)
    me.from_pydata(g.v, [], g.f)
    me.update()

    order = []
    for n in g.mat:
        if n not in order:
            order.append(n)
    for n in order:
        me.materials.append(get_material(n))
    slot = {n: i for i, n in enumerate(order)}
    if len(me.polygons) != len(g.f):
        raise RuntimeError("%s: polygon count %d != face list %d" %
                           (name, len(me.polygons), len(g.f)))
    for i, poly in enumerate(me.polygons):
        poly.material_index = slot[g.mat[i]]
        poly.use_smooth = g.smooth[i]

    uv = me.uv_layers.new(name="UVMap")
    for poly in me.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            co = me.vertices[me.loops[li].vertex_index].co
            if ax >= ay and ax >= az:
                u, w = co.y, co.z
            elif ay >= az:
                u, w = co.x, co.z
            else:
                u, w = co.x, co.y
            uv.data[li].uv = (u, w)

    ob = bpy.data.objects.new(name, me)
    bpy.context.collection.objects.link(ob)
    return ob


def mesh_stats(me):
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    tris = sum(len(p.vertices) - 2 for p in me.polygons)
    vol = 0.0
    for p in me.polygons:
        vs = [me.vertices[i].co for i in p.vertices]
        for k in range(1, len(vs) - 1):
            vol += vs[0].dot(vs[k].cross(vs[k + 1])) / 6.0
    return dict(tris=tris,
                bmin=(min(xs), min(ys), min(zs)),
                bmax=(max(xs), max(ys), max(zs)),
                size=(max(xs) - min(xs), max(ys) - min(ys),
                      max(zs) - min(zs)),
                volume=vol)


def _point_segment_distance(p, a, b):
    dx, dy, dz = b[0] - a[0], b[1] - a[1], b[2] - a[2]
    l2 = dx * dx + dy * dy + dz * dz
    if l2 <= 1e-18:
        return math.sqrt((p[0] - a[0]) ** 2 + (p[1] - a[1]) ** 2 +
                         (p[2] - a[2]) ** 2)
    t = ((p[0] - a[0]) * dx + (p[1] - a[1]) * dy +
         (p[2] - a[2]) * dz) / l2
    t = max(0.0, min(1.0, t))
    qx, qy, qz = a[0] + dx * t, a[1] + dy * t, a[2] + dz * t
    return math.sqrt((p[0] - qx) ** 2 + (p[1] - qy) ** 2 +
                     (p[2] - qz) ** 2)


def carrot_report(g, meta):
    """Measure the carrot foliage after finalise() has jittered / centred it.

    connectedIslands is the number of separate vertex islands among the foliage
    faces (the root is excluded). A leaflet is floating only when none of its
    vertices is within 5 mm of any stem edge, so an overlapping leaflet that is
    not topologically welded is told apart from a detached one.
    """
    parent = list(range(len(g.v)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i

    def union(a, b):
        ra, rb = find(a), find(b)
        if ra != rb:
            parent[rb] = ra

    foliage_verts = set()
    for fi in range(meta["foliage_face_start"], len(g.f)):
        face = g.f[fi]
        foliage_verts.update(face)
        for k in range(1, len(face)):
            union(face[0], face[k])
    islands = len({find(v) for v in foliage_verts})

    stem_edges = []
    for frond in meta["fronds"]:
        stem_edges.extend(frond["stem_edges"])
    floating = 0
    for frond in meta["fronds"]:
        for leaflet in frond["leaflets"]:
            near = False
            for vi in leaflet:
                p = g.v[vi]
                for a, b in stem_edges:
                    if _point_segment_distance(p, g.v[a], g.v[b]) <= 0.005:
                        near = True
                        break
                if near:
                    break
            if not near:
                floating += 1
    return {"connectedIslands": islands, "floatingLeaflets": floating}


def write_report(out_dir, entries):
    materials = {k: dict(color=list(v[0]), roughness=v[1], metallic=v[2],
                         emission=v[3]) for k, v in PALETTE.items()}
    payload = {
        "kit": "farming-cooking",
        "seed": SEED,
        "units": "metres",
        "axes": "Blender Z-up; Unity size = (x, z, y)",
        "asset_count": len(entries),
        "materials": materials,
        "assets": entries,
    }
    tmp = os.path.join(out_dir, "kit-report.json.tmp")
    with open(tmp, "w") as fh:
        json.dump(payload, fh, indent=2)
    os.replace(tmp, os.path.join(out_dir, "kit-report.json"))


def clear_scene():
    for ob in list(bpy.data.objects):
        bpy.data.objects.remove(ob, do_unlink=True)
    for me in list(bpy.data.meshes):
        if me.users == 0:
            bpy.data.meshes.remove(me)


def export_fbx(path, ob, extra):
    bpy.ops.object.select_all(action="DESELECT")
    ob.select_set(True)
    for e in extra:
        e.select_set(True)
    bpy.context.view_layer.objects.active = ob
    types = {"MESH"}
    if extra:
        types.add("EMPTY")
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        apply_unit_scale=True,
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        object_types=types,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        bake_space_transform=False,
    )
    bpy.ops.object.select_all(action="DESELECT")


def main():
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    out_dir = os.path.abspath(
        argv[argv.index("--out") + 1] if "--out" in argv
        else os.path.join("artifacts", "farming-cooking", "kit"))
    fbx_dir = os.path.join(out_dir, "fbx")
    os.makedirs(fbx_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    scene.unit_settings.system = "METRIC"
    scene.unit_settings.scale_length = 1.0

    entries = []
    for spec in SPECS:
        name = spec["name"]
        clear_scene()
        rng = rng_for(name)
        g = spec["build"](rng)
        info = finalise(g, spec)
        carrot = getattr(g, "carrot", None)
        carrot_check = carrot_report(g, carrot) if carrot else None
        ob = build_object(name, g)
        st = mesh_stats(ob.data)

        empty = None
        if name == "Campfire_Lit":
            empty = bpy.data.objects.new("LightPoint", None)
            bpy.context.collection.objects.link(empty)
            empty.location = (0.0, 0.0, 0.36)
            empty.parent = ob

        fbx = os.path.join(fbx_dir, name + ".fbx")
        export_fbx(fbx, ob, [empty] if empty else [])

        tris_ok = st["tris"] <= spec["budget"]
        size_ok = (spec["x"][0] <= st["size"][0] <= spec["x"][1] and
                   spec["y"][0] <= st["size"][1] <= spec["y"][1] and
                   spec["z"][0] <= st["size"][2] <= spec["z"][1])
        cxy = ((st["bmin"][0] + st["bmax"][0]) * 0.5,
               (st["bmin"][1] + st["bmax"][1]) * 0.5)
        origin_ok = (abs(st["bmin"][2]) < 0.002 and
                     abs(cxy[0]) < 0.02 and abs(cxy[1]) < 0.02)

        entry = {
            "name": name,
            "file": "fbx/" + name + ".fbx",
            "triangles": st["tris"],
            "tri_budget": spec["budget"],
            "triangles_ok": tris_ok,
            "bounds_min": [round(v, 4) for v in st["bmin"]],
            "bounds_max": [round(v, 4) for v in st["bmax"]],
            "size": [round(v, 4) for v in st["size"]],
            "unity_size_xyz": [round(st["size"][0], 4), round(st["size"][2], 4),
                               round(st["size"][1], 4)],
            "size_ranges": {"x": list(spec["x"]), "y": list(spec["y"]),
                            "z": list(spec["z"])},
            "size_ok": size_ok,
            "origin_ground_centre": origin_ok,
            "origin_base_z": round(st["bmin"][2], 5),
            "origin_centre_xy": [round(cxy[0], 5), round(cxy[1], 5)],
            "materials": [m.name for m in ob.data.materials],
            "vertices": len(ob.data.vertices),
            "signed_volume_m3": round(st["volume"], 6),
            "footprint_clamped": info["clamped"],
            "pass": (tris_ok and size_ok and origin_ok and
                     (carrot_check is None or
                      carrot_check["floatingLeaflets"] == 0)),
        }
        if carrot_check is not None:
            entry["connectedIslands"] = carrot_check["connectedIslands"]
            entry["floatingLeaflets"] = carrot_check["floatingLeaflets"]
        if empty is not None:
            entry["extras"] = [{"name": "LightPoint", "type": "EMPTY",
                                "location": [0.0, 0.0, 0.36]}]
        entries.append(entry)
        write_report(out_dir, entries)

        print("ASSET %-24s tris=%4d/%4d  size=(%.3f, %.3f, %.3f)  "
              "origin=%s  tris_ok=%s size_ok=%s clamp=%s" % (
                  name, st["tris"], spec["budget"], st["size"][0],
                  st["size"][1], st["size"][2], origin_ok, tris_ok, size_ok,
                  info["clamped"]))
        if carrot_check is not None:
            print("CARROT %-22s connectedIslands=%d floatingLeaflets=%d" % (
                name, carrot_check["connectedIslands"],
                carrot_check["floatingLeaflets"]))

    write_report(out_dir, entries)
    total = sum(e["triangles"] for e in entries)
    fails = [e["name"] for e in entries if not e["pass"]]
    print("KIT_ASSETS=%d" % len(entries))
    print("KIT_TRIANGLES=%d" % total)
    print("KIT_FAILS=%s" % (",".join(fails) if fails else "none"))
    print("KIT_OUT=" + out_dir)
    print("KIT_DONE")


main()
