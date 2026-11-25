"""Foreshore rock kit for Zombera: wave-cut platforms, pools, tiling reefs, stacks,
wave-worn boulders, a sea arch and a rock shelf.

Imported by cliff_kit.py (same folder). Exposes ``pieces(seed)`` -> list of
``{name, role, family, build}`` where ``build(lod)`` returns
``(verts, faces, smooth)`` for lod in ("LOD0", "LOD1", "LOD2", "Collider").

Run this file directly for the self-test:
    blender --background --factory-startup --threads 4 --python rock_kit_foreshore.py

Frames follow INTERFACE.md: Z up, metres, origin at the XY bounding-box centre,
z = 0 is ground/water level and buried parts go below it. Positions are plain
tuples so the module has no bpy dependency; cliff_kit.py makes the meshes.
Geometry lives in rock_kit_foreshore_shapes.py.
"""

import math
import os
import sys

_HERE = os.path.dirname(os.path.abspath(__file__))
if _HERE not in sys.path:
    sys.path.insert(0, _HERE)

import rock_kit_foreshore_shapes as shapes  # noqa: E402 - sibling module

# --- Fixed seed base, LOD resolutions and budgets ---
SEED_BASE = 700
LODS = ("LOD0", "LOD1", "LOD2", "Collider")

PLATFORM_LOD = {"LOD0": (14, 26), "LOD1": (10, 18), "LOD2": (7, 11), "Collider": (4, 6)}
ROCKPOOL_LOD = {"LOD0": (14, 30), "LOD1": (10, 20), "LOD2": (7, 11), "Collider": (4, 6)}
REEF_LOD = {"LOD0": (24, 12), "LOD1": (17, 8), "LOD2": (11, 5), "Collider": (6, 3)}
SHELF_LOD = {"LOD0": (18, 14), "LOD1": (13, 10), "LOD2": (8, 6), "Collider": (5, 4)}
STACK_S_LOD = {"LOD0": (20, 17), "LOD1": (14, 12), "LOD2": (10, 7), "Collider": (8, 4)}
STACK_M_LOD = {"LOD0": (28, 25), "LOD1": (20, 18), "LOD2": (12, 10), "Collider": (10, 5)}
STACK_L_LOD = {"LOD0": (32, 34), "LOD1": (22, 24), "LOD2": (14, 13), "Collider": (10, 6)}
BOULDER_S_LOD = {"LOD0": (10, 8), "LOD1": (7, 6), "LOD2": (5, 4), "Collider": (4, 3)}
BOULDER_M_LOD = {"LOD0": (12, 10), "LOD1": (8, 7), "LOD2": (6, 5), "Collider": (4, 3)}
BOULDER_L_LOD = {"LOD0": (16, 12), "LOD1": (11, 8), "LOD2": (7, 6), "Collider": (5, 4)}
ARCH_LOD = {"LOD0": (44, 24), "LOD1": (32, 17), "LOD2": (20, 11), "Collider": (8, 6)}
BOULDER_OCT = ((1.4, 0.65), (0.7, 0.35))


