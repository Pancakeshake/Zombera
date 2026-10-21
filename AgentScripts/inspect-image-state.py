"""Report, per image in a .blend, whether it is packed, where its filepath points, and how bright it is.

Written for the padding swap's specific trap: repointing an image and calling `reload()` on a PACKED image
keeps the existing packed buffer, so the pixels do not change at all and the swap silently ships the
unpadded atlas. That is only a hazard if the image is packed AND its filepath disagrees with its contents -
so this prints packed state, filepath, and the actual pixel statistics side by side, which is what tells
"packed with padded data" apart from "packed with the stale bake".

Usage:
    blender --background --factory-startup --python inspect-image-state.py -- <file.blend> [--name SUBSTR]
"""
import sys

import bpy

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if not args:
    raise SystemExit("usage: ... -- <file.blend> [--name SUBSTR]")

PATH = args[0]
NAME = args[args.index("--name") + 1] if "--name" in args else None

bpy.ops.wm.open_mainfile(filepath=PATH)
print("IMGSTATE file=%s" % PATH)

for img in bpy.data.images:
    if img.name in ("Render Result", "Viewer Node"):
        continue
    if NAME and NAME.lower() not in img.name.lower():
        continue
    px = list(img.pixels)
    n = len(px) // 4
    lums = sorted((px[i * 4] + px[i * 4 + 1] + px[i * 4 + 2]) / 3.0 for i in range(n))
    p05 = lums[int(n * 0.05)]
    p50 = lums[int(n * 0.50)]
    p95 = lums[int(n * 0.95)]
    black = sum(1 for v in lums if v < 1.0 / 255.0)
    exists = "n/a"
    if img.filepath:
        import os
        exists = str(os.path.exists(bpy.path.abspath(img.filepath)))
    print("IMGSTATE %-34s %dx%d packed=%-5s black=%5.1f%% p05=%.4f p50=%.4f p95=%.4f"
          % (img.name, img.size[0], img.size[1], img.packed_file is not None,
             100.0 * black / max(1, n), p05, p50, p95))
    print("IMGSTATE %-34s filepath=%s (exists=%s)" % ("", img.filepath or "<none>", exists))
print("DONE_IMGSTATE")
