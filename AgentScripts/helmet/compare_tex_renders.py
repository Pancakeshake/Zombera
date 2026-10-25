"""Measure the 1024 vs 2048 texture bakes on PIXEL-IDENTICAL renders, so the comparison is honest.

    blender -b --factory-startup --python AgentScripts/helmet/compare_tex_renders.py -- ^
        --old clothes-fit/helmet/tex --new clothes-fit/helmet/tex-2048 --tag M

WHY THIS EXISTS. "Dark patches" is an eyeball judgement, and an eyeball judgement cannot tell a real
change from a re-render. Both directories come from the same case blend geometry, the same camera and the
same three lights (`render_helmet_tex.py`), so any per-pixel difference is the material/UV change and
nothing else.

MASK. Taken from the `matte` render (body hidden, transparent film -> alpha is the helmet silhouette),
never from the textured images. Masking on a texture render lets the texture decide which pixels it is
judged on, and a brightness threshold also catches the pink body: the first version of this script
measured a 43%-of-frame "helmet" mask and reported the two bakes as identical on that diluted average.

METRICS, and what each one is for:
  p05/p50/p95 lum   tone of the helmet under identical light
  near-black %      texels the albedo cannot lift off black at all
  patch %           pixels >40% darker than their own 16-px neighbourhood - a LOCAL dark blob, which is
                    the shape a UV/texture fault takes
  detail            std of (lum - 1-px blur): high-frequency energy, i.e. how much fine texture survived
  blotch 8 / 64     std of the albedo after an 8-px / 64-px blur. The ALBEDO pass is emitted colour with
                    no shading, so large-scale variation in it cannot be geometry or lighting - it is the
                    texture itself. A blurry, mottled bake scores high here at 64 px.
"""

import argparse
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--old", required=True)
p.add_argument("--new", required=True)
p.add_argument("--tag", default="M")
p.add_argument("--views", default="front,three_quarter,side")
opts = p.parse_args(args)


def load(path, channels=4):
    img = bpy.data.images.load(path)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    a = buf.reshape(h, w, 4)
    bpy.data.images.remove(img)
    return a[..., :channels] if channels == 3 else a


def lum(rgb):
    return rgb @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)


def box(img, r):
    """Mean over a (2r+1)^2 window via summed-area tables - no scipy in Blender's python."""
    pad = np.pad(img, r + 1, mode="edge")
    c = np.pad(pad.cumsum(0).cumsum(1), ((1, 0), (1, 0)))
    k = 2 * r + 1
    h, w = img.shape
    return (c[k:k + h, k:k + w] - c[0:h, k:k + w] - c[k:k + h, 0:w] + c[0:h, 0:w]) / float(k * k)


def fmt(tag, d):
    return ("  %-8s %-3s p05=%.3f p50=%.3f p95=%.3f nearblack=%5.1f%% patch=%4.1f%% detail=%.4f "
            "blotch8=%.4f blotch64=%.4f"
            % (d.get("mode", tag), d["tag"], d["p05"], d["p50"], d["p95"], d["nearblack"],
               d["patch"], d["detail"], d["b8"], d["b64"]))


def measure(path, mask):
    rgb = load(path, 3)
    l = lum(rgb)
    lf1 = box(l, 1)
    lf16 = box(l, 16)
    ln = l[mask]
    return dict(p05=float(np.percentile(ln, 5)), p50=float(np.percentile(ln, 50)),
                p95=float(np.percentile(ln, 95)),
                nearblack=100.0 * float(np.mean(ln < 0.02)),
                patch=100.0 * float(np.mean(ln < 0.6 * lf16[mask])),
                detail=float(np.std(ln - lf1[mask])),
                b8=float(np.std(box(l, 8)[mask])), b64=float(np.std(box(l, 64)[mask])),
                _rgb=rgb)


summary = []
for view in [v.strip() for v in opts.views.split(",") if v.strip()]:
    matte_path = os.path.join(opts.new, "%s-matte-%s.png" % (opts.tag, view))
    if not os.path.exists(matte_path):
        print("SKIP %-14s no matte render (%s)" % (view, matte_path))
        continue
    mask = load(matte_path)[..., 3] > 0.5
    area = int(mask.sum())
    print("VIEW %-14s helmet %6d px  (%.1f%% of frame)" % (view, area, 100.0 * area / mask.size))
    for mode in ("lit", "albedo"):
        a = measure(os.path.join(opts.old, "%s-%s-%s.png" % (opts.tag, mode, view)), mask)
        b = measure(os.path.join(opts.new, "%s-%s-%s.png" % (opts.tag, mode, view)), mask)
        for d, which in ((a, "old"), (b, "new")):
            d["mode"] = mode
            d["tag"] = which
            print(fmt(mode, d))
        delta = float(np.mean(np.abs(lum(a["_rgb"])[mask] - lum(b["_rgb"])[mask])))
        print("  %-8s mean|old-new| over the helmet = %.4f lum" % ("", delta))
        summary.append((mode, view, a["b64"], b["b64"], a["patch"], b["patch"],
                        a["detail"], b["detail"], delta))
print("DONE_COMPARE")
