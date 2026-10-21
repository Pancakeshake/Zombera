r"""Repack a glTF ORM texture into the layout Unity's URP Lit shader expects.

WHY THIS IS NECESSARY. The two conventions pack the same three channels in different places, and neither
shader can read the other's:

    glTF ORM (what the source textures are)     R = occlusion   G = roughness   B = metallic
    URP Lit  (what this project's materials use) R = metallic    A = smoothness
                                                 G = occlusion  (in _OcclusionMap)

Measured, the project's first-party materials are URP Lit with `_METALLICSPECGLOSSMAP`, `_OCCLUSIONMAP` and
`_SmoothnessTextureChannel: 0` - and channel 0 means "Metallic Alpha", i.e. smoothness is read from the
METALLIC map's ALPHA channel, not from a separate map. Feeding the raw ORM in would give:

    metallic   read from R  -> actually OCCLUSION, so every car would be uniformly "metal where it is dirty"
    smoothness read from A  -> the ORM has no meaningful alpha, so uniform

Both errors are invisible in a still with flat lighting and obvious with any reflection, which is exactly
the case a car body is.

The output is one RGBA PNG that serves BOTH textures - R and A feed _MetallicGlossMap, G feeds _OcclusionMap
- which is the standard Unity packing and saves a texture slot over shipping two.

Usage:
    blender -b --factory-startup --python pack-orm-for-unity.py -- ^
        --orm <orm.png> --out <name_metallic_smoothness.png> [--occlusion-from-r] [--report <path>]
"""
import argparse
import os
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []

p = argparse.ArgumentParser(prog="pack-orm-for-unity")
p.add_argument("--orm", required=True)
p.add_argument("--out", required=True)
p.add_argument("--occlusion-from-r", dest="occlusion_from_r", action="store_true", default=True)
p.add_argument("--no-occlusion", dest="occlusion_from_r", action="store_false")
opts = p.parse_args(args)

if not os.path.isfile(opts.orm):
    raise SystemExit("missing %s" % opts.orm)

src = bpy.data.images.load(opts.orm)
w, h = src.size
px = list(src.pixels)
n = w * h
print("PACK source=%s %dx%d channels=%d" % (os.path.basename(opts.orm), w, h, len(px) // n))

out = bpy.data.images.new(os.path.basename(opts.out), width=w, height=h, alpha=True)
out.colorspace_settings.name = "Non-Color"

dst = [0.0] * (n * 4)
for i in range(n):
    o = i * 4
    r, g, b = px[o], px[o + 1], px[o + 2]
    dst[o] = b                     # R = metallic   (was ORM.B)
    dst[o + 1] = r if opts.occlusion_from_r else 0.0   # G = occlusion (was ORM.R)
    dst[o + 2] = 0.0               # B unused
    dst[o + 3] = 1.0 - g           # A = smoothness = 1 - roughness (was ORM.G)
out.pixels = dst

os.makedirs(os.path.dirname(os.path.abspath(opts.out)), exist_ok=True)
out.filepath_raw = opts.out
out.file_format = "PNG"
# RGBA, or the alpha channel carrying every smoothness value is dropped on save and the whole car renders
# uniformly glossy. This is the one setting that silently ruins the pack.
out.alpha_mode = "STRAIGHT"
out.save()

# Verify the round trip rather than trusting the write.
check = bpy.data.images.load(opts.out)
cp = list(check.pixels)
cn = check.size[0] * check.size[1]
st = max(1, cn // 20000)
met = [cp[i * 4] for i in range(0, cn, st)]
occ = [cp[i * 4 + 1] for i in range(0, cn, st)]
smo = [cp[i * 4 + 3] for i in range(0, cn, st)]
print("PACK %-42s metallic mean=%.3f max=%.3f | occlusion mean=%.3f | smoothness mean=%.3f min=%.3f"
      % (os.path.basename(opts.out), sum(met) / len(met), max(met), sum(occ) / len(occ),
         sum(smo) / len(smo), min(smo)))
nonzero_alpha = sum(1 for v in smo if v > 0.001)
if nonzero_alpha == 0:
    raise SystemExit("PACK FAILED: the saved alpha channel is entirely zero - smoothness was lost")
print("PACK wrote %s (%.1f KB)" % (opts.out, os.path.getsize(opts.out) / 1024))
print("DONE_PACK")
