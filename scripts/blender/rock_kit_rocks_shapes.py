"""Shared bmesh helpers for the inland rock kit (rock_kit_rocks.py).

Deterministic jittered-hull and placement maths, kept out of the piece module so
that module stays under the 500-line contract.
"""

import math
import random

import bmesh
import bmesh.types
from mathutils import Matrix, Vector

GOLDEN_ANGLE = math.pi * (3.0 - math.sqrt(5.0))
BEVEL_FRACTION = 0.022
CONCAVE_DEPTH = (0.04, 0.14)


def _hash01(ix, iy, seed):
    h = (ix * 374761393 + iy * 668265263 + seed * 1442695041) & 0xFFFFFFFF
    h = ((h ^ (h >> 13)) * 1274126177) & 0xFFFFFFFF
    return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216.0


def _vnoise(x, y, seed):
    x0, y0 = math.floor(x), math.floor(y)
    fx, fy = x - x0, y - y0
    fx, fy = fx * fx * (3.0 - 2.0 * fx), fy * fy * (3.0 - 2.0 * fy)
    a = _hash01(x0, y0, seed) + (_hash01(x0 + 1, y0, seed) - _hash01(x0, y0, seed)) * fx
    b = (_hash01(x0, y0 + 1, seed)
         + (_hash01(x0 + 1, y0 + 1, seed) - _hash01(x0, y0 + 1, seed)) * fx)
    return (a + (b - a) * fy) * 2.0 - 1.0


def _fibonacci_points(rng, count, style, taper):
    pts = []
    for i in range(count):
        z = 1.0 - 2.0 * (i + 0.5) / count
        radial = math.sqrt(max(0.0, 1.0 - z * z))
        a = i * GOLDEN_ANGLE + rng.uniform(-0.35, 0.35)
        d = Vector((radial * math.cos(a), radial * math.sin(a), z))
        d += Vector((rng.uniform(-0.12, 0.12), rng.uniform(-0.12, 0.12), rng.uniform(-0.12, 0.12)))
        d.normalize()
        r = 1.0 + rng.uniform(-0.22, 0.12)
        shrink = 1.0 - taper * (d.z + 1.0) * 0.5
        pts.append(Vector((d.x * r * style[0] * shrink, d.y * r * style[1] * shrink, d.z * r * style[2])))
    return pts


def _cleanup_hull(bm, hull):
    unique = {}
    for el in list(hull.get("geom_unused", [])) + list(hull.get("geom_interior", [])):
        unique[id(el)] = el
    verts = [e for e in unique.values() if isinstance(e, bmesh.types.BMVert) and e.is_valid]
    if verts:
        bmesh.ops.delete(bm, geom=verts, context="VERTS")
    holes = [f for f in hull.get("geom_holes", []) if getattr(f, "is_valid", False)]
    if holes:
        bmesh.ops.delete(bm, geom=holes, context="FACES")


def _dims(bm):
    xs = [v.co.x for v in bm.verts]
    ys = [v.co.y for v in bm.verts]
    zs = [v.co.z for v in bm.verts]
    return (max(xs) - min(xs), max(ys) - min(ys), max(zs) - min(zs))


def _hull(seed, count, style, segments, taper=0.0, concave=0.45, tilt=0.0):
    rng = random.Random(seed)
    bm = bmesh.new()
    for p in _fibonacci_points(rng, count, style, taper):
        bm.verts.new(p)
    bm.verts.ensure_lookup_table()
    _cleanup_hull(bm, bmesh.ops.convex_hull(bm, input=list(bm.verts), use_existing_faces=False))
    for v in bm.verts:
        if rng.random() < concave:
            v.co *= 1.0 - rng.uniform(*CONCAVE_DEPTH)
    if tilt:
        bm.transform(Matrix.Rotation(math.radians(rng.uniform(-tilt, tilt)), 4, "X"))
        bm.transform(Matrix.Rotation(math.radians(rng.uniform(-tilt, tilt)), 4, "Y"))
    if segments:
        bmesh.ops.bevel(bm, geom=list(bm.edges) + list(bm.verts), offset=max(_dims(bm)) * BEVEL_FRACTION,
                        offset_type="OFFSET", segments=segments, profile=0.5, affect="EDGES", clamp_overlap=True)
    bmesh.ops.triangulate(bm, faces=list(bm.faces))
    return bm


def _append(dst, src, matrix):
    vmap = {}
    for v in src.verts:
        vmap[v] = dst.verts.new(matrix @ v.co)
    dst.verts.ensure_lookup_table()
    for f in src.faces:
        try:
            dst.faces.new([vmap[v] for v in f.verts])
        except ValueError:
            pass  # duplicate face where parts overlap; harmless


def _sink_xy(bm, sink):
    """Origin at XY bbox centre; ground plane z=0; min z = -sink."""
    xs = [v.co.x for v in bm.verts]
    ys = [v.co.y for v in bm.verts]
    cx, cy = (min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5
    zmin = min(v.co.z for v in bm.verts)
    for v in bm.verts:
        v.co = Vector((v.co.x - cx, v.co.y - cy, v.co.z - zmin - sink))


def _fit_uniform(bm, target, sink_fraction):
    factor = target / (max(_dims(bm)) or 1.0)
    bmesh.ops.scale(bm, vec=Vector((factor, factor, factor)), verts=list(bm.verts))
    _sink_xy(bm, _dims(bm)[2] * sink_fraction)


def _fit_box(bm, size, sink):
    d = _dims(bm)
    xs = [v.co.x for v in bm.verts]
    ys = [v.co.y for v in bm.verts]
    cx, cy = (min(xs) + max(xs)) * 0.5, (min(ys) + max(ys)) * 0.5
    for v in bm.verts:
        v.co = Vector(((v.co.x - cx) * size[0] / d[0], (v.co.y - cy) * size[1] / d[1], v.co.z * size[2] / d[2]))
    _sink_xy(bm, sink)


def _canonical(verts, faces):
    order = sorted(range(len(verts)), key=lambda i: tuple(verts[i]))
    remap = {old: new for new, old in enumerate(order)}
    out = []
    for f in faces:
        f = tuple(remap[i] for i in f)
        k = f.index(min(f))
        out.append(f[k:] + f[:k])
    return [verts[i] for i in order], sorted(out)


def _result(bm, smooth):
    bmesh.ops.triangulate(bm, faces=list(bm.faces))
    bmesh.ops.recalc_face_normals(bm, faces=list(bm.faces))
    bm.verts.index_update()
    verts = [(v.co.x, v.co.y, v.co.z) for v in bm.verts]
    faces = [tuple(v.index for v in f.verts) for f in bm.faces]
    bm.free()
    verts, faces = _canonical(verts, faces)
    return verts, faces, smooth
