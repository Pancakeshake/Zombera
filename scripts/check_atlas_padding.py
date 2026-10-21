"""Is this atlas padded? Reconstruct the UV-island mask and measure the two regions separately.

Padding is invisible in a whole-image mean, so it needs a spatial test: the island
interior (where the bake wrote real colour) and the background (which padding is
supposed to flood with nearest island colour, and the bake leaves black).

Usage:
    python scripts/check_atlas_padding.py <image> [--threshold N]
"""
import sys
from PIL import Image, ImageFilter


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return 1
    path = args[0]
    threshold = 2.0
    if "--threshold" in args:
        threshold = float(args[args.index("--threshold") + 1])

    img = Image.open(path).convert("RGB")
    full_w, full_h = img.size
    # Box-downsample before the mask work: a 2048^2 Python pixel loop is minutes, and
    # padding/coverage are area properties that survive a 4x reduction intact.
    img = img.resize((512, 512), Image.BOX)
    w, h = img.size
    px = img.load()
    print("   (mask measured on a %dx%d box-downsample of %dx%d)"
          % (w, h, full_w, full_h))
    # "Real" texels are ones the bake filled. The background is exactly black, so a
    # tiny threshold separates them; the morphology below then removes the thin
    # anti-aliased rim so the two populations are not contaminated by each other.
    mask = Image.new("L", (w, h), 0)
    mp = mask.load()
    total = w * h
    for y in range(h):
        for x in range(w):
            r, g, b = px[x, y]
            if r + g + b > threshold * 3:
                mp[x, y] = 255

    filled = sum(mask.histogram()[255:])
    print("== %s" % path)
    print("   size            %dx%d" % (full_w, full_h))
    print("   (mask measured on a %dx%d box-downsample)" % (w, h))
    print("   filled texels   %d / %d  (%.2f%%)" % (filled, total, 100.0 * filled / total))
    print("   black texels    %d / %d  (%.2f%%)" % (total - filled, total, 100.0 * (total - filled) / total))

    # Erode then dilate to get island interiors, and dilate to get island outskirts.
    inner = mask.filter(ImageFilter.MinFilter(5)).filter(ImageFilter.MaxFilter(5))
    outer = mask.filter(ImageFilter.MaxFilter(9))

    ip = inner.load()
    op = outer.load()

    def mean_of(selector):
        n = 0
        acc = 0.0
        for y in range(h):
            for x in range(w):
                if not selector(x, y):
                    continue
                r, g, b = px[x, y]
                acc += 0.2126 * r + 0.7152 * g + 0.0722 * b
                n += 1
        return (acc / n if n else 0.0), n

    inner_mean, inner_n = mean_of(lambda x, y: ip[x, y] > 0)
    ring_mean, ring_n = mean_of(lambda x, y: op[x, y] > 0 and not (ip[x, y] > 0))
    bg_mean, bg_n = mean_of(lambda x, y: op[x, y] == 0)

    print("   island interior mean luma  %6.2f  over %d texels" % (inner_mean, inner_n))
    print("   island rim/ring  mean luma  %6.2f  over %d texels" % (ring_mean, ring_n))
    print("   far background   mean luma  %6.2f  over %d texels" % (bg_mean, bg_n))
    print()
    print("   READING: far-background luma near 0 means the atlas was NOT padded")
    print("            (padding floods that region with island colour).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
