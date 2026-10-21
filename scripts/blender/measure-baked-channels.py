"""Measure the actual pixel content of baked channel PNGs, so an empty bake cannot pass as a success.

WHY THIS EXISTS. Every stage in the retopo pipeline reports success based on the operation not raising, and
a bake that writes a uniformly black image raises nothing. On the Sedan the metallic channel baked to
`min=0.0000 max=0.0000 mean=0.0000` across the whole 2048 atlas and the pipeline logged
`BAKED metallic -> ...png` followed by a green `4/5 export`. The only symptom was that
`pad_baked_textures.py` skipped the file with `NO ISLANDS (fully empty)`, which reads as a note about the
asset rather than a failure of the stage.

The distinction this tool makes is between three states that all look alike in a log:

    EMPTY      every sampled texel is ~0 - the bake did not capture anything (a bug)
    FULL       nearly every texel is non-zero, including the atlas background (padding ran over it)
    PARTIAL    islands non-zero with empty background - what a correct un-padded bake looks like

`min`/`max`/`mean` alone are not enough to tell them apart, because a legitimate dielectric material is
also mostly zero. The comparison that settles it is against the SOURCE map - if the source has metal and
the bake has none, the bake is wrong.

Usage:
    blender -b --factory-startup --python measure-baked-channels.py -- <png> [png ...]
    blender -b --factory-startup --python measure-baked-channels.py -- --stride 97 a.png b.png
"""
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- [--stride N] <png> [png ...]")

STRIDE = 53
while args and args[0] == "--stride":
    STRIDE = int(args[1])
    args = args[2:]
if not args:
    raise SystemExit("no image paths given")

print("CHSTATS stride=%d  images=%d" % (STRIDE, len(args)))
print("CHSTATS %-46s %8s %8s %8s %10s  %s" % ("image", "min", "max", "mean", "nonzero", "state"))

empty = []
for path in args:
    if not os.path.exists(path):
        print("CHSTATS %-46s MISSING" % os.path.basename(path))
        continue
    name = os.path.basename(path)
    try:
        img = bpy.data.images.load(path)
    except Exception as exc:  # noqa: BLE001
        print("CHSTATS %-46s LOAD FAILED: %s" % (name, exc))
        continue
    px = list(img.pixels)
    total = len(px) // 4
    # Sample the full RGBA-luminance, not just red: a normal map's mean red is ~0.5 by construction and a
    # metallic map is greyscale, so luminance answers "is there anything here" for every channel type.
    vals = []
    for i in range(0, total, STRIDE):
        o = i * 4
        vals.append((px[o] + px[o + 1] + px[o + 2]) / 3.0)
    nz = sum(1 for v in vals if v > 0.002)
    lo, hi = min(vals), max(vals)
    mean = sum(vals) / len(vals)
    frac = nz / len(vals)
    if nz == 0:
        state = "EMPTY  <-- bake captured nothing"
        empty.append(name)
    elif frac > 0.98:
        state = "FULL   (padded or no empty background)"
    else:
        state = "PARTIAL (%.1f%% coverage)" % (frac * 100.0)
    print("CHSTATS %-46s %8.4f %8.4f %8.4f %6d/%-6d  %s"
          % (name, lo, hi, mean, nz, len(vals), state))
    bpy.data.images.remove(img)

if empty:
    print("CHSTATS EMPTY_CHANNELS %s" % empty)
print("DONE_CHSTATS")
