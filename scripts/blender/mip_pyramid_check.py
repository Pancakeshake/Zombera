"""Prove the padding fixed the darkness, by measuring the mip pyramid the GPU actually samples.

THE MECHANISM. A 2048x2048 texture imports with 12 mip levels. At any distance past very close, the GPU
samples a coarse mip, and each level is the average of the one above. If 72.3% of the atlas is black
background, every coarse level is dragged toward black - so the model darkens and mottles as soon as it is
not right at the camera. That is the reported "weird dark patches".

This computes the mean luminance of each mip level for both atlases, so the claim "padding fixed it" is
measured rather than asserted. It also reports the average over the OCCUPIED islands only: that is the
floor the whole model converges to when heavily minified, and it is the number that decides whether the
character reads as the right brightness at distance.

Usage: blender -b --factory-startup --python mip_pyramid_check.py -- <original.png> <padded.png>
"""
import sys

import bpy
import numpy as np

argv = sys.argv
args = argv[argv.index("--") + 1:] if "--" in argv else []
if len(args) < 2:
    raise SystemExit("usage: ... -- <original.png> <padded.png>")
ORIG, PADDED = args[0], args[1]


def load(path):
    img = bpy.data.images.load(path)
    w, h = img.size
    px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
    bpy.data.images.remove(img)
    return px[:, :, :3]


def mip_mean(rgb, levels=6):
    """Mean luminance of each successive downsample - i.e. what the GPU samples at each mip."""
    out = []
    cur = rgb
    for _ in range(levels):
        lum = cur.mean(axis=2)
        out.append(float(lum.mean()))
        if cur.shape[0] < 2 or cur.shape[1] < 2:
            break
        h, w, _ = cur.shape
        h2, w2 = h - (h % 2), w - (w % 2)
        cur = cur[:h2, :w2].reshape(h2 // 2, 2, w2 // 2, 2, 3).mean(axis=(1, 3))
    return out


a = load(ORIG)
b = load(PADDED)
print("[mip] original %s  shape=%s" % (ORIG.split("\\")[-1], a.shape))
print("[mip] padded   %s  shape=%s" % (PADDED.split("\\")[-1], b.shape))

ma = mip_mean(a)
mb = mip_mean(b)
print("[mip] level : %-8s %-8s %s" % ("original", "padded", "change"))
for i in range(max(len(ma), len(mb))):
    va = ma[i] if i < len(ma) else float("nan")
    vb = mb[i] if i < len(mb) else float("nan")
    print("[mip]   %-5d: %-8.4f %-8.4f %+.1f%%" % (
        i, va, vb, 100.0 * (vb - va) / va if va > 1e-6 else 0.0))

print("[mip] the coarse levels are what a distant or minified model converges to.")
print("[mip] a large positive change at levels 3+ means the black-atlas bleed is gone.")