# --- Wave-worn boulder: unchanged UV sphere with low-frequency radial noise ---
def _boulder(segs, rings, radius, flat, seed):
    verts = []
    rows = []
    for i in range(rings + 1):
        phi = math.pi * i / rings
        sp, cp = math.sin(phi), math.cos(phi)
        if i in (0, rings):
            n = 1.0 + 0.14 * shapes.fbm(0.6, 0.9 * cp, BOULDER_OCT, seed)
            rows.append([len(verts)])
            verts.append((0.0, 0.0, radius * n * cp * flat))
            continue
        row = []
        for j in range(segs):
            a = math.tau * j / segs
            dx, dy, dz = sp * math.cos(a), sp * math.sin(a), cp
            n = 1.0 + 0.14 * shapes.fbm(dx * 1.3 + 0.7 * dz, dy * 1.3 - 0.4 * dz,
                                        BOULDER_OCT, seed)
            row.append(len(verts))
            verts.append((radius * n * dx, radius * n * dy, radius * n * dz * flat))
        rows.append(row)

    faces = []
    top, r1 = rows[0], rows[1]
    for j in range(segs):
        faces.append((top[0], r1[j], r1[(j + 1) % segs]))
    for i in range(1, rings - 1):
        a, b = rows[i], rows[i + 1]
        for j in range(segs):
            nj = (j + 1) % segs
            faces.append((a[j], b[j], b[nj], a[nj]))
    last, bot = rows[-2], rows[-1][0]
    for j in range(segs):
        faces.append((bot, last[(j + 1) % segs], last[j]))

    xs, ys, zs = zip(*verts)
    sink = 0.10 * (max(zs) - min(zs))
    shift = (-(min(xs) + max(xs)) * 0.5, -(min(ys) + max(ys)) * 0.5, -sink - min(zs))
    verts = [(x + shift[0], y + shift[1], z + shift[2]) for x, y, z in verts]
    return verts, faces


def _boulder_factory(size, flat, table):
    def factory(seed):
        def build(lod):
            segs, rings = table[lod]
            return shapes.ok(*_boulder(segs, rings, size * 0.5, flat, seed), True)
        return build
    return factory

# --- Piece table: name, role, LOD0 tri budget, factory(seed) -> build(lod) ---
PIECE_SPECS = (
    ("SM_Shore_Platform_A", "platform", 600, 1200,
     shapes.platform(5.0, 4.0, 0.4, ((-1.4, 0.8, 1.1, 0.35), (1.6, -0.9, 0.9, 0.32)),
                     PLATFORM_LOD)),
    ("SM_Shore_Platform_B", "platform", 600, 1200,
     shapes.platform(3.0, 3.0, 0.4, ((0.5, 0.3, 0.9, 0.30),), PLATFORM_LOD)),
    ("SM_Shore_Platform_C", "platform", 600, 1200,
     shapes.platform(6.0, 3.0, 0.4, ((-2.6, 0.2, 1.0, 0.40), (2.6, -0.3, 0.9, 0.35)),
                     PLATFORM_LOD)),
    ("SM_Shore_RockPool_A", "rock_pool", 800, 1400,
     shapes.platform(3.5, 3.0, 0.75, ((0.0, -0.1, 1.5, 0.55),), ROCKPOOL_LOD)),
    ("SM_Shore_Reef_08_A", "reef", 600, 1500, shapes.reef(REEF_LOD)),
    ("SM_Shore_Reef_08_B", "reef", 600, 1500, shapes.reef(REEF_LOD)),
    ("SM_Shore_Stack_S", "sea_stack", 600, 1000,
     shapes.stack_factory(6.0, 2.0, 0.0, STACK_S_LOD)),
    ("SM_Shore_Stack_M", "sea_stack", 1200, 1800,
     shapes.stack_factory(12.0, 3.0, 0.0, STACK_M_LOD)),
    ("SM_Shore_Stack_L", "sea_stack", 2000, 3000,
     shapes.stack_factory(20.0, 4.5, math.tan(math.radians(4.0)), STACK_L_LOD)),
    ("SM_Shore_Boulder_Round_S", "boulder_round", 120, 250,
     _boulder_factory(0.8, 0.68, BOULDER_S_LOD)),
    ("SM_Shore_Boulder_Round_M", "boulder_round", 180, 350,
     _boulder_factory(1.6, 0.70, BOULDER_M_LOD)),
    ("SM_Shore_Boulder_Round_L", "boulder_round", 300, 500,
     _boulder_factory(3.0, 0.72, BOULDER_L_LOD)),
    ("SM_Shore_Arch", "sea_arch", 2000, 3000, shapes.arch_factory(ARCH_LOD)),
    ("SM_Shore_Shelf_A", "shelf", 500, 1350, shapes.shelf(SHELF_LOD)),
)

STACK_TABLES = {"SM_Shore_Stack_S": STACK_S_LOD, "SM_Shore_Stack_M": STACK_M_LOD,
                "SM_Shore_Stack_L": STACK_L_LOD}


