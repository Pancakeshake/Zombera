"""Crop the helmet out of a full-body render, zoom it by an integer factor, and save the crop.

    blender -b --factory-startup --python AgentScripts/helmet/crop_helmet.py -- ^
        --dir clothes-fit/helmet/sheet-probe-shipped --names front-lit,front-albedo,front-flat --zoom 5

WHY: the user's "dark patches" judgement came from the pipeline's FULL-BODY sheet, where the helmet is
about 100 px tall. A 1200-px close-up cannot answer what a 100-px helmet looks like, and that is exactly
where mip filtering would show a bad atlas. So the comparison has to happen at the size the patch was
reported at, then be zoomed NEAREST-NEIGHBOUR so the pixels being judged stay the pixels that shipped.

The crop box is measured once, from a DARK-pixel mask in the top third of the first image (the helmet is
the only dark thing up there: the body is pink and the backdrop light grey), and then reused for the
sibling passes so every crop covers exactly the same region. Pass `--box x0,y0,x1,y1` to override, which
is what the flat (bright, untextured) pass needs.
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
p.add_argument("--names", default="front")
p.add_argument("--zoom", type=int, default=4)
p.add_argument("--pad", type=int, default=10)
p.add_argument("--box", default=None, help="x0,y0,x1,y1 in image pixels")
opts = p.parse_args(args)


def load(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    a = buf.reshape(h, w, 4)
    bpy.data.images.remove(img)
    return a, w, h


names = [n.strip() for n in opts.names.split(",") if n.strip()]
box = None
if opts.box:
    box = [int(v) for v in opts.box.split(",")]
    if len(box) != 4:
        raise SystemExit("--box needs x0,y0,x1,y1")

for i, name in enumerate(names):
    path = os.path.join(opts.dir, "%s.png" % name)
    a, w, h = load(path)
    rgb = a[..., :3][::-1]              # Blender pixels are bottom-up; flip to image order
    if box is None:
        lum = rgb @ np.array([0.2126, 0.7152, 0.0722], dtype=np.float32)
        top = int(h * 0.32)
        dark = lum[:top] < 0.45
        if not dark.any():
            raise SystemExit("%s: no dark pixels in the top third - pass --box" % name)
        ys, xs = np.nonzero(dark)
        box = [max(0, int(xs.min()) - opts.pad), max(0, int(ys.min()) - opts.pad),
               min(w, int(xs.max()) + 1 + opts.pad), min(h, int(ys.max()) + 1 + opts.pad)]
        print("BOX from %s = %s" % (name, box))
    x0, y0, x1, y1 = box
    crop = rgb[y0:y1, x0:x1]
    z = opts.zoom
    big = np.repeat(np.repeat(crop, z, axis=0), z, axis=1)
    base = os.path.basename(os.path.abspath(opts.dir))
    out = os.path.join(os.path.dirname(os.path.abspath(opts.dir)), "crop-%s-%s.png" % (base, name))
    rgba = np.concatenate([big[::-1], np.ones((*big.shape[:2], 1), dtype=np.float32)], axis=2)
    img = bpy.data.images.new("crop", width=rgba.shape[1], height=rgba.shape[0], alpha=True)
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = out
    img.file_format = "PNG"
    img.save()
    print("CROP %-16s box=%s %dx%d -> x%d -> %s"
          % (name, box, x1 - x0, y1 - y0, z, out))
print("DONE_CROP")
