"""How big is the skin band between the vest hem and the trouser waist, in a proof render?

The blobs are gone for build 112 (its folder was reused by a later gloves run), so the PNG is the only
surviving record of that shirt. This reads the render instead: the body is painted magenta and both
garments are dark, so the rows where the torso is mostly magenta ARE the hem-to-waist gap.

Pixel scale comes from the sheet renderer's framing: `--pad 1.06` around a 1.9913 m body on 900 px.

    python AgentScripts/measure_hem_gap_png.py
"""
import os

from PIL import Image

ROOT = r"A:\Zombera\clothes-fit"
SHOTS = [
    (r"build95-M\front.png", "95"),
    (r"build95-M\back.png", "95 back"),
    (r"build112-M\front.png", "112"),
    (r"build112-M\back.png", "112 back"),
    (r"build161-hem\front.png", "161 (95 pants)"),
    (r"build161-hem\back.png", "161 back"),
]
BODY_M = 1.9913
FRAME_M = BODY_M * 1.06
COLUMNS = (390, 510)
ROWS = (260, 620)


def is_skin(pixel):
    # The body is magenta. Under the vest hem it is in SHADOW (measured: 91,38,66 against 196,124,159
    # in the open), so a brightness test alone reports 'no band' on exactly the build that has one.
    r, g, b = pixel[0], pixel[1], pixel[2]
    return r >= 45 and (r - g) >= 25 and (r - b) >= 5


def gap_rows(path):
    image = Image.open(os.path.join(ROOT, path)).convert("RGB")
    width, height = image.size
    rows = []
    for y in range(ROWS[0], min(ROWS[1], height)):
        skin = sum(1 for x in range(COLUMNS[0], COLUMNS[1]) if is_skin(image.getpixel((x, y))))
        rows.append((y, skin / float(COLUMNS[1] - COLUMNS[0])))
    # A gap row is mostly skin across the torso column: the vest or the trousers would be dark there.
    band = [y for y, share in rows if share > 0.5]
    if not band:
        return 0, None, None
    # Longest run of consecutive gap rows.
    best = (0, None, None)
    start = band[0]
    previous = band[0]
    for y in band[1:] + [None]:
        if y is not None and y - previous <= 2:
            previous = y
            continue
        if previous - start + 1 > best[0]:
            best = (previous - start + 1, start, previous)
        if y is not None:
            start = previous = y
    return best[0], best[1], best[2]


def main():
    mm_per_pixel = FRAME_M * 1000.0 / 900.0
    print("scale %.3f mm per pixel (%.0f px per 1.9913 m body)" % (mm_per_pixel, 900 / 1.06))
    for path, label in SHOTS:
        if not os.path.exists(os.path.join(ROOT, path)):
            print("%-14s missing" % label)
            continue
        count, top, bottom = gap_rows(path)
        if top is None:
            print("%-14s no skin band in the torso column" % label)
        else:
            print("%-14s band rows %3d..%3d  = %2d px  = %5.1f mm of bare skin"
                  % (label, top, bottom, count, count * mm_per_pixel))


main()
