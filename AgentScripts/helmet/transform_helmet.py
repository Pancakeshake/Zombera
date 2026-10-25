"""Apply a rigid head-frame refit to the fitted SWAT helmet and save a COPY for inspection.

    blender -b clothes-fit/helmet/case.blend --python AgentScripts/helmet/transform_helmet.py -- \
        --tag M --scale 0.85 --dy 0.0 --dz 0.012 --out clothes-fit/helmet/case-s085.blend

The transform is expressed in the BODY's head frame (eye line + head-up), not world axes, so the same
numbers mean the same thing on the male rig (rotated ~90 deg about the vertical) and the female rig.
Only the helmet mesh is touched; the body and rig are copied through unchanged.
"""

import os
import sys
import math

import bpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
opts = {"tag": "M", "scale": "1.0", "dy": "0.0", "dz": "0.0", "dx": "0.0",
        "pitch": "0.0", "roll": "0.0", "clear": "0.0", "flare": "0.0",
        "flare-z0": "-0.05", "flare-rear": "0.0", "out": ""}
i = 0
while i < len(args):
    if args[i].startswith("--") and i + 1 < len(args):
        opts[args[i][2:]] = args[i + 1]
        i += 2
    else:
        i += 1

tag = opts["tag"]
BODY = "UMA_Human_Male" if tag == "M" else "UMA_Human_Female"
HELMET = "Swat Helmet_%s" % tag
RIG = "Hips" if tag == "M" else "Hips_Female"
scale = float(opts["scale"])
dx, dy, dz = float(opts["dx"]), float(opts["dy"]), float(opts["dz"])
pitch = math.radians(float(opts["pitch"]))
roll = math.radians(float(opts["roll"]))
clear = float(opts["clear"])
flare = float(opts["flare"])
flare_z0 = float(opts["flare-z0"])
flare_rear = float(opts["flare-rear"])

rig = bpy.data.objects[RIG]
helmet = bpy.data.objects[HELMET]
body = bpy.data.objects[BODY]

for pose_bone in rig.pose.bones:
    pose_bone.matrix_basis.identity()
bpy.context.view_layer.update()

mw = rig.matrix_world
bones = rig.data.bones
head_h = mw @ bones["Head"].head_local
head_t = mw @ bones["Head"].tail_local
eye_l = mw @ bones["LeftEye"].head_local
eye_r = mw @ bones["RightEye"].head_local
up = (head_t - head_h).normalized()
right = (eye_l - eye_r).normalized()
right = (right - up * right.dot(up)).normalized()
forward = right.cross(up).normalized()
origin = head_h + up * 0.10

mesh = helmet.data
before = [(helmet.matrix_world @ v.co) for v in mesh.vertices]
cos_p, sin_p = math.cos(pitch), math.sin(pitch)
cos_r, sin_r = math.cos(roll), math.sin(roll)
raw_local = []
for world in before:
    d = world - origin
    x, y, z = d.dot(right) * scale, d.dot(forward) * scale, d.dot(up) * scale
    # Pitch about the left-right axis: +angle lifts the front bottom and drops the rear top, which is
    # how a helmet is rocked back onto the nape without driving its chin edge into the neck.
    y, z = y * cos_p - z * sin_p, y * sin_p + z * cos_p
    # Roll about the forward axis: +angle lifts the left side.
    x, z = x * cos_r + z * sin_r, -x * sin_r + z * cos_r
    raw_local.append(Vector((x + dx, y + dy, z + dz)))
