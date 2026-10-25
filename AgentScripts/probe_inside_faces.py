"""Locate a fitted garment's face centres that sit INSIDE the body - the gate's "no body through the cloth" test -
and report where they are in the body's HEAD frame, so a failing count can be traced to a part of the mesh.

Same test as the fit's verification: a face centre whose nearest body point has it more than 2 mm behind the
surface normal. Positions are given as height above the eye line and offset along the face direction.

Usage:
  blender -b <fitted.blend> --python AgentScripts/probe_inside_faces.py -- --garment Police_Hat_M --body <body> \
      --rig <rig> [--out <txt>]
"""
import argparse
import sys

import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
parser = argparse.ArgumentParser(prog="probe_inside_faces")
parser.add_argument("--garment", required=True)
parser.add_argument("--body", required=True)
parser.add_argument("--rig", required=True)
parser.add_argument("--out", default="")
opts = parser.parse_args(argv)
lines = []


def say(text):
    print(text, flush=True)
    lines.append(text)


def world_mesh(obj, depsgraph):
    ev = obj.evaluated_get(depsgraph)
    mesh = ev.to_mesh()
    pts = [ev.matrix_world @ v.co for v in mesh.vertices]
    polys = [tuple(p.vertices) for p in mesh.polygons]
    ev.to_mesh_clear()
    return pts, polys


depsgraph = bpy.context.evaluated_depsgraph_get()
garment = bpy.data.objects[opts.garment]
body = bpy.data.objects[opts.body]
rig = bpy.data.objects[opts.rig]
gpts, gpolys = world_mesh(garment, depsgraph)
bpts, bpolys = world_mesh(body, depsgraph)
bvh = BVHTree.FromPolygons(bpts, bpolys)


def bone_head(name):
    for bone in rig.pose.bones:
        if bone.name.lower() == name.lower() or bone.name.lower().endswith(name.lower()):
            return rig.matrix_world @ bone.head, rig.matrix_world @ bone.tail
    return None, None


head, head_tail = bone_head("Head")
eye_l, _ = bone_head("LeftEye")
eye_r, _ = bone_head("RightEye")
up = (head_tail - head).normalized()
right = eye_l - eye_r
right = (right - up * right.dot(up)).normalized()
forward = right.cross(up).normalized()
eye = (eye_l + eye_r) / 2.0

inside = []
for index, poly in enumerate(gpolys):
    c = sum((gpts[i] for i in poly), Vector()) / len(poly)
    loc, nor, _idx, _dist = bvh.find_nearest(c, 1.0)
    if loc is None:
        continue
    signed = (c - loc).dot(nor)
    if signed < -0.002:
        inside.append((index, -signed, (c - eye).dot(up), (c - eye).dot(forward), (c - eye).dot(right)))

say("%s on %s: %d of %d face centres inside (%.2f%%)"
    % (opts.garment, opts.body, len(inside), len(gpolys), 100.0 * len(inside) / max(1, len(gpolys))))
say("columns: depth mm | height above eye line mm | forward of the eyes mm | right mm")
for item in sorted(inside, key=lambda it: -it[1])[:40]:
    say("  face %4d  depth %6.1f  up %+7.1f  fwd %+7.1f  right %+7.1f"
        % (item[0], item[1] * 1000, item[2] * 1000, item[3] * 1000, item[4] * 1000))
# coarse map: where are they, by height band and front/back
bands = {}
for _i, depth, h, f, _r in inside:
    key = ("%+04d..%+04d mm up" % (int(h * 1000) // 25 * 25, int(h * 1000) // 25 * 25 + 25),
           "front" if f > 0 else "back")
    bands.setdefault(key, []).append(depth)
say("by height band:")
for key in sorted(bands):
    values = bands[key]
    say("  %-22s %-5s  %3d faces, deepest %.1f mm" % (key[0], key[1], len(values), max(values) * 1000))
if opts.out:
    with open(opts.out, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines) + "\n")
print("DONE_PROBE_INSIDE", flush=True)
