"""Measure what the black atlas background actually costs the model, at each mip level.

Stage 2b's claim is that an unpadded bake darkens the model because filtering and mipmapping average the
atlas's empty black background into its islands. That is a claim about MIP LEVELS, and a mip-0 render in
Blender cannot show it - Cycles samples the packed image at full resolution, so the padded and unpadded
atlases look almost identical in a still. The difference lives in what a mip chain does, which is what Unity
builds on import.

So this measures the failure mode directly instead of trying to photograph it: box-downsample the atlas to
mip levels 1-5, and report the mean luminance over texels that are still mostly island. On an unpadded atlas
that mean falls away as the background black is averaged in; on the padded copy of the SAME bake it holds.

Both images come from the same bake, so any difference is the padding and nothing else. The mip-0 ratio is
printed separately because that is the brightness gain stage 2b applied, not the padding - comparing level 0
to level N is what isolates the background bleed from the gain.

  blender --background --factory-startup --python AgentScripts/MeasureMipDarkening.py -- \
      --unpadded <baked basecolor.png> --padded <padded basecolor.png> [--json <report.json>]
"""

import argparse
import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="MeasureMipDarkening")
p.add_argument("--unpadded", required=True)
p.add_argument("--padded", required=True)
p.add_argument("--levels", type=int, default=5)
p.add_argument("--json", default=None)
opts = p.parse_args(args)


def load_lum(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    px = list(img.pixels)
    lum = [(px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(w * h)]
    name = img.name
    bpy.data.images.remove(img)
    return w, h, lum, name


def half(vals, w, h):
    nw, nh = w // 2, h // 2
    out = [0.0] * (nw * nh)
    for y in range(nh):
        row0 = 2 * y * w
        row1 = row0 + w
        base = y * nw
        for x in range(nw):
            c = 2 * x
            out[base + x] = (vals[row0 + c] + vals[row0 + c + 1] + vals[row1 + c] + vals[row1 + c + 1]) / 4.0
    return nw, nh, out


uw, uh, u_lum, u_name = load_lum(opts.unpadded)
pw, ph, p_lum, p_name = load_lum(opts.padded)
if (uw, uh) != (pw, ph):
    raise SystemExit("size mismatch: %dx%d vs %dx%d" % (uw, uh, pw, ph))

# The island mask comes from the UNPADDED atlas: it is the geometry of the bake, unchanged by padding. A texel
# is island if the unpadded atlas carries any colour there, which is exactly the set the bake wrote.
mask = [1.0 if v >= 0.01 else 0.0 for v in u_lum]
island_pct = 100.0 * sum(mask) / len(mask)

print("MEASURE %s vs %s  (%dx%d, island coverage %.2f%%)" % (u_name, p_name, uw, uh, island_pct))

levels = []
w, h = uw, uh
uw_, uh_, ul, pl, mk = uw, uh, list(u_lum), list(p_lum), list(mask)
for level in range(opts.levels + 1):
    if level > 0:
        uw_, uh_, ul = half(ul, uw_, uh_)
        _, _, pl = half(pl, uw_, uh_)
        _, _, mk = half(mk, uw_, uh_)
    # Only texels that are still majority island: those are what the surface actually samples.
    sel = [i for i in range(len(mk)) if mk[i] >= 0.5]
    if not sel:
        break
    u_mean = sum(ul[i] for i in sel) / len(sel)
    p_mean = sum(pl[i] for i in sel) / len(sel)
    ratio = (p_mean / u_mean) if u_mean > 0 else float("inf")
    levels.append({"level": level, "size": [uw_, uh_], "island_texels": len(sel),
                   "unpadded_mean": round(u_mean, 5), "padded_mean": round(p_mean, 5),
                   "padded_over_unpadded": round(ratio, 4)})
    print("  mip %d  %4dx%-4d  island texels %6d  unpadded %.5f  padded %.5f  ratio %.3f"
          % (level, uw_, uh_, len(sel), u_mean, p_mean, ratio))

if len(levels) >= 2:
    l0 = levels[0]["padded_over_unpadded"]
    worst = max(levels, key=lambda e: e["padded_over_unpadded"])
    print("")
    print("  mip-0 ratio %.3f is the stage-2b brightness gain, not the padding." % l0)
    print("  background bleed at mip %d: padded island mean is %.1f%% brighter than unpadded (x%.3f),"
          % (worst["level"], 100.0 * (worst["padded_over_unpadded"] - 1.0), worst["padded_over_unpadded"]))
    print("  i.e. %.1f%% of the unpadded island brightness had been averaged away."
          % (100.0 * (1.0 - 1.0 / worst["padded_over_unpadded"])))
else:
    print("  WARNING: not enough mip levels to separate the gain from the bleed")

if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump({"unpadded": opts.unpadded, "padded": opts.padded, "levels": levels}, fh, indent=2)
    print("MEASURE report: %s" % opts.json)
print("DONE_MIP_MEASURE")
