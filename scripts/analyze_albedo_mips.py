"""Measure what an albedo atlas actually contains, and what it converges to under mipmapping.

The question this answers: a retopo character renders flat and dark next to the original,
even though both use URP/Lit. Reading the source PNG on disk (not Unity's imported copy)
measures what shipped, and walking the mip pyramid measures what the GPU samples once the
model is more than a few texels per pixel away.

Usage:
    python scripts/analyze_albedo_mips.py <label>=<image> [<label>=<image> ...]
"""
import sys
from PIL import Image


def luma_stats(img):
    """Luma percentiles plus the fraction of near-black texels."""
    small = img.convert("RGB")
    px = list(small.getdata())
    luma = sorted(0.2126 * r + 0.7152 * g + 0.0722 * b for r, g, b in px)
    n = len(luma)

    def pct(p):
        return luma[min(n - 1, int(n * p / 100.0))]

    black = sum(1 for v in luma if v < 2.0) / float(n)
    dark = sum(1 for v in luma if v < 16.0) / float(n)
    return {
        "mean": sum(luma) / n,
        "p05": pct(5),
        "p50": pct(50),
        "p95": pct(95),
        "frac_black_lt2": black,
        "frac_dark_lt16": dark,
    }


def mip_pyramid(img, levels=12):
    """Box-filtered mip chain, as a GPU would build it."""
    out = []
    cur = img.convert("RGB")
    for level in range(levels + 1):
        out.append((level, cur.width, luma_stats(cur)))
        if cur.width <= 1 or cur.height <= 1:
            break
        cur = cur.resize((max(1, cur.width // 2), max(1, cur.height // 2)), Image.BOX)
    return out


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return 1
    summary_only = "--summary-only" in args
    args = [a for a in args if a != "--summary-only"]

    for arg in args:
        label, _, path = arg.partition("=")
        try:
            img = Image.open(path)
        except Exception as exc:  # noqa: BLE001 - report and continue with other inputs
            print("== %s\n   OPEN FAILED %s: %s\n" % (label, path, exc))
            continue
        img.load()

        print("== %s" % label)
        print("   file      %s" % path)
        print("   size      %dx%d  mode=%s" % (img.width, img.height, img.mode))
        s = luma_stats(img)
        print("   luma      mean=%.1f p05=%.1f p50=%.1f p95=%.1f  black<2=%.1f%%  dark<16=%.1f%%"
              % (s["mean"], s["p05"], s["p50"], s["p95"],
                 100 * s["frac_black_lt2"], 100 * s["frac_dark_lt16"]))
        if not summary_only:
            print("   mip pyramid (what the GPU samples at distance):")
            for level, size, ms in mip_pyramid(img):
                print("     mip%-2d %5dpx  mean=%6.2f  p05=%6.2f  p50=%6.2f  black<2=%5.1f%%"
                      % (level, size, ms["mean"], ms["p05"], ms["p50"], 100 * ms["frac_black_lt2"]))
        print()
    return 0


if __name__ == "__main__":
    sys.exit(main())
