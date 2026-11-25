"""Inland rock kit (family "rocks"): boulders, tors, pinnacles, slabs, scree, river stones.

Standalone module, no bpy: pieces(seed) -> fixed-order dicts whose build(lod) ->
(verts, faces, smooth). Faceted pieces copy riprap_kit.py: jittered Fibonacci points ->
convex_hull -> concavity nudge -> bevel. Shared mesh helpers live in rock_kit_rocks_shapes.py.
"""

import math
import os
import random
import sys

import bmesh
import bmesh.types
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from rock_kit_rocks_shapes import (GOLDEN_ANGLE, _append, _dims, _fit_box, _fit_uniform,
                                   _hull, _result, _sink_xy, _vnoise)

SEED = 4200
LOD_INDEX = {"LOD0": 0, "LOD1": 1, "LOD2": 2, "Collider": 3}
RATIOS = ((1, 0.40, 0.60), (2, 0.15, 0.30))
METRICS = {}

# n/seg/chips/segs/rings are indexed by LOD_INDEX. sink is a height fraction
# for rocks and slabs, absolute metres for tors. budget = LOD0 triangle range.
SPECS = (
    {"name": "SM_Rock_Boulder_XL_A", "role": "boulder_xl", "kind": "hull", "budget": (300, 500),
     "style": (1.00, 0.82, 0.68), "taper": 0.06, "n": (18, 18, 9, 6), "seg": (2, 1, 1, 0), "target": 3.5, "sink": 0.10},
    {"name": "SM_Rock_Boulder_XL_B", "role": "boulder_xl", "kind": "hull", "budget": (300, 500),
     "style": (1.00, 0.90, 0.78), "taper": 0.02, "n": (20, 20, 9, 6), "seg": (2, 1, 1, 0), "target": 5.0, "sink": 0.10},
    {"name": "SM_Rock_Outcrop_S", "role": "outcrop", "kind": "outcrop", "budget": (400, 900),
     "base": (2, 1), "stacks": (2, 1), "n": (8, 8, 6, 6), "seg": (2, 1, 1, 0), "dims": (3.5, 3.0, 3.0), "style": (1.00, 0.82, 0.58)},
    {"name": "SM_Rock_Outcrop_M", "role": "outcrop", "kind": "outcrop", "budget": (700, 1500),
     "base": (3, 1), "stacks": (2, 2, 2), "n": (8, 8, 6, 6), "seg": (2, 1, 1, 0), "dims": (7.0, 5.5, 6.0), "style": (1.00, 0.82, 0.58)},
    {"name": "SM_Rock_Outcrop_L", "role": "outcrop", "kind": "outcrop", "budget": (1100, 2400),
     "base": (2, 2), "stacks": (3, 3, 2), "n": (8, 8, 6, 6), "seg": (2, 1, 1, 0), "dims": (11.0, 8.6, 9.2), "style": (1.00, 0.84, 0.60)},
    {"name": "SM_Rock_Pinnacle_A", "role": "pinnacle", "kind": "pinnacle", "budget": (500, 1350),
     "segs": (7, 6, 5, 5), "rings": (40, 24, 11, 2), "height": 8.0, "base_d": 3.0, "lean": 0.020, "sink": 0.06},
    {"name": "SM_Rock_Pinnacle_B", "role": "pinnacle", "kind": "pinnacle", "budget": (800, 1950),
     "segs": (7, 6, 5, 5), "rings": (60, 34, 16, 2), "height": 14.0, "base_d": 4.5, "lean": 0.035, "sink": 0.05},
    {"name": "SM_Rock_GroundSlab_A", "role": "ground_slab", "kind": "slab", "budget": (150, 300),
     "n": (9, 9, 6, 6), "seg": (2, 1, 1, 0), "dims": (3.0, 2.0, 0.68), "sink": 0.30, "tilt": 0.0, "style": (1.00, 0.72, 0.24)},
    {"name": "SM_Rock_GroundSlab_B", "role": "ground_slab", "kind": "cracked", "budget": (150, 300),
     "plates": (2, 2, 1, 1), "n": (7, 7, 6, 6), "seg": (2, 1, 1, 0), "dims": (5.0, 3.0, 0.70), "sink": 0.30, "style": (1.00, 0.72, 0.24)},
    {"name": "SM_Rock_Scree_Patch_A", "role": "scree_patch", "kind": "scree", "budget": (600, 1800),
     "chips": (48, 38, 26, 0), "w": 6.0, "d": 6.0},
    {"name": "SM_Rock_Scree_Patch_B", "role": "scree_patch", "kind": "scree", "budget": (600, 1800),
     "chips": (72, 56, 38, 0), "w": 10.0, "d": 5.0},
    {"name": "SM_Rock_River_A", "role": "river_stone", "kind": "river", "budget": (80, 160),
     "segs": (8, 6, 4, 3), "bands": (8, 6, 4, 3), "target": 0.40, "squash": 0.52, "sink": 0.08},
    {"name": "SM_Rock_River_B", "role": "river_stone", "kind": "river", "budget": (100, 200),
     "segs": (9, 7, 5, 4), "bands": (10, 7, 5, 3), "target": 0.90, "squash": 0.48, "sink": 0.08},
    {"name": "SM_Rock_River_C", "role": "river_stone", "kind": "river", "budget": (150, 300),
     "segs": (12, 8, 6, 5), "bands": (12, 8, 6, 3), "target": 1.80, "squash": 0.46, "sink": 0.08},
)


