"""Measure how far the padding must travel on the 2048 bake, and how much of the atlas is empty.

READ ONLY. This exists because `pad_baked_textures.py` walks the atlas in pure Python, which on a 2048
image is 4.2M texels per ring - minutes per channel. The bake itself takes 12 s and Cycles' own bake
`margin` is a native dilation, so the cheapest correct answer is usually "re-bake with a bigger margin".
That choice needs the number first, and the number is one numpy BFS.

    blender -b --factory-startup --python AgentScripts/helmet/measure_bake_reach.py -- ^
        --dir clothes-fit/helmet/rebake-2048

The mask matches `pad_baked_textures.make_filled_mask` exactly (transparent, pure black, and flat normal
all count as empty), so a reach measured here is the same budget that script would demand.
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
p.add_argument("--limit", type=int, default=4096)
opts = p.parse_args(args)


def load_rgba(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    a = buf.reshape(h, w, 4)
    bpy.data.images.remove(img)
    return a


def filled_mask(a):
    """The same three tests pad_baked_textures uses: alpha, pure black, flat normal."""
    r, g, b, al = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    transparent = al <= 0.004
    black = (r + g + b) <= 0.004
    flat_normal = (np.abs(r - 0.5) < 0.02) & (np.abs(g - 0.5) < 0.02) & (np.abs(b - 1.0) < 0.02)
    return ~(transparent | black | flat_normal)


def reach(filled, limit):
    """Rings needed until every empty texel has a filled neighbour somewhere up the chain."""
    cur = filled
    total = filled.sum()
    if total == 0:
        return 0, 0
    for d in range(1, limit + 1):
        nxt = cur.copy()
        nxt[1:, :] |= cur[:-1, :]
        nxt[:-1, :] |= cur[1:, :]
        nxt[:, 1:] |= cur[:, :-1]
        nxt[:, :-1] |= cur[:, 1:]
        n = nxt.sum()
        if n == total:
            return d, 0          # nothing grew: the remaining empty region is disconnected
        if n == cur.size:
            return d, 1          # everything reached
        cur = nxt
        total = n
    return limit, -1             # hit the limit


for name in sorted(os.listdir(opts.dir)):
    if not name.lower().endswith(".png"):
        continue
    path = os.path.join(opts.dir, name)
    a = load_rgba(path)
    m = filled_mask(a)
    cov = m.sum() / float(m.size)
    d, done = reach(m, opts.limit)
    note = {0: "no islands", 1: "all reached", -1: "LIMIT HIT"}.get(done, "DISCONNECTED")
    lum = (a[..., 0] + a[..., 1] + a[..., 2]) / 3.0
    island_lum = lum[m] if m.any() else np.zeros(1)
    print("IMAGE %-40s %dx%d coverage=%.1f%% reach=%d %s island-lum p05=%.3f p50=%.3f p95=%.3f"
          % (name, a.shape[1], a.shape[0], 100 * cov, d, note,
             float(np.percentile(island_lum, 5)), float(np.percentile(island_lum, 50)),
             float(np.percentile(island_lum, 95))), flush=True)
print("DONE_REACH")
