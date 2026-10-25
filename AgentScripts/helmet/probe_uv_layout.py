"""UV layout health for a helmet bake target: coverage, islands, density extremes, overlaps.

    blender -b clothes-fit/helmet/rebake-2048/helmet-bake-target.blend \
        --python AgentScripts/helmet/probe_uv_layout.py -- --object "Swat Helmet"
"""

import sys

import bpy
import numpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
name = args[args.index("--object") + 1] if "--object" in args else "Swat Helmet"
obj = bpy.data.objects[name]
mesh = obj.data
uv = mesh.uv_layers.active
if uv is None:
    raise SystemExit("no UV layer")

uvs = [loop.uv.copy() for loop in uv.data]
xs = [q.x for q in uvs]
ys = [q.y for q in uvs]
print("BOUNDS u %.4f..%.4f v %.4f..%.4f" % (min(xs), max(xs), min(ys), max(ys)))

total_uv = 0.0
degenerate = 0
faces = []
for poly in mesh.polygons:
    loops = list(poly.loop_indices)
    u = [uv.data[i].uv for i in loops]
    v = [mesh.vertices[mesh.loops[i].vertex_index].co for i in loops]
    au = 0.0
    a3 = 0.0
    for k in range(len(u)):
        a, b = u[k], u[(k + 1) % len(u)]
        au += a.x * b.y - b.x * a.y
        a, b = v[k], v[(k + 1) % len(v)]
        a3 += a.x * b.y - b.x * a.y
    au = abs(au) * 0.5
    a3 = abs(a3) * 0.5
    if au < 1e-12:
        degenerate += 1
    total_uv += au
    faces.append((au, a3, poly.index))
print("AREA total_uv %.4f  faces %d  degenerate %d" % (total_uv, len(faces), degenerate))
dens = sorted((au * 2048 * 2048 / a3) for au, a3, _ in faces if a3 > 1e-12)
print("DENSITY p1 %.0f p5 %.0f p50 %.0f p95 %.0f p99 %.0f max %.0f"
      % (numpy.percentile(dens, 1), numpy.percentile(dens, 5), numpy.percentile(dens, 50),
         numpy.percentile(dens, 95), numpy.percentile(dens, 99), max(dens)))
small = sorted(faces)[:12]
print("SMALLEST UV FACES (uv_area, 3d_area, face):")
for au, a3, idx in small:
    print("  face %3d uv %.8f 3d %.6f density %.0f" % (idx, au, a3, au * 2048 * 2048 / a3 if a3 else 0))

# Coarse overlap: rasterise face bounding boxes into a 128x128 grid and count cells used by >1 face.
GRID = 128
counts = numpy.zeros((GRID, GRID), dtype=numpy.int32)
for poly in mesh.polygons:
    u = [uv.data[i].uv for i in poly.loop_indices]
    x0 = max(0, int(min(q.x for q in u) * GRID))
    x1 = min(GRID - 1, int(max(q.x for q in u) * GRID))
    y0 = max(0, int(min(q.y for q in u) * GRID))
    y1 = min(GRID - 1, int(max(q.y for q in u) * GRID))
    counts[x0:x1 + 1, y0:y1 + 1] += 1
print("OVERLAP cells >1 bbox %d / %d  max %d" % (int((counts > 1).sum()), GRID * GRID, int(counts.max())))