# --- builders --------------------------------------------------------------
def _build_hull(seed, spec, i, lod):
    bm = _hull(seed, spec["n"][i], spec["style"], spec["seg"][i], taper=spec["taper"], tilt=6.0)
    _fit_uniform(bm, spec["target"], spec["sink"])
    return _result(bm, False)


def _tor(seed, spec, n, segments):
    """Granite tor: broad fused base of big blocks, short block stacks on top."""
    rng = random.Random(seed)
    w, d, h = spec["dims"]
    cols, rows = spec["base"]
    x_ov, y_ov = rng.uniform(0.15, 0.28), rng.uniform(0.15, 0.28)
    bw = w / (cols - (cols - 1) * x_ov)
    bd = d / (rows - (rows - 1) * y_ov)
    bh = h * rng.uniform(0.40, 0.46)
    combo, tops, gaps = bmesh.new(), [], []
    for r in range(rows):
        for c in range(cols):
            size = (bw * rng.uniform(0.92, 1.08), bd * rng.uniform(0.92, 1.08), bh * rng.uniform(0.90, 1.10))
            block = _hull(seed + 300 + 17 * (r * cols + c), n, spec["style"], segments, taper=0.08, concave=0.30)
            _fit_box(block, size, 0.0)
            rot = (Matrix.Rotation(rng.uniform(-0.05, 0.05), 4, "Z")
                   @ Matrix.Rotation(math.radians(rng.uniform(-6.0, 6.0)), 4, "X")
                   @ Matrix.Rotation(math.radians(rng.uniform(-6.0, 6.0)), 4, "Y"))
            zs = [(rot @ v.co).z for v in block.verts]
            _append(combo, block, Matrix.Translation(
                ((c - (cols - 1) * 0.5) * bw * (1.0 - x_ov),
                 (r - (rows - 1) * 0.5) * bd * (1.0 - y_ov), -min(zs))) @ rot)
            block.free()
            tops.append(max(zs) - min(zs))
    top_z = max(tops)
    for s, m in enumerate(spec["stacks"]):
        z_top = h if s == 0 else top_z + (h - top_z) * rng.uniform(0.35, 0.85)
        rise = z_top - top_z * 0.80
        dec, ratios = rng.uniform(0.74, 0.86), [rng.uniform(0.45, 0.65) for _ in range(m)]
        w0 = rise / sum(dec ** j * ratios[j] * (1.0 if j == 0 else 0.80) for j in range(m))
        ang = math.tau * s / len(spec["stacks"]) + rng.uniform(-0.5, 0.5)
        rad = rng.uniform(0.20, 0.34)
        bx, by = math.cos(ang) * rad * (w - w0), math.sin(ang) * rad * (d - w0)
        z = top_z * 0.80
        gaps.append(-top_z * 0.20)
        for j in range(m):
            bwj, bhj = w0 * dec ** j, w0 * dec ** j * ratios[j]
            block = _hull(seed + 700 + 23 * (s * 4 + j), n, spec["style"], segments, taper=0.10, concave=0.30)
            _fit_box(block, (bwj, bwj * rng.uniform(0.72, 0.92), bhj), 0.0)
            rot = (Matrix.Rotation(rng.uniform(0.0, math.tau), 4, "Z")
                   @ Matrix.Rotation(math.radians(rng.uniform(-12.0, 12.0)), 4, "X")
                   @ Matrix.Rotation(math.radians(rng.uniform(-12.0, 12.0)), 4, "Y"))
            zs = [(rot @ v.co).z for v in block.verts]
            _append(combo, block, Matrix.Translation(
                (bx + (j * 0.10 + rng.uniform(-0.10, 0.10)) * bwj,
                 by + rng.uniform(-0.15, 0.15) * bwj, z - min(zs))) @ rot)
            block.free()
            if j:
                gaps.append(-bhj * 0.20)
            z += bhj * 0.80
    _fit_box(combo, (w, d, h), 0.0)
    return combo, max(gaps)


