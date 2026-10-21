"""Measure the images a blend's material ACTUALLY samples - the check stage 2b can silently fail.

docs/zombie-retopo-pipeline.md records the trap: the PNG on disk verifies as padded while the .blend still
carries the unpadded atlas, so a file that looks fixed ships dark. That happened when a packed image was
saved but not unpacked first (`save()` writes the file, the following `reload()` keeps the existing packed
buffer, and `pack_all()` re-packs the stale data). Nothing on disk can detect it - only reading the image
out of the .blend can.

So this reports, per image, the statistics that separate a padded atlas from an unpadded one:

    black%   fraction of texels with r+g+b <= 0.006   (an unpadded bake's background)
    empty%   fraction with no usable colour, using pad_baked_textures.py's own definition - black OR
             alpha<=0.004 OR a flat normal (0.5, 0.5, 1.0). This is the number the padding is meant to
             drive to zero, and the flat-normal case is why a normal map reports 0 padded texels if it is
             not counted.
    p05/p50/p95  luminance percentiles over the whole image, so the gain is visible.

Read-only: never saves.

  blender --background --factory-startup --python AgentScripts/VerifyPaddedTextures.py -- \
      --blend <padded.blend> --object "Swat Helmet" [--json <report.json>]
"""

import argparse
import json
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser(prog="VerifyPaddedTextures")
p.add_argument("--blend", required=True)
p.add_argument("--object", required=True)
p.add_argument("--json", default=None)
opts = p.parse_args(args)

bpy.ops.wm.open_mainfile(filepath=opts.blend)

obj = bpy.data.objects.get(opts.object)
if obj is None:
    raise SystemExit("object %r not found in %s" % (opts.object, opts.blend))

images = []
for mat in obj.data.materials:
    if mat is None or not mat.use_nodes:
        continue
    for node in mat.node_tree.nodes:
        if node.type == "TEX_IMAGE" and node.image is not None and node.image.size[0] > 0:
            if node.image.name not in [i.name for i in images]:
                images.append(node.image)

if not images:
    raise SystemExit("no image textures on %r's material - nothing to verify" % opts.object)

report = {"blend": opts.blend, "object": opts.object, "images": {}}
print("VERIFY %s / %s : %d image(s) via %d material(s)"
      % (opts.blend.rsplit("\\", 1)[-1], opts.object, len(images), len(obj.data.materials)))

for img in images:
    w, h = img.size
    px = list(img.pixels)
    n = w * h
    black = 0
    empty = 0
    lum = []
    for i in range(n):
        r = px[i * 4]
        g = px[i * 4 + 1]
        b = px[i * 4 + 2]
        a = px[i * 4 + 3]
        s = r + g + b
        if s <= 0.006:
            black += 1
        is_flat_normal = abs(r - 0.5) < 0.02 and abs(g - 0.5) < 0.02 and abs(b - 1.0) < 0.02
        if a <= 0.004 or s <= 0.006 or is_flat_normal:
            empty += 1
        lum.append(s / 3.0)
    lum.sort()
    p05 = lum[int(n * 0.05)]
    p50 = lum[n // 2]
    p95 = lum[int(n * 0.95)]
    entry = {
        "size": [w, h],
        "packed": bool(img.packed_file),
        "filepath": img.filepath,
        "black_pct": round(100.0 * black / n, 2),
        "empty_pct": round(100.0 * empty / n, 2),
        "p05": round(p05, 4),
        "p50": round(p50, 4),
        "p95": round(p95, 4),
    }
    report["images"][img.name] = entry
    print("  %-34s %dx%d %-8s black=%5.2f%% empty=%5.2f%% lum p05=%.4f p50=%.4f p95=%.4f  %s"
          % (img.name, w, h, "packed" if entry["packed"] else "on disk",
             entry["black_pct"], entry["empty_pct"], p05, p50, p95,
             img.filepath.rsplit("\\", 1)[-1] if img.filepath else "-"))

if opts.json:
    with open(opts.json, "w", encoding="utf-8") as fh:
        json.dump(report, fh, indent=2)
    print("VERIFY report: %s" % opts.json)
print("DONE_VERIFY_PADDED")