# Smooth radial flare of the LOWER rim. A per-vertex nearest-normal push produces a saw-tooth on an
# open rim; a single smooth radial scale keeps the rim's authored silhouette and still clears the neck.
zmin = min(q.z for q in raw_local)
for i, local in enumerate(raw_local):
    if flare > 0.0 and local.z < flare_z0:
        t = min(1.0, max(0.0, (flare_z0 - local.z) / max(1e-6, flare_z0 - zmin)))
        smooth = t * t * (3.0 - 2.0 * t)
        if flare_rear > 0.0:
            # Bias the flare to the REAR of the skirt: the nose/chin edge is already at the face and
            # flaring it forward would only widen the silhouette there. A soft logistic around y=0 keeps
            # the transition continuous through the sides.
            rear = 1.0 / (1.0 + math.exp(local.y / 0.020))
            smooth *= (1.0 - flare_rear) + flare_rear * rear
        f = 1.0 + flare * smooth
        local.x *= f
        local.y *= f
    mesh.vertices[i].co = helmet.matrix_world.inverted() @ (
        origin + right * local.x + forward * local.y + up * local.z)
mesh.update()

# ------------------------------------------------------------------------------------------------
# LOCAL CLEARANCE. A rigid seat still leaves the lower rim a few millimetres inside the nape on the
# male, because the neck is not the shape the skirt was authored around. Push only the vertices that
# are actually inside the body out along the body's own normal, to `clear` outside it. This moves the
# rim, not the crown or the mask (those are outside already), and the weights are untouched.
if clear > 0.0:
    from mathutils.bvhtree import BVHTree

    body_pts = [body.matrix_world @ v.co for v in body.data.vertices]
    body_polys = [tuple(p.vertices) for p in body.data.polygons]
    body_bvh = BVHTree.FromPolygons([tuple(p) for p in body_pts], body_polys,
                                    all_triangles=False, epsilon=0.0)
    inv = helmet.matrix_world.inverted()
    inv_rot = inv.to_3x3()
    adjacency = [[] for _ in mesh.vertices]
    for edge in mesh.edges:
        a, b = edge.vertices
        adjacency[a].append(b)
        adjacency[b].append(a)

    # Push, then BLUR the displacement over the mesh graph. Per-vertex nearest-normal pushes on an open
    # rim diverge (neighbouring rim vertices have different body normals) and produce a saw-tooth flange;
    # the blur turns the same correction into a smooth local flare. Outer rounds re-push whatever the
    # blur under-corrected, so the clearance is still met.
    base = [v.co.copy() for v in mesh.vertices]
    for _round in range(4):
        world = [helmet.matrix_world @ co for co in base]
        delta = [Vector((0.0, 0.0, 0.0)) for _ in base]
        moved = 0
        worst = 0.0
        for i, p in enumerate(world):
            loc, nor, _idx, _d = body_bvh.find_nearest(p, 0.40)
            if loc is None:
                continue
            signed = (p - loc).dot(nor)
            if signed >= clear - 1e-6:
                continue
            delta[i] = nor * (clear - signed)
            worst = max(worst, delta[i].length)
            moved += 1
        if moved == 0:
            break
        for _blur in range(4):
            blurred = []
            for i in range(len(base)):
                if not adjacency[i]:
                    blurred.append(delta[i])
                    continue
                average = Vector((0.0, 0.0, 0.0))
                for j in adjacency[i]:
                    average += delta[j]
                average /= len(adjacency[i])
                blurred.append(delta[i] * 0.55 + average * 0.45)
            delta = blurred
        for i, d in enumerate(delta):
            if d.length > 1e-7:
                base[i] = base[i] + inv_rot @ d
        mesh.update()
        print("CLEAR round %d moved %d worst %.4f m" % (_round + 1, moved, worst))
    for vert, co in zip(mesh.vertices, base):
        vert.co = co
    mesh.update()

# A scale applied to mesh data changes the surface the weights were painted on, not the weights; the
# groups are untouched on purpose (clearance moves vertices, weights are indices).
print("XFORM %s scale %.3f dx %+.3f dy %+.3f dz %+.3f origin %s"
      % (tag, scale, dx, dy, dz, tuple(round(v, 4) for v in origin)))

if opts["out"]:
    bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opts["out"]))
    print("SAVED %s" % os.path.abspath(opts["out"]))
