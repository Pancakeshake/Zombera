"""Sweep a rigid head-frame transform of the fitted SWAT helmet and report the fit it produces.

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/sweep_helmet_fit.py -- \
        --tag M --out clothes-fit/helmet/sweep-M.txt

The helmet is an open shell, so "is the head inside it" is measured against a CLOSED copy (boundary loops
filled in memory). Two hard numbers per candidate:

  outside   body vertices that should be covered but sit outside the closed helmet
  inside    helmet vertices that sit inside the body (the rim cutting into the nape)

A candidate with either non-zero is not a fit, however good its average gap looks. Among the candidates
with zero, the gap targets are crown 8-18 mm, face 15-35 mm, sides 8-20 mm, and the score prefers the
middle of those bands.
"""

import argparse
import json
import sys

import bpy
import numpy
from mathutils import Vector

sys.path.insert(0, r"A:\Zombera\AgentScripts\helmet")
import helmet_geom as hg  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--tag", default="M")
p.add_argument("--out", default="")
p.add_argument("--top", type=int, default=25)
p.add_argument("--s-min", type=float, default=0.86)
p.add_argument("--s-max", type=float, default=1.0)
p.add_argument("--s-step", type=float, default=0.01)
p.add_argument("--dy-min", type=float, default=-0.03)
p.add_argument("--dy-max", type=float, default=0.02)
p.add_argument("--dy-step", type=float, default=0.005)
p.add_argument("--dz-min", type=float, default=-0.01)
p.add_argument("--dz-max", type=float, default=0.03)
p.add_argument("--dz-step", type=float, default=0.005)
opts = p.parse_args(args)

tag = opts.tag
BODY = "UMA_Human_Male" if tag == "M" else "UMA_Human_Female"
HELMET = "Swat Helmet_%s" % tag
RIG = "Hips" if tag == "M" else "Hips_Female"

body = bpy.data.objects[BODY]
helmet = bpy.data.objects[HELMET]
rig = bpy.data.objects[RIG]
for pose_bone in rig.pose.bones:
    pose_bone.matrix_basis.identity()
bpy.context.view_layer.update()

frame = hg.head_frame(rig)
body_pts, body_polys = hg.mesh_points(body)
helmet_pts, _helmet_polys = hg.mesh_points(helmet)
body_bvh = hg.BVHTree.FromPolygons([tuple(q) for q in body_pts], body_polys,
                                   all_triangles=False, epsilon=0.0)
closed_pts, closed_polys, _closed_bvh, added = hg.closed_shell(helmet)
print("SHELL open faces %d closed faces %d added %d" % (len(helmet.data.polygons), len(closed_polys), added))

# Test points in head-local coordinates.
body_local = [hg.local_point(q, frame) for q in body_pts]
must = [i for i, q in enumerate(body_local)
        if q.z >= -0.015 and abs(q.x) <= 0.125 and -0.11 <= q.y <= 0.18]
crown = [i for i, q in enumerate(body_local) if q.z >= 0.06 and abs(q.x) <= 0.12]
face = [i for i, q in enumerate(body_local) if q.z >= -0.03 and q.z <= 0.10 and q.y >= 0.05]
sides = [i for i, q in enumerate(body_local) if abs(q.x) >= 0.075 and 0.0 <= q.z <= 0.10]
nape = [i for i, q in enumerate(body_local) if q.y <= -0.05 and -0.07 <= q.z <= 0.04]
print("COUNTS must %d crown %d face %d sides %d nape %d" % (len(must), len(crown), len(face), len(sides), len(nape)))

helmet_local = [hg.local_point(q, frame) for q in helmet_pts]
helmet_v = numpy.array([[q.x, q.y, q.z] for q in helmet_local], dtype=numpy.float64)

# Symmetry about the head's centre line is a property of the helmet's shape, not of a uniform scale or
# translation, so measure it once instead of once per candidate (587^2 nearest searches each time).
_base_mirror = [min((Vector((-q.x, q.y, q.z)) - o).length for o in helmet_local) for q in helmet_local]
MIRROR_MEDIAN = float(numpy.percentile(_base_mirror, 50))
MIRROR_P95 = float(numpy.percentile(_base_mirror, 95))


def pct(values, q):
    return float(numpy.percentile(numpy.asarray(values), q)) if values else 0.0


