"""Draw every measured tile on the original icon sheet, numbered, at 1x scale.

Cyan 1px outline, yellow index at the rect's top-left. The output is the full sheet
(1536x1024 for the current art), not a resized grid, so a rect can be checked against
the pixels it claims to cover.

Usage:
    python tools/icon-sheet/contact_sheet.py --png Assets/Art/Icon_Sheet.png \
        --rects artifacts/icon-sheet/rects.json \
        --out artifacts/icon-sheet/contact_numbered.png
"""
import argparse
import json

from PIL import Image, ImageDraw, ImageFont


def load_font(size):
    for name in ("arial.ttf", "segoeui.ttf", "DejaVuSans.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--png", required=True)
    parser.add_argument("--rects", required=True)
    parser.add_argument("--out", required=True)
    args = parser.parse_args()

    with open(args.rects, encoding="utf-8") as handle:
        rects = json.load(handle)

    sheet = Image.open(args.png)
    if sheet.mode != "RGBA":
        sheet = sheet.convert("RGBA")

    draw = ImageDraw.Draw(sheet)
    font = load_font(13)
    width, height = sheet.size

    for tile in rects:
        x = int(tile["xTop"])
        y = int(tile["yTop"])
        w = int(tile["w"])
        h = int(tile["h"])

        # 1px outline, clipped to the sheet so a tile flush with the edge is still drawn.
        x0, y0 = max(0, x), max(0, y)
        x1, y1 = min(width - 1, x + w - 1), min(height - 1, y + h - 1)
        draw.rectangle([x0, y0, x1, y1], outline=(0, 255, 255, 255), width=1)

        # Black stroke keeps the yellow readable on pale artwork.
        draw.text((x + 2, y + 1), str(tile["index"]), font=font,
                  fill=(255, 255, 0, 255), stroke_width=1, stroke_fill=(0, 0, 0, 255))

    sheet.save(args.out)
    print("wrote %s (%dx%d, %d rects)" % (args.out, sheet.size[0], sheet.size[1], len(rects)))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
