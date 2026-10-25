"""Reject baked-basecolor texels whose cage ray misses or hits a back-facing / far source face.

MEASURED REASON (`artifacts/fins-basecolor/basecolor-*.json`, 2026-10-26): on Brown_Cowboy_Boots 30.3%
of 501k target-UV samples are bad cage hits (no hit 8.0%, back-facing 3.2%, >3 mm from the nearest
source point 19.3%), and 64.6% of all texels that disagree with the source texture by >10% are bad
hits; the worst examples bake a dark 0.11/0.07/0.07 inner-wall colour over a 0.68/0.49/0.36 source.
Hi_Vis_Pants measures 5.7% bad hits with 45.6% of its disagreements on them (a bright stripe sampled
8.4 mm away over black fabric). The baked colour at those texels equals the source colour AT THE BAD
HIT (d_ray p50 0.067 Boots / 0.024 HiVis), so the bake is the producer, not the source texture.

The fix is deliberately local: bad texels are refilled by a multi-source BFS from the nearest GOOD
baked texel, the same nearest-colour fill `pad_baked_textures.py` uses (repeated averaging decays
brightness). It is OFF by default (`QR_BASECOLOR_GUARD=on` opts in) because it must be opted in per
row after its before/after render is read; a garment whose bad-hit share is under 5% is left exactly
as baked.

Pipeline: called by `qr_bake_textures.py` immediately after the basecolor channel bakes.
"""
import collections
import os

import bmesh
import bpy
import numpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

CAGE_FRACTION = 0.02
TOL_M = 0.003
SAMPLE_STEP = 4
MIN_BAD_SHARE = 0.05


def _world_bm(obj):
    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bm.transform(obj.matrix_world)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    return bm


def _bary(point, tri):
    a, b, c = tri
    v0, v1, v2 = b - a, c - a, point - a
    den = v0.x * v1.y - v1.x * v0.y
    if abs(den) < 1e-20:
        return None
    u = (v2.x * v1.y - v1.x * v2.y) / den
    v = (v0.x * v2.y - v2.x * v0.y) / den
    return (1.0 - u - v, u, v)


def _hit_class(tree, point, normal, cage, tol):
    hit = tree.ray_cast(point + normal * cage, -normal, cage * 2.0)
    if hit[0] is None:
        return "none"
    loc, hn, _idx, _dist = hit
    nearest = tree.find_nearest(point)
    near = nearest[0] if nearest and nearest[0] is not None else None
    if hn.dot(normal) < 0.0:
        return "backface"
    if near is not None and (loc - near).length > tol:
        return "far"
    return "good"


def _bad_mask(tb, tree, width, height, cage, tol, step):
    covered = bytearray(width * height)
    bad = bytearray(width * height)
    for tri in tb.faces:
        uvs = [loop[tb.loops.layers.uv.active].uv for loop in tri.loops]
        xs, ys = [uv.x for uv in uvs], [uv.y for uv in uvs]
        x0, x1 = int(min(xs) * width), int(max(xs) * width) + 1
        y0, y1 = int(min(ys) * height), int(max(ys) * height) + 1
        if (x1 - x0) * (y1 - y0) > 200000:
            continue
        flat = [Vector((uv.x, uv.y, 0.0)) for uv in uvs]
        for yi in range(max(0, y0), min(height, y1), step):
            for xi in range(max(0, x0), min(width, x1), step):
                weights = _bary(Vector(((xi + 0.5) / width, (yi + 0.5) / height, 0.0)), flat)
                if weights is None or min(weights) < 0.0:
                    continue
                point = (tri.verts[0].co * weights[0] + tri.verts[1].co * weights[1]
                         + tri.verts[2].co * weights[2])
                kind = _hit_class(tree, point, tri.normal.copy(), cage, tol)
                for by in range(yi, min(height, yi + step)):
                    row = by * width
                    for bx in range(xi, min(width, xi + step)):
                        covered[row + bx] = 1
                        if kind != "good":
                            bad[row + bx] = 1
    return covered, bad


def _refill(px, width, height, covered, bad):
    """Multi-source BFS: each bad texel copies the nearest good baked texel's colour."""
    queue = collections.deque()
    seen = bytearray(width * height)
    flat = px.reshape(-1, 4)
    for index in range(width * height):
        if covered[index] and not bad[index]:
            seen[index] = 1
            queue.append(index)
    filled = 0
    neighbours = (-1, 1, -width, width)
    while queue:
        index = queue.popleft()
        y, x = divmod(index, width)
        for offset in neighbours:
            nxt = index + offset
            if nxt < 0 or nxt >= width * height or seen[nxt]:
                continue
            nx = nxt % width
            if abs(nx - x) > 1:
                continue
            if not bad[nxt]:
                continue
            flat[nxt] = flat[index]
            seen[nxt] = 1
            filled += 1
            queue.append(nxt)
    return filled


def guard(target, source, image, tol=TOL_M, step=SAMPLE_STEP, min_share=MIN_BAD_SHARE, log=print):
    """Repair bad cage-hit texels in `image`; return a report. No-op under the measured gate."""
    tb = _world_bm(target)
    sb = _world_bm(source)
    bmesh.ops.triangulate(tb, faces=tb.faces[:])
    tb.faces.ensure_lookup_table()
    tree = BVHTree.FromBMesh(sb)
    lo = Vector((min(v.co.x for v in tb.verts), min(v.co.y for v in tb.verts), min(v.co.z for v in tb.verts)))
    hi = Vector((max(v.co.x for v in tb.verts), max(v.co.y for v in tb.verts), max(v.co.z for v in tb.verts)))
    cage = max(hi - lo) * CAGE_FRACTION
    width, height = image.size
    report = {"image": image.name, "cage": round(cage, 6), "step": step}
    covered, bad = _bad_mask(tb, tree, width, height, cage, tol, step)
    covered_count = sum(covered)
    bad_count = sum(bad)
    report.update({"covered": covered_count, "bad": bad_count,
                   "bad_share": round(bad_count / covered_count, 4) if covered_count else None})
    tb.free()
    sb.free()
    if not covered_count or bad_count / covered_count < min_share:
        log("BASECOLOR_GUARD skip bad_share=%s gate=%.2f" % (report["bad_share"], min_share))
        return report
    px = numpy.empty(len(image.pixels), dtype=numpy.float32)
    image.pixels.foreach_get(px)
    report["filled"] = _refill(px, width, height, covered, bad)
    image.pixels.foreach_set(px)
    image.update()
    log("BASECOLOR_GUARD refilled=%d of %d bad texels (%.1f%% of covered)"
        % (report["filled"], bad_count, 100.0 * bad_count / covered_count))
    return report
