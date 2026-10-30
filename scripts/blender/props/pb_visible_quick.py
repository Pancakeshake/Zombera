"""Pixelwise visible check from the bake's reference/baked whole renders."""
import json
import math
import sys

import numpy as np
from PIL import Image, ImageChops, ImageStat


def srgb(c):
    return 12.92 * c if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055


def lab(rgb):
    r, g, b = (srgb(max(0, min(1, float(v)))) for v in rgb[:3])
    x = (r * .4124 + g * .3576 + b * .1805) / .95047
    y = r * .2126 + g * .7152 + b * .0722
    z = (r * .0193 + g * .1192 + b * .9505) / 1.08883
    f = lambda t: t ** (1 / 3) if t > .008856 else 7.787 * t + 16 / 116
    fx, fy, fz = f(x), f(y), f(z)
    return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz))


def de(a, b):
    la, lb = lab(a), lab(b)
    return math.sqrt(sum((x - y) ** 2 for x, y in zip(la, lb)))


def run(ref_path, bak_path, limit=12.0):
    ref = Image.open(ref_path).convert("RGBA")
    bak = Image.open(bak_path).convert("RGBA").resize(ref.size)
    a = np.asarray(ref, dtype=np.float32) / 255.0
    b = np.asarray(bak, dtype=np.float32) / 255.0
    mask = a[:, :, 3] > 0.1
    # remove fully transparent backgrounds from the baked side too
    if mask.sum() < 100:
        bg = b[0, 0, :3]
        mask = np.abs(b[:, :, :3] - bg).sum(axis=2) > 0.08
    ys, xs = np.where(mask)
    vals = np.array([de(a[y, x, :3], b[y, x, :3]) for y, x in zip(ys, xs)])
    med = float(np.median(vals)); p75 = float(np.percentile(vals, 75))
    return {"median": round(med, 2), "p75": round(p75, 2), "px": int(len(vals)),
            "limit": limit, "pass": bool(med <= limit)}


if __name__ == "__main__":
    out = sys.argv[1]
    res = run(sys.argv[2], sys.argv[3])
    json.dump(res, open(out, "w"), indent=2)
    print(json.dumps(res))
