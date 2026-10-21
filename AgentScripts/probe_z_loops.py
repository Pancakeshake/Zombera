"""Find horizontal edge loops by histogramming vertex Z, with no ring walking at all.

WHY NOT WALK RINGS. probe_ring_census.py follows edge -> opposite edge of the quad -> next face, and marks
whole chains as seen while doing it. Measured on the Quad Remesher body it returned 338 rings that ALL span
~1.97 m of a 1.99 m body - i.e. it followed vertical grid lines and consumed their edges, which then hid the
perpendicular rings. That is a fault in the instrument, and it reported "horizontal_rings=0" just as
confidently as it would have reported a real zero.

WHY Z SPIKES WORK. On a quad mesh, a horizontal loop is a ring of vertices that share a Z within a few
millimetres. So the vertex Z histogram is not smooth - it BUNCHES into spikes at exactly the loop heights.
That is a property of the coordinates, not of any traversal, so it cannot wander off down a limb. The cost
is that it proves loops EXIST without saying whether they close, which is enough to decide whether cutting a
garment shell from this mesh is worth attempting.

Usage:
    blender --background --factory-startup --python probe_z_loops.py -- <file.blend> [--obj NAME] [--bin 0.004]
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--obj NAME] [--bin METRES]")


def opt(name, default):
    return args[args.index(name) + 1] if name in args else default


path = args[0]
obj_name = opt("--obj", "UMA_Human_Male")
bin_size = float(opt("--bin", "0.004"))

bpy.ops.wm.open_mainfile(filepath=path)
obj = bpy.data.objects.get(obj_name)
if obj is None or obj.type != "MESH":
    raise SystemExit("no mesh %r in %s" % (obj_name, path))

mw = obj.matrix_world
zs = sorted((mw @ v.co).z for v in obj.data.vertices)
lo, hi = zs[0], zs[-1]

quads = sum(1 for p in obj.data.polygons if len(p.vertices) == 4)
print("ZLOOP obj=%s verts=%d polys=%d quads=%d (%.1f%%) height=%.3f..%.3f"
      % (obj_name, len(obj.data.vertices), len(obj.data.polygons), quads,
         100.0 * quads / max(1, len(obj.data.polygons)), lo, hi))

nbins = max(1, int((hi - lo) / bin_size) + 1)
counts = [0] * nbins
for z in zs:
    idx = min(nbins - 1, int((z - lo) / bin_size))
    counts[idx] += 1

mean = sum(counts) / nbins
# A loop shows up as a bin that is a LOCAL MAXIMUM and clearly above its neighbours. Requiring both
# neighbours to be lower removes the plateaus that a flat surface would otherwise contribute.
peaks = []
for i in range(1, nbins - 1):
    c = counts[i]
    if c < 4 or c <= counts[i - 1] or c <= counts[i + 1]:
        continue
    ratio = c / max(1.0, mean)
    if ratio >= 2.0:
        peaks.append((c, lo + (i + 0.5) * bin_size, ratio))

peaks.sort(reverse=True)
print("ZLOOP bins=%d mean=%.1f peaks_over_2x_mean=%d" % (nbins, mean, len(peaks)))
print("ZLOOP --- strongest Z clusters (loop candidates), top 20 ---")
for c, z, ratio in peaks[:20]:
    print("ZLOOP   z=%.3f  verts=%d  %.1fx mean" % (z, c, ratio))

# The bands a T-shirt actually needs: hem, chest, and the sleeve/armpit region.
for label, z0, z1 in (("hem 0.85-1.05", 0.85, 1.05), ("chest 1.30-1.50", 1.30, 1.50),
                      ("shoulder 1.50-1.65", 1.50, 1.65)):
    band = [(z, c, r) for c, z, r in peaks if z0 <= z <= z1]
    print("ZLOOP band %-18s peaks=%d %s"
          % (label, len(band), ["%.3f(%d)" % (z, c) for z, c, r in band[:6]]))

print("DONE_ZLOOP")
