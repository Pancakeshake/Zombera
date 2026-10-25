"""Prepare the CUT SWAT helmet for a clean re-bake: align it to its source, mark hard-edge seams, and
unwrap with uniform island scale.

    blender -b clothes-fit\build28\steps\02-cut\cut-helmet.blend \
        --python AgentScripts\helmet\prepare_helmet_bake.py -- \
        --target "Swat Helmet" --source "Swat Helmet_decision" \
        --out clothes-fit\helmet\rebake-2048\helmet-bake-target.blend

WHY NOT SMART UV PROJECT. It splits at its own 66-degree threshold and produced **84** islands on the
636-vert padded mesh (median density 0.44 M texels/m2 against the old layout's 3.55 M). This script marks
seams only where the surface actually breaks (>60 degrees) or ends (the cut boundary), then unwraps,
averages the island scale and packs with a real margin. The target is also translated onto the source:
the cut object sits at x +0.386 while the authored source is centred on 0, and a bake across that offset
would be silently misaligned.
"""

import argparse
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--target", default="Swat Helmet")
p.add_argument("--source", default="Swat Helmet_decision")
p.add_argument("--out", required=True)
p.add_argument("--hard-angle", type=float, default=60.0)
p.add_argument("--margin", type=float, default=0.012)
opts = p.parse_args(args)

target = bpy.data.objects.get(opts.target)
source = bpy.data.objects.get(opts.source)
if target is None or source is None:
    raise SystemExit("need both %r and %r in %s" % (opts.target, opts.source, bpy.data.filepath))


def centre(obj):
    pts = [obj.matrix_world @ Vector(corner) for corner in obj.bound_box]
    return sum(pts, Vector()) / len(pts)


delta = centre(target) - centre(source)
print("ALIGN target %r centre %s  source %r centre %s  delta %s"
      % (target.name, tuple(round(v, 4) for v in centre(target)),
         source.name, tuple(round(v, 4) for v in centre(source)),
         tuple(round(v, 4) for v in delta)))
if delta.length > 0.05:
    target.matrix_world = Matrix.Translation(-delta) @ target.matrix_world
    bpy.context.view_layer.update()
    delta2 = centre(target) - centre(source)
    print("ALIGNED residual %.6f m" % delta2.length)
    if delta2.length > 0.01:
        raise SystemExit("target/source still %.4f m apart after alignment" % delta2.length)

mesh = target.data
# Start from a clean UV layer. The old layout is what this whole operation exists to replace.
while mesh.uv_layers:
    mesh.uv_layers.remove(mesh.uv_layers[0])
uv = mesh.uv_layers.new(name="UVMap_bake")
mesh.uv_layers.active = uv
for loop_uv in uv.data:
    loop_uv.uv = (0.0, 0.0)

# Seam map: an edge is a seam when the surface breaks hard there or the mesh ends there.
edge_faces = {}
for poly in mesh.polygons:
    for key in poly.edge_keys:
        edge_faces.setdefault(tuple(sorted(key)), []).append(poly.index)
mesh.edges.ensure_lookup_table() if hasattr(mesh.edges, "ensure_lookup_table") else None
edge_of_key = {}
for edge in mesh.edges:
    edge_of_key[tuple(sorted(edge.vertices))] = edge.index
hard = 0
boundary = 0
for key, faces in edge_faces.items():
    ei = edge_of_key.get(key)
    if ei is None:
        continue
    if len(faces) == 1:
        mesh.edges[ei].use_seam = True
        boundary += 1
        continue
    if len(faces) != 2:
        mesh.edges[ei].use_seam = True
        continue
    a = mesh.polygons[faces[0]].normal
    b = mesh.polygons[faces[1]].normal
    if a.length == 0.0 or b.length == 0.0:
        continue
    angle = math.degrees(a.angle(b))
    if angle > opts.hard_angle:
        mesh.edges[ei].use_seam = True
        hard += 1
print("SEAMS hard(>%.0f deg) %d  boundary %d  edges %d"
      % (opts.hard_angle, hard, boundary, len(mesh.edges)))

bpy.ops.object.select_all(action="DESELECT")
target.select_set(True)
bpy.context.view_layer.objects.active = target
bpy.ops.object.mode_set(mode="EDIT")
bpy.ops.mesh.select_all(action="SELECT")
bpy.ops.uv.unwrap(method="ANGLE_BASED", margin=0.001)
bpy.ops.uv.select_all(action="SELECT")
bpy.ops.uv.average_islands_scale()
try:
    bpy.ops.uv.pack_islands(margin=opts.margin, rotate=True)
except TypeError:
    bpy.ops.uv.pack_islands(margin=opts.margin)
bpy.ops.object.mode_set(mode="OBJECT")

# ---- UV health, same definitions as AgentScripts/helmet/probe_uv_density.py.
uv = mesh.uv_layers.active
parent = list(range(len(mesh.polygons)))


def find(x):
    while parent[x] != x:
        parent[x] = parent[parent[x]]
        x = parent[x]
    return x


seam_set = set()
for key, faces in edge_faces.items():
    if len(faces) != 2:
        continue
    ei = edge_of_key.get(key)
    if ei is not None and mesh.edges[ei].use_seam:
        seam_set.add(key)
    else:
        ra, rb = find(faces[0]), find(faces[1])
        if ra != rb:
            parent[rb] = ra
islands = len({find(i) for i in range(len(mesh.polygons))})

densities = []
for poly in mesh.polygons:
    loops = list(poly.loop_indices)
    vs = [mesh.vertices[mesh.loops[i].vertex_index].co for i in loops]
    uvs = [uv.data[i].uv for i in loops]
    area3 = 0.0
    area_uv = 0.0
    for k in range(len(vs)):
        a, b = vs[k], vs[(k + 1) % len(vs)]
        area3 += a.x * b.y - b.x * a.y
        a2, b2 = uvs[k], uvs[(k + 1) % len(uvs)]
        area_uv += a2.x * b2.y - b2.x * a2.y
    area3 = abs(area3) * 0.5
    area_uv = abs(area_uv) * 0.5
    if area3 > 1e-12:
        densities.append(area_uv * 2048.0 * 2048.0 / area3)
densities.sort()
if densities:
    print("UV islands %d  density at 2048: p5 %.0f  median %.0f  p95 %.0f  ratio %.1f"
          % (islands, densities[int(0.05 * (len(densities) - 1))],
             densities[int(0.50 * (len(densities) - 1))],
             densities[int(0.95 * (len(densities) - 1))],
             densities[int(0.95 * (len(densities) - 1))] / max(1.0, densities[int(0.05 * (len(densities) - 1))])))

os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath(opts.out))
print("SAVED %s" % os.path.abspath(opts.out))
