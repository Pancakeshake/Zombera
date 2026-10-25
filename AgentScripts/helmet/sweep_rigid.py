"""Sweep rigid helmet seats (scale, pitch, shift) against the ray-coverage fit metric.

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/sweep_rigid.py -- \
        --tag M --out clothes-fit/helmet/rigid-M.json

Coverage is measured the only way that is well-posed on an OPEN shell: a ray from just outside the skin,
along the skin normal, must hit the helmet. `missing` is a head point with no helmet in front of it;
`penetration` is a helmet vertex inside the body. A candidate with zero of both and tight crown/nape gaps
is the target; the score only orders what is left.
"""

import argparse
import json
import math
import sys

import bpy
import numpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\AgentScripts\helmet")
import helmet_geom as hg  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--tag", default="M")
p.add_argument("--out", default="")
p.add_argument("--top", type=int, default=30)
p.add_argument("--s-min", type=float, default=0.96)
p.add_argument("--s-max", type=float, default=1.02)
p.add_argument("--s-step", type=float, default=0.01)
p.add_argument("--pitch-min", type=float, default=0.0)
p.add_argument("--pitch-max", type=float, default=10.0)
p.add_argument("--pitch-step", type=float, default=1.0)
p.add_argument("--dy-min", type=float, default=-0.030)
p.add_argument("--dy-max", type=float, default=0.000)
p.add_argument("--dy-step", type=float, default=0.005)
p.add_argument("--dz-min", type=float, default=0.000)
p.add_argument("--dz-max", type=float, default=0.015)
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
helmet_pts, _ = hg.mesh_points(helmet)
body_bvh = BVHTree.FromPolygons([tuple(q) for q in body_pts], body_polys,
                                all_triangles=False, epsilon=0.0)

nm = body.matrix_world.to_3x3().inverted().transposed()
body_normals = [(nm @ v.normal).normalized() for v in body.data.vertices]
body_local = [hg.local_point(q, frame) for q in body_pts]
origin = frame["origin"]

must = []
for i, q in enumerate(body_local):
    radial = (body_pts[i] - origin).normalized()
    if q.z < -0.015 or abs(q.x) > 0.125 or q.y < -0.11 or q.y > 0.18:
        continue
    if body_normals[i].dot(radial) < 0.15:
        continue
    must.append(i)
crown = [i for i in must if body_local[i].z >= 0.06]
face = [i for i in must if -0.03 <= body_local[i].z <= 0.10 and body_local[i].y >= 0.05]
sides = [i for i in must if abs(body_local[i].x) >= 0.075 and 0.0 <= body_local[i].z <= 0.10]
nape = [i for i in must if body_local[i].y <= -0.05 and -0.07 <= body_local[i].z <= 0.04]
print("COUNTS must %d crown %d face %d sides %d nape %d" % (len(must), len(crown), len(face), len(sides), len(nape)))

helmet_local = numpy.array([[q.x, q.y, q.z] for q in (hg.local_point(w, frame) for w in helmet_pts)],
                           dtype=numpy.float64)


def pct(values, q):
    return float(numpy.percentile(numpy.asarray(values), q)) if values else 0.0


def transform(s, pitch_deg, dy, dz):
    a = math.radians(pitch_deg)
    ca, sa = math.cos(a), math.sin(a)
    out = helmet_local.copy()
    out[:, 0] *= s
    out[:, 1] *= s
    out[:, 2] *= s
    y = out[:, 1] * ca - out[:, 2] * sa
    z = out[:, 1] * sa + out[:, 2] * ca
    out[:, 1] = y + dy
    out[:, 2] = z + dz
    return [hg.world_point(Vector(q), frame) for q in out]


