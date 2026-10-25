"""Measure a fitted SWAT helmet against the head it is worn on, region by region. READ-ONLY.

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/probe_helmet_fit.py -- \
        --tag M --json clothes-fit/helmet/probe-M.json

Why this exists. The fit's own stand-off check reports ONE median for the whole shell. On `Swat Helmet`
that is ~31 mm and passes a 60 mm allowance, but a helmet is judged by different questions:

  * is the CROWN sitting on the skull (padding gap), or perched / sunk?
  * is any part of the SKULL or FACE outside the helmet (exposed skin)?
  * does the helmet penetrate the head / neck?
  * is it left/right symmetric and centred on the face?
  * is the mask front at the face, or floating forward?

The fit reports none of those separately, so this probe splits them. It uses raw mesh data (the fit bakes
object transforms and leaves the rig at rest), so no armature evaluation is involved.
"""

import argparse
import json
import sys

import bpy
import numpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--tag", default="M")
p.add_argument("--body", default="")
p.add_argument("--helmet", default="")
p.add_argument("--rig", default="")
p.add_argument("--json", default="")
opts = p.parse_args(args)

BODY = opts.body or ("UMA_Human_Male" if opts.tag == "M" else "UMA_Human_Female")
HELMET = opts.helmet or ("Swat Helmet_%s" % opts.tag)
RIG = opts.rig or ("Hips" if opts.tag == "M" else "Hips_Female")


def world_points(obj):
    mw = obj.matrix_world
    return [mw @ v.co for v in obj.data.vertices], [tuple(ply.vertices) for ply in obj.data.polygons]


def bvh_of(points, polys):
    return BVHTree.FromPolygons([tuple(q) for q in points], polys, all_triangles=False, epsilon=0.0)


def pct(values, q):
    if not values:
        return 0.0
    arr = numpy.asarray(values, dtype=numpy.float64)
    return float(numpy.percentile(arr, q))


def stats(values):
    if not values:
        return dict(n=0)
    arr = numpy.asarray(values, dtype=numpy.float64)
    return dict(n=int(arr.size), min=float(arr.min()), p1=float(numpy.percentile(arr, 1)),
                p5=float(numpy.percentile(arr, 5)), median=float(numpy.percentile(arr, 50)),
                p95=float(numpy.percentile(arr, 95)), max=float(arr.max()), mean=float(arr.mean()))


def signed_to(bvh, point):
    loc, normal, _index, _dist = bvh.find_nearest(point, 1.0)
    if loc is None:
        return None
    return (point - loc).dot(normal)


body = bpy.data.objects[BODY]
helmet = bpy.data.objects[HELMET]
rig = bpy.data.objects[RIG]

# Rest pose only: the fit restores it, but a probe must not silently measure a posed rig.
for pose_bone in rig.pose.bones:
    pose_bone.matrix_basis.identity()
bpy.context.view_layer.update()

body_pts, body_polys = world_points(body)
helmet_pts, helmet_polys = world_points(helmet)
body_bvh = bvh_of(body_pts, body_polys)
helmet_bvh = bvh_of(helmet_pts, helmet_polys)

mw = rig.matrix_world
bones = rig.data.bones


def bone_head(name):
    b = bones.get(name)
    return (mw @ b.head_local) if b is not None else None


def bone_tail(name):
    b = bones.get(name)
    return (mw @ b.tail_local) if b is not None else None


head_h, head_t = bone_head("Head"), bone_tail("Head")
neck_h = bone_head("Neck")
eye_l, eye_r = bone_head("LeftEye"), bone_head("RightEye")
ear_l, ear_r = bone_head("LeftEar"), bone_head("RightEar")
mandible = bone_head("Mandible") or bone_head("Jaw")

head_up = (head_t - head_h).normalized()
# The project's bodies face -Y. Confirm it from the eyes: the eye line is across the face, and the
# head-up x eye-line cross product gives the facing direction.
eye_axis = (eye_l - eye_r).normalized()
forward = head_up.cross(eye_axis).normalized()
if forward.y > 0.0:
    forward = -forward
right = eye_axis.copy()
if right.x < 0.0:
    right = -right

# Skull = body above the Head bone's own head (the fit uses exactly this definition).
skull = [q for q in body_pts if q.z >= head_h.z]
se = [min(q.x for q in skull), max(q.x for q in skull), min(q.y for q in skull),
      max(q.y for q in skull), min(q.z for q in skull), max(q.z for q in skull)]
he = [min(q.x for q in helmet_pts), max(q.x for q in helmet_pts), min(q.y for q in helmet_pts),
      max(q.y for q in helmet_pts), min(q.z for q in helmet_pts), max(q.z for q in helmet_pts)]
head_cx, head_cy = (se[0] + se[1]) / 2.0, (se[2] + se[3]) / 2.0
head_cz = se[5]

# The helmet's crown centroid, exactly as place_hat defines it (upper 45% of its own height).
crown_cut = he[4] + 0.45 * (he[5] - he[4])
crown = [q for q in helmet_pts if q.z >= crown_cut] or helmet_pts
crown_cx = sum(q.x for q in crown) / len(crown)
crown_cy = sum(q.y for q in crown) / len(crown)

