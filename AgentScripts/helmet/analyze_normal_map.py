"""Analyse a normal map against the mesh's UV coverage: tilt inside the islands vs the padded background.

    blender -b clothes-fit\helmet\fitted-tex-2048.blend \
        --python AgentScripts\helmet\analyze_normal_map.py -- ^
        --normal clothes-fit\helmet\authored\Swat Helmet_normal_geometry_2048.png --mask-out clothes-fit\helmet\authored\bad-mask.png

WHY. A normal-map statistic over the whole atlas is nearly meaningless here: only ~58% of the atlas is UV
coverage and the rest is padding, which copies whichever border normal was nearest. An inverted-normal
outlier on one island border therefore gets replicated hundreds of times across the background and can
dominate a p95. The question that matters is whether the SHADED SURFACE is sane, so the tilt is reported
over the covered texels, and a mask image shows where any bad texels are.
"""

import argparse
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--normal", required=True)
p.add_argument("--helmet", default="Swat Helmet_M")
p.add_argument("--res", type=int, default=2048)
p.add_argument("--bad-tilt", dest="bad_tilt", type=float, default=75.0)
p.add_argument("--mask-out", dest="mask_out", default=None)
opts = p.parse_args(args)
RES = opts.res

helmet = bpy.data.objects[opts.helmet]
deps = bpy.context.evaluated_depsgraph_get()
ev = helmet.evaluated_get(deps)
me = ev.to_mesh()
me.calc_loop_triangles()
uv = np.array([tuple(d.uv) for d in me.uv_layers.active.data], dtype=np.float64)
covered = np.zeros((RES, RES), dtype=bool)
for t in me.loop_triangles:
    t0, t1, t2 = (uv[list(t.loops)] * RES)
    x0, x1 = max(0, int(min(t0[0], t1[0], t2[0]))), min(RES, int(np.ceil(max(t0[0], t1[0], t2[0]))))
    y0, y1 = max(0, int(min(t0[1], t1[1], t2[1]))), min(RES, int(np.ceil(max(t0[1], t1[1], t2[1]))))
    if x1 <= x0 or y1 <= y0:
        continue
    d = (t1[0] - t0[0]) * (t2[1] - t0[1]) - (t2[0] - t0[0]) * (t1[1] - t0[1])
    if abs(d) < 1e-12:
        continue
    gx, gy = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
    a = ((gx - t0[0]) * (t2[1] - t0[1]) - (t2[0] - t0[0]) * (gy - t0[1])) / d
    b = ((t1[0] - t0[0]) * (gy - t0[1]) - (gx - t0[0]) * (t1[1] - t0[1])) / d
    inside = (a >= -1e-9) & (b >= -1e-9) & (1.0 - a - b >= -1e-9)
    covered[y0:y1, x0:x1] |= inside
ev.to_mesh_clear()
print("COVERAGE %.1f%% of the atlas" % (100.0 * covered.mean()))

img = bpy.data.images.load(os.path.abspath(opts.normal))
img.colorspace_settings.name = "Non-Color"
buf = np.empty(RES * RES * 4, dtype=np.float32)
img.pixels.foreach_get(buf)
n = buf.reshape(RES, RES, 4)[..., :3] * 2.0 - 1.0
bpy.data.images.remove(img)
ln = np.linalg.norm(n, axis=-1)
tilt = np.degrees(np.arccos(np.clip(n[..., 2] / np.maximum(ln, 1e-9), -1, 1)))
painted = ln > 0.2

for label, mask in (("covered", covered & painted), ("padded", (~covered) & painted)):
    if not mask.any():
        continue
    t = tilt[mask]
    print("TILT %-8s p50=%.1f p95=%.1f p99=%.1f max=%.1f  over-%.0f%%=%.2f%%"
          % (label, np.percentile(t, 50), np.percentile(t, 95), np.percentile(t, 99), t.max(),
             opts.bad_tilt, 100.0 * float((t > opts.bad_tilt).mean())))

bad = (tilt > opts.bad_tilt) & painted
print("BAD %d texels (%.2f%% of the atlas, %.2f%% of covered)"
      % (int(bad.sum()), 100.0 * bad.mean(), 100.0 * bad[covered].mean() if covered.any() else 0.0))

if opts.mask_out:
    rgba = np.ones((RES * RES, 4), dtype=np.float32)
    rgba[:, 0] = np.where(covered.ravel(), 0.25, 0.08)
    rgba[:, 1] = np.where(covered.ravel(), 0.25, 0.08)
    rgba[:, 2] = np.where(covered.ravel(), 0.28, 0.10)
    rgba[bad.ravel(), 0] = 1.0
    rgba[bad.ravel(), 1] = 0.1
    rgba[bad.ravel(), 2] = 0.1
    out = bpy.data.images.new("bad", width=RES, height=RES, alpha=True)
    out.colorspace_settings.name = "Non-Color"
    out.pixels.foreach_set(rgba.ravel())
    out.filepath_raw = os.path.abspath(opts.mask_out)
    out.file_format = "PNG"
    out.save()
    print("WROTE %s" % opts.mask_out)
print("DONE_ANALYZE")