def evaluate(s, pitch, dy, dz):
    world = transform(s, pitch, dy, dz)
    bvh = BVHTree.FromPolygons([tuple(q) for q in world], [tuple(pl.vertices) for pl in helmet.data.polygons],
                               all_triangles=False, epsilon=0.0)
    hits = {}
    for i in must:
        hit = bvh.ray_cast(body_pts[i] + body_normals[i] * 0.0005, body_normals[i], 0.6)
        hits[i] = None if hit[0] is None else hit[3]
    missing = [i for i in must if hits[i] is None or hits[i] <= 0.001]
    pen = []
    for q in world:
        loc, nor, _i, _d = body_bvh.find_nearest(q, 0.6)
        if loc is not None:
            d = (q - loc).dot(nor)
            if d < -0.002:
                pen.append(d)

    def gaps(ids):
        return [hits[i] for i in ids if hits[i] is not None and hits[i] > 0.001]

    cg, fg, sg, ng = gaps(crown), gaps(face), gaps(sides), gaps(nape)
    return dict(s=s, pitch=pitch, dy=dy, dz=dz,
                missing=len(missing), missing_ids=missing,
                pen=len(pen), pen_worst=min(pen) if pen else 0.0,
                crown=dict(median=pct(cg, 50), p95=pct(cg, 95), min=min(cg) if cg else 0.0),
                face=dict(median=pct(fg, 50), p95=pct(fg, 95), min=min(fg) if fg else 0.0),
                sides=dict(median=pct(sg, 50), p95=pct(sg, 95), min=min(sg) if sg else 0.0),
                nape=dict(median=pct(ng, 50), p95=pct(ng, 95), min=min(ng) if ng else 0.0))


def score(r):
    # Exposed head points and body penetration are hard faults. Below that, prefer a crown/nape gap in
    # the padding band rather than "as tight as possible" - a 2 mm gap is contact, not a fit.
    def band(value, lo, hi):
        mid, half = 0.5 * (lo + hi), 0.5 * (hi - lo)
        return abs(value - mid) / max(half, 1e-6)

    return (r["missing"] * 10.0 + r["pen"] * 0.5
            + 0.4 * band(r["crown"]["median"], 0.008, 0.018)
            + 0.3 * band(r["nape"]["median"], 0.005, 0.018)
            + 0.2 * band(r["face"]["median"], 0.012, 0.030)
            + 0.1 * band(r["sides"]["median"], 0.008, 0.020))


rows = []
s = opts.s_min
while s <= opts.s_max + 1e-9:
    pitch = opts.pitch_min
    while pitch <= opts.pitch_max + 1e-9:
        dy = opts.dy_min
        while dy <= opts.dy_max + 1e-9:
            dz = opts.dz_min
            while dz <= opts.dz_max + 1e-9:
                rows.append(evaluate(s, pitch, dy, dz))
                dz += opts.dz_step
            dy += opts.dy_step
        pitch += opts.pitch_step
    s += opts.s_step

rows.sort(key=score)
print("RIGID %d candidates" % len(rows))
for r in rows[:opts.top]:
    print("RIGID s %.2f pitch %4.1f dy %+.3f dz %+.3f | missing %2d pen %2d (%+.4f) | "
          "crown %.4f nape %.4f face %.4f side %.4f"
          % (r["s"], r["pitch"], r["dy"], r["dz"], r["missing"], r["pen"], r["pen_worst"],
             r["crown"]["median"], r["nape"]["median"], r["face"]["median"], r["sides"]["median"]))
clean = [r for r in rows if r["missing"] == 0 and r["pen"] == 0]
clean.sort(key=score)
print("CLEAN %d" % len(clean))
for r in clean[:opts.top]:
    print("CLEAN s %.2f pitch %4.1f dy %+.3f dz %+.3f | crown %.4f nape %.4f face %.4f side %.4f"
          % (r["s"], r["pitch"], r["dy"], r["dz"], r["crown"]["median"], r["nape"]["median"],
             r["face"]["median"], r["sides"]["median"]))
if opts.out:
    with open(opts.out, "w", encoding="utf-8") as handle:
        json.dump({"tag": tag, "rows": rows[:300]}, handle, indent=1)
    print("WROTE %s" % opts.out)
