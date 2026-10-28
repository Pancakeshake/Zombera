"""Crop every tile from the ORIGINAL icon sheet, keeping full straight RGBA.

The rects come from the project's own slicer (CharacterCreatorAtlasSlicer.Measure), run
offline by tools/icon-sheet/harness. Rects are top-down pixels with origin top-left.

Usage:
    python tools/icon-sheet/crop_tiles.py --png Assets/Art/Icon_Sheet.png \
        --rects artifacts/icon-sheet/rects.json --out artifacts/icon-sheet/tiles
"""
import argparse
import json
import os

from PIL import Image


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--png", required=True)
    parser.add_argument("--rects", required=True)
    parser.add_argument("--out", required=True)
    args = parser.parse_args()

    with open(args.rects, encoding="utf-8") as handle:
        rects = json.load(handle)

    # PIL does not premultiply on open/crop; convert only changes the channel layout.
    sheet = Image.open(args.png)
    if sheet.mode != "RGBA":
        sheet = sheet.convert("RGBA")

    os.makedirs(args.out, exist_ok=True)
    width, height = sheet.size

    written = 0
    for tile in rects:
        left = max(0, int(tile["xTop"]))
        top = max(0, int(tile["yTop"]))
        right = min(width, left + int(tile["w"]))
        bottom = min(height, top + int(tile["h"]))
        if right <= left or bottom <= top:
            print("skip empty rect %s" % tile["index"])
            continue

        name = "tile_%03d.png" % int(tile["index"])
        sheet.crop((left, top, right, bottom)).save(os.path.join(args.out, name))
        written += 1

    print("cropped %d tile(s) from %dx%d sheet -> %s" % (written, width, height, args.out))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