def _build_outcrop(seed, spec, i, lod):
    combo, gap = _tor(seed, spec, 6, 0) if lod == "Collider" else _tor(seed, spec, spec["n"][i], spec["seg"][i])
    _sink_xy(combo, random.Random(seed + 99).uniform(0.30, 0.60))
    if lod == "LOD0":
        dx, dy, dz = _dims(combo)
        METRICS[spec["name"]] = {"gap": gap, "aspect": min(dx, dy) / dz}
    return _result(combo, False)


def _profile(t, flare_t, base_r, mid_r, top_r):
    if t < flare_t:
        u = t / flare_t
        u = u * u * (3.0 - 2.0 * u)
        return base_r + (mid_r - base_r) * u
    return mid_r + (top_r - mid_r) * (t - flare_t) / (1.0 - flare_t)


def _column(seed, segs, rings, height, base_d, lean, detail):
    """Angular jointed column: flared base, wandering facets, irregular ledge breaks."""
    rng = random.Random(seed)
    mid_r = base_d * 0.5
    base_r = mid_r * rng.uniform(1.30, 1.60)
    top_r = base_r * rng.uniform(0.21, 0.24)
    flare_t = rng.uniform(0.12, 0.20)
    amp = rng.uniform(0.26, 0.32)
    joint = [rng.choice((-1.0, 1.0)) * rng.uniform(0.35, 1.0) for _ in range(segs)]
    z0, span = height * 0.12, height * 0.78
    if span < 6.5:
        a = rng.uniform(1.7, 2.2)
        gaps = [a, a * rng.uniform(1.8, 2.4)]
    else:
        gaps = [rng.uniform(1.6, 1.8), rng.uniform(3.2, 4.0), rng.uniform(1.6, 1.8)]
    scale = span / sum(gaps)
    gaps = [g * scale for g in gaps]
    mean = sum(gaps) / len(gaps)
    cv = math.sqrt(sum((g - mean) ** 2 for g in gaps) / len(gaps)) / mean
    ledges, z = [], z0
    for g in gaps:
        z += g
        ledges.append(z)
    count, steps = len(ledges), []
    for _ in range(count):
        step, side = rng.uniform(0.84, 1.15), rng.random() < 0.6
        ca, width = rng.uniform(0.0, math.tau), rng.uniform(0.7, 1.5)
        mask = []
        for s in range(segs):
            da = abs((math.tau * s / segs - ca + math.pi) % math.tau - math.pi)
            mask.append(1.0 if not side else (0.5 + 0.5 * math.cos(math.pi * da / width) if da < width else 0.0))
        steps.append((step, mask))
    bm = bmesh.new()
    levels, centres, cum, li = [], [], [1.0] * segs, 0
    for j in range(rings + 1):
        t, zc = j / rings, height * j / rings
        while li < count and zc >= ledges[li]:
            step, mask = steps[li]
            cum = [min(1.30, max(0.80, c * (1.0 + (step - 1.0) * m))) for c, m in zip(cum, mask)]
            li += 1
        radius = _profile(t, flare_t, base_r, mid_r, top_r)
        lx = lean * height * t * t
        ly = lean * height * 0.25 * math.sin(t * 1.5)
        ring = []
        for s in range(segs):
            a = math.tau * s / segs + 0.10 * math.sin(zc * 0.55 + s * 1.7) \
                + 0.06 * _vnoise(zc * 0.4, s * 1.3, seed + 3)
            off = 0.0
            if detail:
                jw = joint[s] * (1.0 + 0.35 * _vnoise(zc * 0.35, s * 2.1, seed + 2))
                groove = _vnoise(math.cos(a) * 1.6 + zc * 0.35, math.sin(a) * 1.6 + zc * 0.6, seed + 1)
                off = max(-0.30, min(0.30, amp * (0.55 * jw + 0.50 * groove + 0.95 * _vnoise(math.cos(a) * 1.3 + zc * 0.3, math.sin(a) * 1.3, seed + 5))))  # smooth in z: white noise banded every ring
            rr = radius * cum[s] * (1.0 + off)
            zz = zc + (rng.uniform(-0.18, 0.32) if detail and j == rings else 0.0)
            ring.append(bm.verts.new((lx + math.cos(a) * rr, ly + math.sin(a) * rr, zz)))
        levels.append(ring)
        centres.append((lx, ly))
    bottom = bm.verts.new((0.0, 0.0, 0.0))
    top = bm.verts.new((sum(v.co.x for v in levels[-1]) / segs,
                        sum(v.co.y for v in levels[-1]) / segs,
                        sum(v.co.z for v in levels[-1]) / segs))
    for j in range(rings):
        for k in range(segs):
            nk = (k + 1) % segs
            bm.faces.new((levels[j][k], levels[j][nk], levels[j + 1][nk], levels[j + 1][k]))
    for k in range(segs):
        nk = (k + 1) % segs
        bm.faces.new((bottom, levels[0][nk], levels[0][k]))
        bm.faces.new((top, levels[-1][k], levels[-1][nk]))
    stats, means = [], []
    for ring, (cx, cy) in zip(levels, centres):
        rs = [math.hypot(v.co.x - cx, v.co.y - cy) for v in ring]
        m = sum(rs) / len(rs)
        means.append(m)
        stats.append(math.sqrt(sum((r - m) ** 2 for r in rs) / len(rs)) / m)
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    return bm, {"irreg": sum(stats) / len(stats), "top_r": means[-1], "base_r": means[0], "ledges": count, "ledge_cv": cv}