def pieces(seed):
    """-> list of piece dicts, in the fixed PIECE_SPECS order."""
    return [{"name": name, "role": role, "family": "foreshore",
             "build": factory(seed + SEED_BASE + i)}
            for i, (name, role, _lo, _hi, factory) in enumerate(PIECE_SPECS)]


# --- Self-test ---
def _tris(faces):
    return sum(len(f) - 2 for f in faces)


def _volume(verts, faces):
    total = 0.0
    for f in faces:
        a = verts[f[0]]
        for k in range(1, len(f) - 1):
            b, c = verts[f[k]], verts[f[k + 1]]
            total += (a[0] * (b[1] * c[2] - b[2] * c[1])
                      - a[1] * (b[0] * c[2] - b[2] * c[0])
                      + a[2] * (b[0] * c[1] - b[1] * c[0]))
    return total / 6.0


def _closed(faces):
    edges = {}
    for f in faces:
        for k in range(len(f)):
            a, b = f[k], f[(k + 1) % len(f)]
            key = (a, b) if a < b else (b, a)
            edges[key] = edges.get(key, 0) + 1
    return bool(edges) and all(c == 2 for c in edges.values())


def _face_area(vs):
    nx = ny = nz = 0.0
    for i in range(len(vs)):
        x1, y1, z1 = vs[i]
        x2, y2, z2 = vs[(i + 1) % len(vs)]
        nx += (y1 - y2) * (z1 + z2)
        ny += (z1 - z2) * (x1 + x2)
        nz += (x1 - x2) * (y1 + y2)
    return 0.5 * math.sqrt(nx * nx + ny * ny + nz * nz)


def _degenerate(verts, faces):
    for f in faces:
        if len(set(f)) < 3:
            return True
        if _face_area([verts[i] for i in f]) < 1e-9:
            return True
    return False


def _seam_err(verts, xmin, xmax):
    left = sorted((v[1], v[2]) for v in verts if abs(v[0] - xmin) < 1e-6)
    right = sorted((v[1], v[2]) for v in verts if abs(v[0] - xmax) < 1e-6)
    if len(left) != len(right):
        return 1e9
    return max(max(abs(a[0] - b[0]), abs(a[1] - b[1])) for a, b in zip(left, right))


def _newell(vs):
    nx = ny = nz = 0.0
    for i in range(len(vs)):
        x1, y1, z1 = vs[i]
        x2, y2, z2 = vs[(i + 1) % len(vs)]
        nx += (y1 - y2) * (z1 + z2)
        ny += (z1 - z2) * (x1 + x2)
        nz += (x1 - x2) * (y1 + y2)
    return nx, ny, nz


def _rough(verts, faces):
    """Std-dev of vertex-normal z over faces whose own normal z > 0.3 (tops)."""
    acc = [[0.0, 0.0, 0.0] for _ in verts]
    top = []
    for f in faces:
        n = _newell([verts[i] for i in f])
        for i in f:
            acc[i][0] += n[0]
            acc[i][1] += n[1]
            acc[i][2] += n[2]
        if n[2] > 0.3 * math.sqrt(n[0] ** 2 + n[1] ** 2 + n[2] ** 2):
            top.extend(f)
    vals = []
    for i in set(top):
        x, y, z = acc[i]
        ln = math.sqrt(x * x + y * y + z * z)
        if ln > 1e-12:
            vals.append(z / ln)
    if len(vals) < 3:
        return 0.0
    mean = sum(vals) / len(vals)
    return math.sqrt(sum((v - mean) ** 2 for v in vals) / len(vals))


def _irreg(verts, segs, rows):
    """Mean over rings of std(radius) / mean radius around the ring centroid."""
    rel = []
    for k in range(rows):
        ring = verts[k * segs:(k + 1) * segs]
        if len(ring) < 3:
            continue
        c = [sum(v[i] for v in ring) / segs for i in range(3)]
        ds = [math.dist(v, c) for v in ring]
        mean = sum(ds) / len(ds)
        if mean > 1e-9:
            rel.append(math.sqrt(sum((d - mean) ** 2 for d in ds) / len(ds)) / mean)
    return sum(rel) / len(rel) if rel else 0.0


