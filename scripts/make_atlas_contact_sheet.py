"""Build a side-by-side contact sheet of the atlas pipeline: source -> this bake -> padded.

A whole-image mean cannot show where the darkness is, and a v05 percentile cannot show whether the
bake captured the material or merely a dark copy of it. This writes one image with all three atlases
at the same scale so the difference is something you look at.

Usage:
    python scripts/make_atlas_contact_sheet.py --out <out.png> --tile 512 <label>=<path> [...]
"""
import sys

from PIL import Image, ImageDraw


def main():
    args = sys.argv[1:]
    if not args:
        print(__doc__)
        return 1
    out = args[args.index("--out") + 1]
    tile = int(args[args.index("--tile") + 1]) if "--tile" in args else 512
    pairs = [a for a in args if "=" in a and not a.startswith("--")]

    tiles = []
    for pair in pairs:
        label, _, path = pair.partition("=")
        img = Image.open(path).convert("RGB").resize((tile, tile), Image.BOX)
        tiles.append((label, img))

    if not tiles:
        print("no inputs")
        return 1

    pad = 8
    header = 22
    w = len(tiles) * tile + (len(tiles) + 1) * pad
    h = tile + header + 2 * pad
    sheet = Image.new("RGB", (w, h), (32, 32, 36))
    draw = ImageDraw.Draw(sheet)

    x = pad
    for label, img in tiles:
        sheet.paste(img, (x, pad + header))
        draw.text((x, pad + 4), label[:44], fill=(235, 235, 235))
        x += tile + pad

    sheet.save(out)
    print("wrote %s (%dx%d)" % (out, w, h))
    for label, _ in tiles:
        print("  tile: %s" % label)
    return 0


if __name__ == "__main__":
    sys.exit(main())