def _build_pinnacle(seed, spec, i, lod):
    bm, info = _column(seed, spec["segs"][i], spec["rings"][i], spec["height"],
                       spec["base_d"], spec["lean"], lod != "Collider")
    _sink_xy(bm, spec["height"] * spec["sink"])
    if lod == "LOD0":
        METRICS[spec["name"]] = info
    return _result(bm, False)


def _build_slab(seed, spec, i, lod):
    bm = _hull(seed, spec["n"][i], spec["style"], spec["seg"][i], taper=0.0, concave=0.50, tilt=spec["tilt"])
    _fit_box(bm, spec["dims"], spec["sink"])
    return _result(bm, False)


def _cracked_plates(seed, spec, plates, n, segments):
    rng = random.Random(seed)
    combo = bmesh.new()
    w, d, h = spec["dims"]
    for p in range(plates):
        plate = _hull(seed + 31 * p, n, spec["style"], segments, taper=0.0, concave=0.50)
        _fit_box(plate, (w * 0.66, d * 0.72, h * 0.85), 0.0)
        rot = (Matrix.Rotation(rng.uniform(-0.25, 0.25), 4, "Z")
               @ Matrix.Rotation(rng.uniform(-0.06, 0.06), 4, "X"))
        _append(combo, plate, Matrix.Translation((
            (p - (plates - 1) * 0.5) * w * 0.22 + rng.uniform(-0.08, 0.08) * w,
            rng.uniform(-0.10, 0.10) * d, 0.0)) @ rot)
        plate.free()
    bmesh.ops.recalc_face_normals(combo, faces=list(combo.faces))
    return combo


