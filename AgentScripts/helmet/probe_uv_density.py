"""UV health for the fitted helmet: texel density, seams, islands and coarse overlap. READ-ONLY.

    blender -b clothes-fit/helmet/case-tex-build62.blend --python AgentScripts/helmet/probe_uv_density.py -- --tag M

The question this answers is whether a flat/blotchy patch is a UV problem rather than texture content:
a face whose UV area is far below its 3D area samples far fewer texels and reads flat, and two islands
rasterised into the same 16x16 cell are a packing overlap rather than a seam.
"""

import sys

import bpy
import numpy
from mathutils import Vector

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
tag = "M"
if "--tag" in args:
    tag = args[args.index("--tag") + 1]
name = args[args.index("--object") + 1] if "--object" in args else ("Swat Helmet_%s" % tag)
obj = bpy.data.objects[name]
mesh = obj.data
uv = mesh.uv_layers.active
mw = obj.matrix_world
pts = [mw @ v.co for v in mesh.vertices]
scale = 1024.0

rows = []
for poly in mesh.polygons:
    loops = list(poly.loop_indices)
    vs = [pts[mesh.loops[i].vertex_index] for i in loops]
    uvs = [uv.data[i].uv for i in loops]
    area3 = 0.0
    for k in range(len(vs)):
        a, b = vs[k], vs[(k + 1) % len(vs)]
        area3 += a.x * b.y - b.x * a.y
    area3 = abs(area3) * 0.5
    area_uv = 0.0
    for k in range(len(uvs)):
        a, b = uvs[k], uvs[(k + 1) % len(uvs)]
        area_uv += a.x * b.y - b.x * a.y
    area_uv = abs(area_uv) * 0.5
    density = (area_uv * scale * scale / area3) if area3 > 1e-12 else 0.0
    centre = sum(vs, Vector()) / len(vs)
    rows.append((density, area3, area_uv, centre, poly.index))

dens = [r[0] for r in rows]
print("DENSITY median %.1f texels/m2  p5 %.1f  p95 %.1f  min %.1f  max %.1f"
      % (float(numpy.percentile(dens, 50)), float(numpy.percentile(dens, 5)),
         float(numpy.percentile(dens, 95)), min(dens), max(dens)))
lo = sorted(rows)[:12]
print("LOW-DENSITY faces (face, density, 3d_mm2, uv_mm2, local centre):")
from mathutils import Vector as _V
import math
# head frame for readable local coordinates
rig = bpy.data.objects["Hips" if tag == "M" else "Hips_Female"]
frame_mw = rig.matrix_world
bones = rig.data.bones
head_h = frame_mw @ bones["Head"].head_local
head_t = frame_mw @ bones["Head"].tail_local
eye_l = frame_mw @ bones["LeftEye"].head_local
eye_r = frame_mw @ bones["RightEye"].head_local
up = (head_t - head_h).normalized()
right = (eye_l - eye_r).normalized()
right = (right - up * right.dot(up)).normalized()
forward = right.cross(up).normalized()
origin = head_h + up * 0.10
for density, a3, auv, centre, idx in lo:
    d = centre - origin
    print("  face %3d  density %7.0f  area3 %7.2f mm2  uvarea %7.2f mm2  local (%+.3f,%+.3f,%+.3f)"
          % (idx, density, a3 * 1e6, auv * 1e6, d.dot(right), d.dot(forward), d.dot(up)))

# UV seams: an edge whose per-loop UVs differ between its two faces.
edge_faces = {}
for poly in mesh.polygons:
    loops = list(poly.loop_indices)
    for k in range(len(loops)):
        a = mesh.loops[loops[k]].vertex_index
        b = mesh.loops[loops[(k + 1) % len(loops)]].vertex_index
        key = (min(a, b), max(a, b))
        edge_faces.setdefault(key, []).append((poly.index, loops[k], loops[(k + 1) % len(loops)]))
seams = 0
smooth_seams = 0
hard_seams = 0
seam_edges = []
for key, sides in edge_faces.items():
    if len(sides) != 2:
        continue
    u0 = [tuple(uv.data[loop].uv) for loop in sides[0][1:]]
    u1 = [tuple(uv.data[loop].uv) for loop in sides[1][1:]]
    # compare the two endpoints in either winding
    d0 = min((u0[0][0] - u1[0][0]) ** 2 + (u0[0][1] - u1[0][1]) ** 2,
             (u0[0][0] - u1[1][0]) ** 2 + (u0[0][1] - u1[1][1]) ** 2)
    d1 = min((u0[1][0] - u1[0][0]) ** 2 + (u0[1][1] - u1[0][1]) ** 2,
             (u0[1][0] - u1[1][0]) ** 2 + (u0[1][1] - u1[1][1]) ** 2)
    if d0 > 1e-12 or d1 > 1e-12:
        seams += 1
        seam_edges.append(key)
        angle = mesh.polygons[sides[0][0]].normal.angle(mesh.polygons[sides[1][0]].normal)
        if angle < math.radians(30.0):
            smooth_seams += 1
        elif angle > math.radians(60.0):
            hard_seams += 1
print("SEAMS %d of %d shared edges  smooth(<30deg) %d  hard(>60deg) %d"
      % (seams, sum(1 for s in edge_faces.values() if len(s) == 2), smooth_seams, hard_seams))

# Coarse overlap: rasterise each face's UV triangle/quad into a 64x64 grid.
GRID = 64
counts = numpy.zeros((GRID, GRID), dtype=numpy.int32)
for poly in mesh.polygons:
    loops = list(poly.loop_indices)
    uvs = [uv.data[i].uv for i in loops]
    cx = sum(q.x for q in uvs) / len(uvs)
    cy = sum(q.y for q in uvs) / len(uvs)
    gx = min(GRID - 1, max(0, int(cx * GRID)))
    gy = min(GRID - 1, max(0, int(cy * GRID)))
    counts[gx, gy] += 1
overlap_cells = int((counts > 1).sum())
print("OVERLAP coarse cells with >1 face centre %d / %d  max per cell %d"
      % (overlap_cells, GRID * GRID, int(counts.max())))

# UV island count via union-find on faces sharing a UV-continuous edge.
parent = list(range(len(mesh.polygons)))


def find(x):
    while parent[x] != x:
        parent[x] = parent[parent[x]]
        x = parent[x]
    return x


def union(a, b):
    ra, rb = find(a), find(b)
    if ra != rb:
        parent[rb] = ra


seam_set = set(seam_edges)
for key, sides in edge_faces.items():
    if len(sides) != 2:
        continue
    if key not in seam_set:
        union(sides[0][0], sides[1][0])
islands = len({find(i) for i in range(len(mesh.polygons))})
print("ISLANDS %d" % islands)