def evaluate(s, dy, dz):
    local = helmet_v.copy()
    local[:, 0] *= s
    local[:, 1] = local[:, 1] * s + dy
    local[:, 2] = local[:, 2] * s + dz
    world = [hg.world_point(Vector(q), frame) for q in local]
    # A closed BVH is needed for the inside test; transform the closed points (same connectivity),
    # which is cheaper than filling the loops again for every candidate.
    closed_world = []
    for q in closed_pts:
        lq = hg.local_point(q, frame)
        closed_world.append(hg.world_point(Vector((lq.x * s, lq.y * s + dy, lq.z * s + dz)), frame))
    inside_bvh = hg.BVHTree.FromPolygons([tuple(q) for q in closed_world], closed_polys,
                                         all_triangles=False, epsilon=0.0)

    out_vals = []
    for i in must:
        d = hg.signed(inside_bvh, body_pts[i])
        if d is not None and d > 0.002:
            out_vals.append(d)
    pen_vals = []
    for q in world:
        d = hg.signed(body_bvh, q)
        if d is not None and d < -0.002:
            pen_vals.append(d)

    def gaps(ids):
        vals = []
        for i in ids:
            d = hg.distance(inside_bvh, body_pts[i])
            if d is not None:
                vals.append(d)
        return vals

    crown_g = gaps(crown)
    face_g = gaps(face)
    side_g = gaps(sides)
    nape_g = gaps(nape)
    return dict(
        s=s, dy=dy, dz=dz,
        outside=len(out_vals), outside_worst=max(out_vals) if out_vals else 0.0,
        inside=len(pen_vals), inside_worst=min(pen_vals) if pen_vals else 0.0,
        crown=dict(median=pct(crown_g, 50), p95=pct(crown_g, 95), max=max(crown_g) if crown_g else 0.0),
        face=dict(median=pct(face_g, 50), p95=pct(face_g, 95), max=max(face_g) if face_g else 0.0),
        sides=dict(median=pct(side_g, 50), p95=pct(side_g, 95), max=max(side_g) if side_g else 0.0),
        nape=dict(median=pct(nape_g, 50), p95=pct(nape_g, 95), max=max(nape_g) if nape_g else 0.0),
        mirror=dict(median=MIRROR_MEDIAN, p95=MIRROR_P95),
    )


def score(r):
    # Every candidate with an exposed head point is disqualified; the penalty is huge but finite so the
    # output still orders the imperfect ones by how close they came.
    bad = r["outside"] * 1.0 + r["inside"] * 0.4
    # Distance from the middle of the target band, normalised by the band half-width.
    def band(value, lo, hi):
        mid = 0.5 * (lo + hi)
        half = 0.5 * (hi - lo)
        return abs(value - mid) / max(half, 1e-6)

    gap = (0.35 * band(r["crown"]["median"], 0.008, 0.018)
           + 0.30 * band(r["face"]["median"], 0.015, 0.035)
           + 0.20 * band(r["sides"]["median"], 0.008, 0.020)
           + 0.15 * band(r["nape"]["median"], 0.005, 0.020))
    return bad * 10.0 + gap + 0.02 * r["mirror"]["p95"] / 0.005


rows = []
s = opts.s_min
while s <= opts.s_max + 1e-9:
    dy = opts.dy_min
    while dy <= opts.dy_max + 1e-9:
        dz = opts.dz_min
        while dz <= opts.dz_max + 1e-9:
            rows.append(evaluate(s, dy, dz))
            dz += opts.dz_step
        dy += opts.dy_step
    s += opts.s_step

rows.sort(key=score)
print("SWEEP %d candidates" % len(rows))
for r in rows[:opts.top]:
    print("SWEEP s %.2f dy %+.3f dz %+.3f | outside %3d worst %+.4f | inside %3d worst %+.4f | "
          "crown %.4f face %.4f side %.4f nape %.4f | mirror %.4f"
          % (r["s"], r["dy"], r["dz"], r["outside"], r["outside_worst"], r["inside"], r["inside_worst"],
             r["crown"]["median"], r["face"]["median"], r["sides"]["median"], r["nape"]["median"],
             r["mirror"]["p95"]))

# Also report the best candidate with ZERO outside and ZERO inside, if any, because that is the only
# class that is a fit at all.
clean = [r for r in rows if r["outside"] == 0 and r["inside"] == 0]
clean.sort(key=score)
print("CLEAN %d" % len(clean))
for r in clean[:opts.top]:
    print("CLEAN s %.2f dy %+.3f dz %+.3f | crown %.4f face %.4f side %.4f nape %.4f | mirror %.4f"
          % (r["s"], r["dy"], r["dz"], r["crown"]["median"], r["face"]["median"], r["sides"]["median"],
             r["nape"]["median"], r["mirror"]["p95"]))

if opts.out:
    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump({"tag": tag, "rows": rows[:200]}, handle, indent=1)
    print("WROTE %s" % opts.out)