helmet_signed = [d for d in (signed_to(body_bvh, q) for q in helmet_pts) if d is not None]
inside_body = [d for d in helmet_signed if d < -0.002]

# Every skull point relative to the helmet: negative = inside (covered), positive = outside (exposed).
skull_signed = [d for d in (signed_to(helmet_bvh, q) for q in skull) if d is not None]
exposed = [d for d in skull_signed if d > 0.002]
# Crown-only exposure: the lower face/neck is outside a helmet by design.
crown_skull = [q for q in skull if q.z >= he[4] + 0.55 * (he[5] - he[4])]
crown_signed = [d for d in (signed_to(helmet_bvh, q) for q in crown_skull) if d is not None]
crown_exposed = [d for d in crown_signed if d > 0.002]

# A face strip: front half, between the eyes and the mandible. A full-face helmet must cover it, and
# the mask should be centred on it.
face_z_lo = (mandible.z if mandible is not None else head_h.z)
face = [q for q in skull if q.y < head_cy - 0.01 and face_z_lo - 0.06 <= q.z <= eye_l.z + 0.03]
face_signed = [d for d in (signed_to(helmet_bvh, q) for q in face) if d is not None]
face_exposed = [d for d in face_signed if d > 0.002]

# Symmetry and centring, measured on the helmet itself about the HEAD's centre line.
mirror_dev = []
bucket = {}
for q in helmet_pts:
    key = (round(q.x, 3), round(q.y, 3), round(q.z, 3))
    bucket.setdefault(key, q)
for q in helmet_pts:
    m = Vector((2.0 * head_cx - q.x, q.y, q.z))
    loc, _n, _i, dist = helmet_bvh.find_nearest(m, 1.0)
    if loc is not None:
        mirror_dev.append(dist)

# Vertical bands through the helmet, so a snug crown and a floating skirt cannot average out.
bands = []
for b in range(8):
    lo = he[4] + (he[5] - he[4]) * b / 8.0
    hi = he[4] + (he[5] - he[4]) * (b + 1) / 8.0
    sel = [helmet_signed[i] for i, q in enumerate(helmet_pts) if lo <= q.z < hi]
    bands.append(dict(band=b, z0=lo, z1=hi, **stats(sel)))

# Front/back/side split of helmet stand-off.
def side_of(q):
    if q.y < head_cy - 0.02:
        return "front"
    if q.y > head_cy + 0.02:
        return "back"
    return "side"


regions = {}
for name in ("front", "back", "side", "crown"):
    if name == "crown":
        sel = [helmet_signed[i] for i, q in enumerate(helmet_pts) if q.z >= crown_cut]
    else:
        sel = [helmet_signed[i] for i, q in enumerate(helmet_pts) if side_of(q) == name]
    regions[name] = stats(sel)

# Front-most face point vs front-most helmet point at face height.
face_front = min((q.y for q in face), default=head_cy)
mask_front = min((q.y for q in helmet_pts if eye_l.z - 0.12 <= q.z <= eye_l.z + 0.10),
                 default=he[2])

report = dict(
    tag=opts.tag,
    mesh=dict(body_verts=len(body_pts), helmet_verts=len(helmet_pts),
              helmet_polys=len(helmet_polys)),
    bones=dict(head=list(head_h), neck=list(neck_h) if neck_h else None,
               eye_l=list(eye_l), eye_r=list(eye_r),
               ear_l=list(ear_l) if ear_l else None, ear_r=list(ear_r) if ear_r else None,
               mandible=list(mandible) if mandible else None),
    frame=dict(up=list(head_up), forward=list(forward), right=list(right)),
    sizes=dict(head_width=se[1] - se[0], head_depth=se[3] - se[2], head_height=se[5] - se[4],
               helmet_width=he[1] - he[0], helmet_depth=he[3] - he[2], helmet_height=he[5] - he[4]),
    alignment=dict(crown_x_minus_head=crown_cx - head_cx, crown_y_minus_head=crown_cy - head_cy,
                   helmet_top_minus_head_top=he[5] - head_cz,
                   helmet_bottom_minus_head_bottom=he[4] - se[4],
                   mask_front_minus_face_front=min(mask_front, he[2]) - face_front),
    helmet_to_body=stats(helmet_signed),
    helmet_inside_body=dict(count=len(inside_body), worst=min(inside_body) if inside_body else 0.0),
    skull=dict(points=len(skull), exposed=len(exposed),
               worst_outside=max(exposed) if exposed else 0.0,
               signed=stats(skull_signed)),
    crown=dict(points=len(crown_skull), exposed=len(crown_exposed),
               worst_outside=max(crown_exposed) if crown_exposed else 0.0,
               signed=stats(crown_signed)),
    face=dict(points=len(face), exposed=len(face_exposed),
              worst_outside=max(face_exposed) if face_exposed else 0.0,
              signed=stats(face_signed)),
    symmetry=dict(mirror_median=pct(mirror_dev, 50), mirror_p95=pct(mirror_dev, 95),
                  mirror_max=max(mirror_dev) if mirror_dev else 0.0),
    bands=bands,
    regions=regions,
)
text = json.dumps(report, indent=2)
print("HELMETFIT " + text)
if opts.json:
    with open(opts.json, "w", encoding="utf-8") as handle:
        handle.write(text + "\n")
