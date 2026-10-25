"""Measure how much the normal map contributes to the helmet's patchy lighting, per strength setting.

    blender -b --factory-startup --python AgentScripts/helmet/measure_normal_sweep.py -- ^
        --dir clothes-fit/helmet/sheet-probe-shipped --view front

The mask is built from TWO passes at once: a pixel counts as helmet when it is dark in the lit pass AND dark
in the albedo pass. The body is pink and the backdrop is light grey in both, so the intersection isolates the
helmet without needing a matte render at this framing.

`blotch8` / `blotch64` are the std of the luminance after an 8-px / 64-px box blur - a patch is a
low-frequency excursion, so this is the number that tracks what the eye calls "dark patches".
"""

import argparse
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--dir", required=True)
p.add_argument("--view", default="front")
p.add_argument("--strengths", default="1.00,0.50,0.25,0.00")
opts = p.parse_args(args)


def load(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    a = buf.reshape(h, w, 4)[..., :3]
    bpy.data.images.remove(img)
    return a


def lum(a):
    return a @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)


def box(img, r):
    pad = np.pad(img, r + 1, mode="edge")
    c = np.pad(pad.cumsum(0).cumsum(1), ((1, 0), (1, 0)))
    k = 2 * r + 1
    h, w = img.shape
    return (c[k:k + h, k:k + w] - c[0:h, k:k + w] - c[k:k + h, 0:w] + c[0:h, 0:w]) / float(k * k)


lit = os.path.join(opts.dir, "%s-lit.png" % opts.view)
albedo = os.path.join(opts.dir, "%s-albedo.png" % opts.view)
mask = (lum(load(lit)) < 0.45) & (lum(load(albedo)) < 0.45)
print("MASK helmet %d px (%.1f%% of frame)" % (mask.sum(), 100.0 * mask.sum() / mask.size))

rows = []
for s in [v.strip() for v in opts.strengths.split(",") if v.strip()]:
    name = "lit" if s == "1.00" else "n%s" % s
    path = os.path.join(opts.dir, "%s-%s.png" % (opts.view, name))
    if not os.path.exists(path):
        print("SKIP strength %s (no %s)" % (s, path))
        continue
    l = lum(load(path))
    ln = l[mask]
    b8 = float(np.std(box(l, 8)[mask]))
    b64 = float(np.std(box(l, 64)[mask]))
    rows.append((s, float(np.percentile(ln, 5)), float(np.percentile(ln, 50)),
                 float(np.percentile(ln, 95)), b8, b64))
    print("STRENGTH %-5s p05=%.3f p50=%.3f p95=%.3f blotch8=%.4f blotch64=%.4f"
          % rows[-1])

if rows:
    base = rows[0]
    print("--- change vs strength 1.00 ---")
    for s, p05, p50, p95, b8, b64 in rows[1:]:
        print("STRENGTH %-5s blotch8 %+.1f%%  blotch64 %+.1f%%  p50 %+.3f"
              % (s, 100.0 * (b8 / base[4] - 1.0), 100.0 * (b64 / base[5] - 1.0), p50 - base[2]))
print("DONE_SWEEP")
