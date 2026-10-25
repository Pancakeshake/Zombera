"""Pixel-diff two render directories and write a false-colour difference image.

    blender -b --factory-startup --python AgentScripts/helmet/diff_renders.py -- ^
        --a clothes-fit/helmet/tex --b clothes-fit/helmet/tex-2048 --tag M --view front --mode albedo
"""

import argparse
import os
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
p = argparse.ArgumentParser()
p.add_argument("--a", required=True)
p.add_argument("--b", required=True)
p.add_argument("--tag", default="M")
p.add_argument("--view", default="front")
p.add_argument("--mode", default="albedo")
p.add_argument("--out", default=None)
opts = p.parse_args(args)


def load(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    a = buf.reshape(h, w, 4)
    bpy.data.images.remove(img)
    return a


name = "%s-%s-%s.png" % (opts.tag, opts.mode, opts.view)
a = load(os.path.join(opts.a, name))
b = load(os.path.join(opts.b, name))
d = np.abs(a[..., :3] - b[..., :3]).max(axis=2)
print("DIFF %s  max=%.4f mean=%.5f  >0.05: %.2f%%  >0.20: %.2f%%"
      % (name, float(d.max()), float(d.mean()), 100 * float(np.mean(d > 0.05)),
         100 * float(np.mean(d > 0.2))))

out = opts.out or os.path.join(os.path.dirname(os.path.abspath(opts.b)), "diff-%s.png" % name)
h, w = d.shape
rgba = np.zeros((h, w, 4), dtype=np.float32)
rgba[..., 0] = np.clip(d * 4.0, 0, 1)
rgba[..., 1] = np.clip(d * 1.5, 0, 1) * 0.4
rgba[..., 3] = 1.0
img = bpy.data.images.new("diff", width=w, height=h, alpha=True)
img.pixels.foreach_set(rgba.ravel())
img.filepath_raw = out
img.file_format = "PNG"
img.save()
print("WROTE %s" % out)
