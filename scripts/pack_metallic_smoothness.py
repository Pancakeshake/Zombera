"""Pack a roughness map into URP's metallic-gloss layout, so smoothness stops being a constant.

THE PROBLEM. URP's Lit shader reads roughness from the ALPHA of `_MetallicGlossMap` (metallic is its red
channel) and multiplies it by `_Smoothness`. This pipeline bound basecolour and normal but not roughness,
because URP cannot take a standalone roughness map - so `_Smoothness` stayed a constant and the surface
rendered uniformly glossy regardless of the authored data. Measured on the Firefighter: the roughness map
has mean 243.9/255, i.e. 0.90 roughness, while the constant implied 0.85 smoothness (inverted) - a wet
plastic look on quilted matte fabric.

WHY sRGB IS DECODED FIRST. The roughness PNG is a colour-space-tagged 8-bit image, so its stored values are
sRGB-encoded. Roughness is linear data, so 243/255 is NOT 0.953 roughness - it is 0.892 once decoded. Using
the raw byte would make every surface slightly too smooth, and the error is largest in the midtones.

Output: an RGBA PNG whose RGB is the metallic map (white = 0 metallic, since these are cloth and gear) and
whose ALPHA is smoothness = 1 - linear_roughness. Assign it to `_MetallicGlossMap` with `_Smoothness = 1`.

Usage:
    python scripts/pack_metallic_smoothness.py <roughness.png> <out.png>
"""
import sys

from PIL import Image


def srgb_to_linear(c):
    c = c / 255.0
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def main():
    if len(sys.argv) < 3:
        print(__doc__)
        return 1

    src, dst = sys.argv[1], sys.argv[2]
    img = Image.open(src)
    img.load()

    # Any channel will do - these maps are greyscale - but the mean is taken so a tinted map behaves.
    grey = img.convert("L")
    w, h = grey.size
    px = grey.load()

    out = Image.new("RGBA", (w, h))
    op = out.load()
    hist = []
    for y in range(h):
        for x in range(w):
            r = srgb_to_linear(px[x, y])
            smooth = 1.0 - r
            if smooth < 0.0:
                smooth = 0.0
            if smooth > 1.0:
                smooth = 1.0
            a = int(round(smooth * 255.0))
            # White metallic channel = fully non-metal, which is right for cloth, skin and gear.
            op[x, y] = (255, 255, 255, a)
            if (x + y) % 97 == 0:
                hist.append(smooth)

    out.save(dst)
    hist.sort()
    n = len(hist)
    print("wrote %s  %dx%d" % (dst, w, h))
    print("  smoothness(alpha) samples: p05=%.3f p50=%.3f p95=%.3f mean=%.3f"
          % (hist[int(n * 0.05)], hist[n // 2], hist[int(n * 0.95)], sum(hist) / n))
    print("  (compare with the constant it replaces: 0.15)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
