"""Measure the source albedo and the baked albedo in Blender's own colour space.

`qr_bake_textures.py` runs inside Blender, so if the source image is being read into linear and then
written back out as though it were already sRGB, the bake comes out dark by roughly (1/2.2) twice over.
Comparing the two images *in Blender* separates "the bake is wrong" from "Unity/Pillow is reading it
wrong", which an external measurement cannot do.

Usage:
    blender -b --factory-startup --python scripts/blender/measure_bake_colorspace.py -- ^
        --source <source texture> --baked <baked atlas> [--report <json>]
"""
import argparse
import json
import sys

import bpy


def log(m):
    print("[cs] %s" % m, flush=True)
    sys.stdout.flush()


def parse_opts():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    p = argparse.ArgumentParser(prog="measure_bake_colorspace")
    p.add_argument("--source", required=True)
    p.add_argument("--baked", required=True)
    p.add_argument("--report", default=None)
    return p.parse_args(args)


def measure(path, label):
    img = bpy.data.images.load(path)
    cs = img.colorspace_settings.name
    px = list(img.pixels)
    n = len(px) // 4
    stride = max(1, n // 40000)

    # `img.pixels` is FLOAT LINEAR for every image, whatever its file's colour space, so this is the
    # one place the two images can be compared without a conversion guess in between.
    lum = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(0, n, stride))
    m = len(lum)

    def pct(p):
        return lum[min(m - 1, int(m * p / 100))]

    mean = sum(lum) / m
    log("%-30s colorspace=%-8s size=%dx%d  LINEAR lum mean=%.4f p05=%.4f p50=%.4f p95=%.4f"
        % (label, cs, img.size[0], img.size[1], mean, pct(5), pct(50), pct(95)))
    out = {"label": label, "path": path, "colorspace": cs,
           "size": [img.size[0], img.size[1]],
           "linear_mean": round(mean, 5), "p05": round(pct(5), 5),
           "p50": round(pct(50), 5), "p95": round(pct(95), 5)}
    bpy.data.images.remove(img)
    return out


def main():
    opts = parse_opts()
    src = measure(opts.source, "source albedo")
    bak = measure(opts.baked, "baked atlas")

    ratio = bak["linear_mean"] / src["linear_mean"] if src["linear_mean"] else 0.0
    log("linear ratio baked/source = %.4f" % ratio)
    log("  ~1.00  -> the bake preserves albedo; darkness is in the source or the sampling")
    log("  ~0.45  -> the bake wrote sRGB-encoded values into a linear buffer (one extra decode)")
    log("  ~0.20  -> the bake decoded twice (source read as sRGB, then re-encoded wrongly)")

    if opts.report:
        with open(opts.report, "w", encoding="utf-8") as fh:
            json.dump({"source": src, "baked": bak, "linear_ratio": round(ratio, 5)}, fh, indent=2)
        log("report: %s" % opts.report)
    log("DONE_CS")


main()