def selftest(seed=4100):
    reasons = []
    for i, (name, role, lo, hi, factory) in enumerate(PIECE_SPECS):
        build = factory(seed + SEED_BASE + i)
        built = {}
        for lod in LODS:
            verts, faces, smooth = build(lod)
            built[lod] = (verts, faces, smooth)
            if smooth != (role == "boulder_round"):
                reasons.append("%s %s smooth=%s" % (name, lod, smooth))
            if len(verts) < 4 or not faces:
                reasons.append("%s %s empty" % (name, lod))
                continue
            if _degenerate(verts, faces):
                reasons.append("%s %s degenerate face" % (name, lod))
            if _volume(verts, faces) <= 0.0:
                reasons.append("%s %s inward normals" % (name, lod))
            xs, ys, zs = zip(*verts)
            if abs((min(xs) + max(xs)) * 0.5) > 1e-6 or abs((min(ys) + max(ys)) * 0.5) > 1e-6:
                reasons.append("%s %s origin not centred" % (name, lod))

        again = build("LOD0")
        if again != built["LOD0"]:
            reasons.append("%s non-deterministic" % name)

        tris = {lod: _tris(built[lod][1]) for lod in LODS}
        verts, faces, _ = built["LOD0"]
        if not (lo <= tris["LOD0"] <= hi):
            reasons.append("%s LOD0 tris %d outside %d-%d" % (name, tris["LOD0"], lo, hi))
        if not 0.40 <= tris["LOD1"] / tris["LOD0"] <= 0.60:
            reasons.append("%s LOD1 ratio %.2f" % (name, tris["LOD1"] / tris["LOD0"]))
        if not 0.15 <= tris["LOD2"] / tris["LOD0"] <= 0.30:
            reasons.append("%s LOD2 ratio %.2f" % (name, tris["LOD2"] / tris["LOD0"]))
        if tris["Collider"] > 0.15 * tris["LOD0"] or tris["Collider"] > 400:
            reasons.append("%s collider tris %d" % (name, tris["Collider"]))

        if role == "reef":
            err = _seam_err(verts, -4.0, 4.0)
            print("REEF_SEAM %s %.2e" % (name, err))
            if err > 1e-5:
                reasons.append("%s reef seam %.2e" % (name, err))

        if role == "sea_stack":
            segs, rows = STACK_TABLES[name]["LOD0"]
            metric = "irreg=%.3f" % _irreg(verts, segs, rows)
            if _irreg(verts, segs, rows) < 0.10:
                reasons.append("%s irreg %.3f" % (name, _irreg(verts, segs, rows)))
        elif role == "sea_arch":
            nseg, nring = ARCH_LOD["LOD0"]
            irr = _irreg(verts, nring, nseg + 1)
            metric = "irreg=%.3f" % irr
            if irr < 0.10:
                reasons.append("%s irreg %.3f" % (name, irr))
        else:
            rgh = _rough(verts, faces)
            metric = "rough=%.3f" % rgh
            if role in ("platform", "rock_pool", "shelf") and rgh < 0.08:
                reasons.append("%s rough %.3f" % (name, rgh))

        xs, ys, zs = zip(*verts)
        print("PIECE %-24s LOD0=%4d LOD1=%4d LOD2=%4d Collider=%3d "
              "dims=%.2fx%.2fx%.2f minZ=%+.4f closed=%s outward=%s %s"
              % (name, tris["LOD0"], tris["LOD1"], tris["LOD2"], tris["Collider"],
                 max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs), min(zs),
                 _closed(faces), _volume(verts, faces) > 0.0, metric))

    if reasons:
        print("SELFTEST FAIL " + "; ".join(reasons))
        raise SystemExit(1)
    print("SELFTEST PASS")

if __name__ == "__main__":
    selftest()
