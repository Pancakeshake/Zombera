"""Coverage by ray: for each head vertex, does the helmet shell lie OUTSIDE it along the body normal?

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/probe_ray_cover.py -- --tag M

This is the test a nearest-point sign cannot make on an OPEN shell. A body point is covered when a ray
from just outside the skin, along the skin normal, hits the helmet in front of it. The hit distance is
the real padding at that point. A point that pokes through the helmet has no such hit.
"""

import sys

import bpy
import numpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, r"A:\Zombera\AgentScripts\helmet")
import helmet_geom as hg  # noqa: E402

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
if "--tag" in args:
    tag = args[args.index("--tag") + 1]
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
helmet_pts, helmet_polys = hg.mesh_points(helmet)
body_bvh = BVHTree.FromPolygons([tuple(q) for q in body_pts], body_polys, all_triangles=False)
helmet_bvh = BVHTree.FromPolygons([tuple(q) for q in helmet_pts], helmet_polys, all_triangles=False)

# World-space normals.
nm = body.matrix_world.to_3x3().inverted().transposed()
normals = [(nm @ v.normal).normalized() for v in body.data.vertices]

body_local = [hg.local_point(q, frame) for q in body_pts]
must = [i for i, q in enumerate(body_local)
        if q.z >= -0.015 and abs(q.x) <= 0.125 and -0.11 <= q.y <= 0.18]


def pct(v, q):
    return float(numpy.percentile(numpy.asarray(v), q)) if v else 0.0


def cover(i):
    p = body_pts[i]
    n = normals[i]
    hit = helmet_bvh.ray_cast(p + n * 0.0005, n, 0.6)
    if hit[0] is None:
        return None
    return hit[3]


rows = []
for i in must:
    d = cover(i)
    q = body_local[i]
    rows.append((i, d, q.x, q.y, q.z))
missing = [r for r in rows if r[1] is None or r[1] <= 0.001]
print("COVER total %d covered %d missing %d" % (len(rows), len(rows) - len(missing), len(missing)))
for label, test in (
        ("crown", lambda x, y, z: z >= 0.06),
        ("face", lambda x, y, z: z >= -0.03 and z <= 0.10 and y >= 0.05),
        ("sides", lambda x, y, z: abs(x) >= 0.075 and 0.0 <= z <= 0.10),
        ("nape", lambda x, y, z: y <= -0.05 and -0.07 <= z <= 0.04),
        ("lower", lambda x, y, z: z < 0.0)):
    sel = [r for r in rows if test(r[2], r[3], r[4])]
    vals = [r[1] for r in sel if r[1] is not None]
    miss = [r for r in sel if r[1] is None or r[1] <= 0.001]
    print("COVER %-6s n=%3d missing=%3d gap median %.4f p95 %.4f max %.4f"
          % (label, len(sel), len(miss), pct(vals, 50), pct(vals, 95), max(vals) if vals else 0.0))
    for r in sorted(miss, key=lambda t: (t[3], t[2]))[:6]:
        print("   MISS local (%+.3f,%+.3f,%+.3f) d %s" % (r[2], r[3], r[4], "none" if r[1] is None else "%.4f" % r[1]))

# Helmet vertices inside the body (rim cutting into the neck).
pen = []
for q in helmet_pts:
    loc, nor, _i, _d = body_bvh.find_nearest(q, 0.6)
    if loc is not None:
        d = (q - loc).dot(nor)
        if d < -0.002:
            pen.append(d)
print("PENETRATION helmet-inside-body %d worst %.4f" % (len(pen), min(pen) if pen else 0.0))
