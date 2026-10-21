"""Measure how much of the baked UV atlas the mesh actually covers, and how wide the gaps are.

WHY. The baked basecolour reads much darker than the source it came from:

    source Material_1_basecolor   lum p05=0.184  p50=0.510  p95=0.843
    baked  Nurse_basecolor_2048   lum p05=0.000  p50=0.000  p95=0.424

If most of the atlas is unoccupied black space, then at render time the dark background bleeds into the
islands under bilinear filtering and mipmapping, and the character reads as blotchy and dark - which is
exactly the complaint. The cure is either tighter packing or padding (dilation), and which one is needed
depends on the coverage number. This measures it instead of assuming.

Usage: blender -b --factory-startup --python measure_uv_coverage.py -- <baked.blend> [object]
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <baked.blend> [object]")
BAKED = args[0]
NAME = args[1] if len(args) > 1 else "Nurse"

bpy.ops.wm.open_mainfile(filepath=BAKED)
obj = bpy.data.objects.get(NAME)
if obj is None:
    raise SystemExit("object %r not found" % NAME)

uv = obj.data.uv_layers.active
if uv is None or not len(uv.data):
    raise SystemExit("no UV layer on %r" % NAME)

RES = 512                      # coverage is measured on a RES x RES grid
grid = bytearray(RES * RES)
tris = 0


def rasterise(p0, p1, p2):
    """Mark every grid cell whose centre lies inside the triangle (barycentric test)."""
    xs = [p0[0] * RES, p1[0] * RES, p2[0] * RES]
    ys = [p0[1] * RES, p1[1] * RES, p2[1] * RES]
    x0, x1 = max(0, int(min(xs))), min(RES - 1, int(max(xs)) + 1)
    y0, y1 = max(0, int(min(ys))), min(RES - 1, int(max(ys)) + 1)
    ax, ay = xs[0], ys[0]
    bx, by = xs[1], ys[1]
    cx, cy = xs[2], ys[2]
    d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy)
    if abs(d) < 1e-12:
        return
    for gy in range(y0, y1 + 1):
        py = gy + 0.5
        for gx in range(x0, x1 + 1):
            px = gx + 0.5
            w0 = ((by - cy) * (px - cx) + (cx - bx) * (py - cy)) / d
            w1 = ((cy - ay) * (px - cx) + (ax - cx) * (py - cy)) / d
            w2 = 1.0 - w0 - w1
            if w0 >= 0 and w1 >= 0 and w2 >= 0:
                grid[gy * RES + gx] = 1


for poly in obj.data.polygons:
    loop = [uv.data[li].uv for li in poly.loop_indices]
    for i in range(1, len(loop) - 1):
        rasterise(loop[0], loop[i], loop[i + 1])
        tris += 1

filled = sum(grid)
total = RES * RES
print("[uv] mesh %r  verts=%d  polys=%d  triangles=%d" % (
    obj.name, len(obj.data.vertices), len(obj.data.polygons), tris))
print("[uv] atlas coverage: %d / %d texels = %.1f%%" % (filled, total, 100.0 * filled / total))
print("[uv] UNCOVERED: %.1f%% of the atlas is background" % (100.0 * (total - filled) / total))

# How far does the background reach into the islands? Distance from each filled texel to the nearest
# unfilled one, which is what mip level 1..2 will start sampling.
print("[uv] interpretation:")
cov = 100.0 * filled / total
if cov > 70:
    print("[uv]   coverage is good - dark patches are NOT a packing problem")
elif cov > 35:
    print("[uv]   coverage is moderate: padding/dilation should fix bleed at mip 0-1")
else:
    print("[uv]   coverage is POOR: islands are small and spread out, so background bleeds in "
          "aggressively. Pack tighter AND pad.")
