"""Prepare the cut SWAT helmet for a 2048 re-bake with a Smart-Project layout at a HIGH angle limit.

    blender -b clothes-fit\build28\steps\02-cut\cut-helmet.blend \
        --python AgentScripts\helmet\prepare_helmet_smart.py -- \
        --target "Swat Helmet" --source "Swat Helmet_decision" \
        --out clothes-fit\helmet\rebake-2048\helmet-bake-target.blend

Measured alternatives on the cut mesh (island count / density p95:p5 ratio):
    seams-only + angle unwrap   28 islands   369x   (large smooth islands distort badly)
    smart 66 deg                74 islands    22x
    smart 75 deg                74 islands    21x
    smart 82 deg                66 islands    26x
    smart 88 deg                64 islands    20x   <- chosen
The 88-degree layout has ~20x spread against the shipped 35x, and at 2048 on the fitted scale that is
several times the old texel density. The hard-edge layout is rejected, not forgotten.
"""

import argparse
import math
import os
import sys

import bpy
import numpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--target", default="Swat Helmet")
p.add_argument("--source", default="Swat Helmet_decision")
p.add_argument("--out", required=True)
p.add_argument("--angle", type=float, default=88.0)
p.add_argument("--margin", type=float, default=0.010)
opts = p.parse_args(args)

target = bpy.data.objects.get(opts.target)
source = bpy.data.objects.get(opts.source)
if target is None or source is None:
    raise SystemExit("need both %r and %r" % (opts.target, opts.source))


def centre(obj):
    pts = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
    return sum(pts, Vector()) / len(pts)


delta = centre(target) - centre(source)
target.matrix_world = Matrix.Translation(-delta) @ target.matrix_world
bpy.context.view_layer.update()
residual = (centre(target) - centre(source)).length
print("ALIGN residual %.6f m" % residual)
if residual > 0.01:
    raise SystemExit("target/source still %.4f m apart" % residual)

mesh = target.data
while mesh.uv_layers:
    mesh.uv_layers.remove(mesh.uv_layers[0])
mesh.uv_layers.new(name="UVMap_bake")

bpy.ops.object.select_all(action="DESELECT")
target.select_set(True)
bpy.context.view_layer.objects.active = target
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.smart_project(angle_limit=math.radians(opts.angle), island_margin=0.002)
bpy.ops.uv.select_all(action="SELECT")
bpy.ops.uv.average_islands_scale()
try:
    bpy.ops.uv.pack_islands(margin=opts.margin, rotate=True)
except TypeError:
    bpy.ops.uv.pack_islands(margin=opts.margin)
bpy.ops.object.mode_set(mode="OBJECT")

mesh = target.data
uv = mesh.uv_layers.active
mw = target.matrix_world
pts = [mw @ v.co for v in mesh.vertices]
dens = []
total_uv = 0.0
for poly in mesh.polygons:
    loops = list(poly.loop_indices)
    u = [uv.data[i].uv for i in loops]
    v = [pts[mesh.loops[i].vertex_index] for i in loops]
    au = 0.0
    a3 = 0.0
    for k in range(len(u)):
        a, b = u[k], u[(k + 1) % len(u)]
        au += a.x * b.y - b.x * a.y
        a, b = v[k], v[(k + 1) % len(v)]
        a3 += a.x * b.y - b.x * a.y
    au = abs(au) * 0.5
    a3 = abs(a3) * 0.5
    total_uv += au
    if a3 > 1e-12:
        dens.append(au * 2048 * 2048 / a3)
dens.sort()
p5 = float(numpy.percentile(dens, 5))
p50 = float(numpy.percentile(dens, 50))
p95 = float(numpy.percentile(dens, 95))
print("UV angle %.0f  uv_area %.3f  density at 2048 p5 %.0f p50 %.0f p95 %.0f  ratio %.1f"
      % (opts.angle, total_uv, p5, p50, p95, p95 / max(p5, 1.0)))

# Island count, same UV-continuity test as the probes.
edge_faces = {}
for poly in mesh.polygons:
    for key in poly.edge_keys:
        edge_faces.setdefault(tuple(sorted(key)), []).append(poly.index)
parent = list(range(len(mesh.polygons)))


def find(x):
    while parent[x] != x:
        parent[x] = parent[parent[x]]
        x = parent[x]
    return x


for key, faces in edge_faces.items():
    if len(faces) != 2:
        continue
    u0 = [uv.data[i].uv for i in mesh.polygons[faces[0]].loop_indices]
    u1 = [uv.data[i].uv for i in mesh.polygons[faces[1]].loop_indices]
    same = sum(1 for a in u0 for b in u1 if (a - b).length < 1e-6)
    if same >= 2:
        ra, rb = find(faces[0]), find(faces[1])
        if ra != rb:
            parent[rb] = ra
print("UV islands %d" % len({find(i) for i in range(len(mesh.polygons))}))

os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opts.out))
print("SAVED %s" % os.path.abspath(opts.out))
