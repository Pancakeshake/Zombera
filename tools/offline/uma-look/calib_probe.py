#!/usr/bin/env python3
"""F14e probe: find skin regions in the four real Unity twin renders by diffing
the F14b (before) and F14d (after) shots of the same twin/camera.

Writes nothing; prints per-component bbox so measurement boxes can be chosen.
Read-only on A:\\Zombera.
"""
import sys
from PIL import Image, ImageChops, ImageFilter

RUN = r"A:\Zombera\artifacts\uma-zombies\runs"
SHOTS = {
    "male": ("skin2-before-HumanMale_20261027.png", "skin2-after-HumanMale_20261027.png"),
    "female": ("skin2-before-HumanFemale_20262027.png", "skin2-after-HumanFemale_20262027.png"),
}


def diff_mask(before, after, threshold=8.0):
    d = ImageChops.difference(before, after).convert("L")
    d = d.filter(ImageFilter.BoxBlur(1))
    return d.point(lambda v: 255 if v >= threshold else 0), d


def components(mask, w, h, min_px=400):
    px = mask.load()
    seen = bytearray(w * h)
    comps = []
    for start in range(w * h):
        if px[start % w, start // w] == 0 or seen[start]:
            continue
        stack = [start]
        seen[start] = 1
        pix = 0
        x0 = y0 = 10 ** 9
        x1 = y1 = -1
        while stack:
            i = stack.pop()
            x = i % w
            y = i // w
            pix += 1
            x0 = min(x0, x)
            x1 = max(x1, x)
            y0 = min(y0, y)
            y1 = max(y1, y)
            if x > 0 and px[x - 1, y] and not seen[i - 1]:
                seen[i - 1] = 1
                stack.append(i - 1)
            if x < w - 1 and px[x + 1, y] and not seen[i + 1]:
                seen[i + 1] = 1
                stack.append(i + 1)
            if y > 0 and px[x, y - 1] and not seen[i - w]:
                seen[i - w] = 1
                stack.append(i - w)
            if y < h - 1 and px[x, y + 1] and not seen[i + w]:
                seen[i + w] = 1
                stack.append(i + w)
        if pix >= min_px:
            comps.append((pix, x0, y0, x1, y1))
    comps.sort(reverse=True)
    return comps


def main():
    for twin, (bname, aname) in SHOTS.items():
        before = Image.open(RUN + "\\" + bname).convert("RGB")
        after = Image.open(RUN + "\\" + aname).convert("RGB")
        w, h = before.size
        print(twin, before.size)
        for lod, (x_lo, x_hi) in enumerate(((0, w // 2), (w // 2, w))):
            crop_b = before.crop((x_lo, 0, x_hi, h))
            crop_a = after.crop((x_lo, 0, x_hi, h))
            mask, _d = diff_mask(crop_b, crop_a, 8.0)
            comps = components(mask, x_hi - x_lo, h, 200)
            print("  LOD%d (x offset %d): %d components" % (lod, x_lo, len(comps)))
            for pix, x0, y0, x1, y1 in comps[:12]:
                print("    n=%-6d bbox=(%d,%d)-(%d,%d) center=(%d,%d)" %
                      (pix, x0 + x_lo, y0, x1 + x_lo, y1, (x0 + x1) // 2 + x_lo, (y0 + y1) // 2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