def _build_cracked(seed, spec, i, lod):
    if lod == "Collider":
        bm = _hull(seed + 5, spec["n"][i], spec["style"], 0)
    else:
        bm = _cracked_plates(seed, spec, spec["plates"][i], spec["n"][i], spec["seg"][i])
    _fit_box(bm, spec["dims"], spec["sink"])
    return _result(bm, False)


def _scree_places(rng, total, w, d):
    places = []
    for k in range(total):
        r = ((k + 0.5) / total) ** 1.15     # denser in the middle
        a = k * GOLDEN_ANGLE + rng.uniform(-0.4, 0.4)
        size = rng.uniform(0.30, 0.90) if rng.random() >= 0.10 else rng.uniform(0.90, 1.20)
        places.append((math.cos(a) * r * (w * 0.5 - 0.40), math.sin(a) * r * (d * 0.5 - 0.40),
                       size, rng.uniform(0.05, 0.45), rng.uniform(0.0, math.tau), rng.uniform(-0.4, 0.4)))
    return places


def _scree_mesh(seed, spec, count, lod):
    total = spec["chips"][0]
    places = _scree_places(random.Random(seed), total, spec["w"], spec["d"])
    chosen = [places[int(k * total / count)] for k in range(count)]
    xs, ys = [p[0] for p in chosen], [p[1] for p in chosen]
    cx, cy = (min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5
    fx = (spec["w"] - 0.55) / ((max(xs) - min(xs)) or 1.0)
    fy = (spec["d"] - 0.55) / ((max(ys) - min(ys)) or 1.0)
    combo = bmesh.new()
    for k, (x, y, size, top, rot_z, rot_y) in enumerate(chosen):
        points = 8 + (k % 5) if lod == 0 else 7 if lod == 1 else 5
        chip = _hull(seed + 700 + int(k * total / count), points, (1.00, 0.82, 0.58), 0,
                     taper=0.0, concave=0.35)
        _fit_uniform(chip, size, 0.0)
        chip.transform(Matrix.Rotation(rot_z, 4, "Z") @ Matrix.Rotation(rot_y, 4, "Y"))
        zs = [v.co.z for v in chip.verts]
        chip.transform(Matrix.Translation(((x - cx) * fx, (y - cy) * fy,
                                           min(top, (max(zs) - min(zs)) * 0.85) - max(zs))))
        _append(combo, chip, Matrix.Identity(4))
        chip.free()
    xs, ys = [v.co.x for v in combo.verts], [v.co.y for v in combo.verts]
    cx, cy = (min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5
    for v in combo.verts:
        v.co = Vector((v.co.x - cx, v.co.y - cy, v.co.z))
    bmesh.ops.recalc_face_normals(combo, faces=list(combo.faces))
    return combo


def _heightfield(seed, w, d):
    """Closed 3x3 heightfield (60 tris): top surface, skirt, flat bottom."""
    rng = random.Random(seed + 555)
    n = 3
    bm = bmesh.new()
    top, bottom = [], []
    for j in range(n + 1):
        top_row, bot_row = [], []
        for i in range(n + 1):
            x, y = -w * 0.5 + w * i / n, -d * 0.5 + d * j / n
            z = 0.12 + 0.10 * math.cos(math.pi * x / w) * math.cos(math.pi * y / d) + rng.uniform(0.0, 0.03)
            top_row.append(bm.verts.new((x, y, z)))
            bot_row.append(bm.verts.new((x, y, -0.30)))
        top.append(top_row)
        bottom.append(bot_row)
    for j in range(n):
        for i in range(n):
            bm.faces.new((top[j][i], top[j][i + 1], top[j + 1][i + 1], top[j + 1][i]))
            bm.faces.new((bottom[j][i], bottom[j + 1][i], bottom[j + 1][i + 1], bottom[j][i + 1]))
    perimeter = ([(0, j) for j in range(n)] + [(i, n) for i in range(n)]
                 + [(n, j) for j in range(n, 0, -1)] + [(i, 0) for i in range(n, 0, -1)])
    for a, b in zip(perimeter, perimeter[1:] + perimeter[:1]):
        bm.faces.new((top[a[1]][a[0]], top[b[1]][b[0]], bottom[b[1]][b[0]], bottom[a[1]][a[0]]))
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    return bm


def _build_scree(seed, spec, i, lod):
    if lod == "Collider":
        bm = _heightfield(seed, spec["w"], spec["d"])
    else:
        bm = _scree_mesh(seed, spec, spec["chips"][i], i)
    if lod == "LOD0":
        METRICS[spec["name"]] = {"chips": spec["chips"][i]}
    return _result(bm, False)


def _ellipsoid(seed, segs, bands, target, squash, sink):
    rng = random.Random(seed)
    rx = target * 0.5
    ry = rx * rng.uniform(0.78, 0.95)
    rz = rx * squash
    bm = bmesh.new()
    bottom = bm.verts.new((0.0, 0.0, -rz))
    top = bm.verts.new((0.0, 0.0, rz))
    rings = []
    for j in range(1, bands):
        phi = math.pi * j / bands
        z = -math.cos(phi) * rz
        ring = []
        for k in range(segs):
            a = math.tau * k / segs
            bump = 1.0 + 0.05 * _vnoise(math.cos(a) * 2.0, math.sin(a) * 2.0 + phi * 0.7, seed + 1)
            ring.append(bm.verts.new((math.cos(a) * math.sin(phi) * rx * bump,
                                      math.sin(a) * math.sin(phi) * ry * bump, z)))
        rings.append(ring)
    for k in range(segs):
        nk = (k + 1) % segs
        bm.faces.new((bottom, rings[0][nk], rings[0][k]))
        bm.faces.new((top, rings[-1][k], rings[-1][nk]))
    for j in range(len(rings) - 1):
        for k in range(segs):
            nk = (k + 1) % segs
            bm.faces.new((rings[j][k], rings[j][nk], rings[j + 1][nk], rings[j + 1][k]))
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    _sink_xy(bm, _dims(bm)[2] * sink)
    return bm


def _build_river(seed, spec, i, lod):
    bm = _ellipsoid(seed, spec["segs"][i], spec["bands"][i], spec["target"], spec["squash"], spec["sink"])
    return _result(bm, True)


BUILDERS = {"hull": _build_hull, "outcrop": _build_outcrop, "pinnacle": _build_pinnacle,
            "slab": _build_slab, "cracked": _build_cracked, "scree": _build_scree, "river": _build_river}


def pieces(seed=SEED):
    """Fixed-order rock pieces; each build(lod) -> (verts, faces, smooth)."""
    out = []
    for i, spec in enumerate(SPECS):
        fn = BUILDERS[spec["kind"]]
        out.append({"name": spec["name"], "role": spec["role"], "family": "rocks",
                    "build": (lambda lod, s=seed + 800 + i, sp=spec, f=fn: f(s, sp, LOD_INDEX[lod], lod))})
    return out


# --- self-test -------------------------------------------------------------
def _closed(faces):
    counts = {}
    for f in faces:
        for a, b in zip(f, f[1:] + f[:1]):
            key = (a, b) if a < b else (b, a)
            counts[key] = counts.get(key, 0) + 1
    return all(c == 2 for c in counts.values())


def _shell_volumes(verts, faces):
    parent = list(range(len(verts)))

    def find(a):
        while parent[a] != a:
            parent[a] = parent[parent[a]]
            a = parent[a]
        return a

    for f in faces:
        for v in f[1:]:
            ra, rb = find(f[0]), find(v)
            if ra != rb:
                parent[rb] = ra
    groups = {}
    for f in faces:
        groups.setdefault(find(f[0]), []).append(f)
    volumes = []
    for fs in groups.values():
        total = 0.0
        for f in fs:
            a = Vector(verts[f[0]])
            for i in range(1, len(f) - 1):
                total += a.dot(Vector(verts[f[i]]).cross(Vector(verts[f[i + 1]])))
        volumes.append(total / 6.0)
    return volumes


def _extra(spec):
    info = METRICS.get(spec["name"], {})
    if spec["kind"] == "outcrop":
        return " gap=%+.3f aspect=%.3f" % (info.get("gap", 0.0), info.get("aspect", 0.0))
    if spec["kind"] == "pinnacle":
        return " irreg=%.3f top_r=%.2f ledges=%d ledge_cv=%.3f" % (
            info.get("irreg", 0.0), info.get("top_r", 0.0),
            info.get("ledges", 0), info.get("ledge_cv", 0.0))
    if spec["kind"] == "scree":
        return " chips=%d" % info.get("chips", 0)
    return ""


def _self_test():
    failures = []
    METRICS.clear()
    for spec, item in zip(SPECS, pieces(SEED)):
        name, build = item["name"], item["build"]
        tris, shapes, lod0 = {}, {}, None
        for lod in ("LOD0", "LOD1", "LOD2", "Collider"):
            verts, faces, _ = build(lod)
            tris[lod] = sum(len(f) - 2 for f in faces)
            closed = _closed(faces)
            outward = closed and all(v > 0.0 for v in _shell_volumes(verts, faces))
            shapes[lod] = (verts, closed, outward)
            if lod == "LOD0":
                lod0 = (verts, faces)
            if not closed:
                failures.append("%s %s open" % (name, lod))
            if not outward:
                failures.append("%s %s inward" % (name, lod))
            if any((Vector(verts[f[1]]) - Vector(verts[f[0]])).cross(
                    Vector(verts[f[2]]) - Vector(verts[f[0]])).length < 1e-8 for f in faces):
                failures.append("%s %s degenerate" % (name, lod))
        low, high = spec["budget"]
        if not low <= tris["LOD0"] <= high:
            failures.append("%s LOD0=%d outside %d-%d" % (name, tris["LOD0"], low, high))
        for idx, lo, hi in RATIOS:
            lod = "LOD%d" % idx
            ratio = tris[lod] / float(tris["LOD0"])
            if not lo <= ratio <= hi:
                failures.append("%s %s ratio=%.2f" % (name, lod, ratio))
        if tris["Collider"] > 400 or tris["Collider"] > 0.15 * tris["LOD0"]:
            failures.append("%s collider=%d" % (name, tris["Collider"]))
        if lod0 != build("LOD0")[:2]:
            failures.append("%s non-deterministic" % name)
        info = METRICS.get(name, {})
        if spec["kind"] == "outcrop":
            if info.get("gap", 0.0) >= 0.0:
                failures.append("%s gap=%+.3f" % (name, info["gap"]))
            if info.get("aspect", 0.0) < 0.9:
                failures.append("%s aspect=%.3f" % (name, info.get("aspect", 0.0)))
        if spec["kind"] == "pinnacle":
            if info.get("irreg", 0.0) < 0.12:
                failures.append("%s irreg=%.3f" % (name, info["irreg"]))
            if info.get("top_r", 0.0) < 0.15 * info.get("base_r", 1.0):
                failures.append("%s top_r=%.2f" % (name, info["top_r"]))
            if not 2 <= info.get("ledges", 0) <= 4:
                failures.append("%s ledges=%d" % (name, info.get("ledges", 0)))
            if info.get("ledge_cv", 0.0) < 0.25:
                failures.append("%s ledge_cv=%.3f" % (name, info.get("ledge_cv", 0.0)))
        xs, ys, zs = ([v[k] for v in lod0[0]] for k in range(3))
        fused = spec["kind"] in ("outcrop", "cracked", "scree")
        print("PIECE %s LOD0=%d LOD1=%d LOD2=%d Collider=%d dims=%.2fx%.2fx%.2f "
              "minZ=%+.2f closed=%s outward=%s%s%s"
              % (name, tris["LOD0"], tris["LOD1"], tris["LOD2"], tris["Collider"],
                 max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs), min(zs),
                 shapes["LOD0"][1], shapes["LOD0"][2], " fused=per-part" if fused else "", _extra(spec)))
    if failures:
        print("SELFTEST FAIL " + "; ".join(failures))
        return 1
    print("SELFTEST PASS")
    return 0


if __name__ == "__main__":
    raise SystemExit(_self_test())
