"""Paste the four diagnostic passes into one labelled 2x2 sheet.

    python scripts/complete-asset/diag_sheet.py --out build62-M/diag/"Swat Helmet".png \
        <lit.png> <albedo.png> <flat.png> <uv.png>

Order is fixed and is the order the passes answer their questions in: lit, albedo, flat, UV. The captions are
drawn INSIDE each cell (bottom-left) rather than under it, so the sheet stays one image with no text strip to
crop off - which matters because this file is evidence that gets pasted into a conversation.

Pillow is already a dependency of `scripts/` (see `make_atlas_contact_sheet.py`), so no GDI+ detour is needed.
If it is missing the caller gets a clear refusal instead of a half-written PNG.
"""

import os
import sys

# Pillow is already a dependency of `scripts/` (see `make_atlas_contact_sheet.py`), but the pipeline refuses at a
# gate rather than dying in a traceback if this interpreter does not have it - the four passes are still on disk
# and still worth opening.
try:
    from PIL import Image, ImageDraw, ImageFont
    HAS_PILLOW = True
except ImportError:                                     # pragma: no cover - exercised by uninstalling Pillow
    HAS_PILLOW = False

PASSES = ("lit", "albedo", "flat", "uv")
CAPTIONS = ("LIT - actual material",
            "ALBEDO ONLY - texture",
            "FLAT GREY - geometry",
            "UV CHECKER - channel")
TIP = ("The four passes of one item: what it ships as, what was painted into the map, what the geometry alone "
       "does, and what the UV layout is doing. A patch that appears in `albedo` is in the texture; one that "
       "appears in `flat` is geometry or shading; one that only `uv` distorts is the atlas.")


def load_font(size):
    """A real font, because Pillow's default bitmap font is unreadable at this size and GDI+ is not available
    from here. Falls back to the default rather than failing: a mis-sized caption is better than no sheet."""
    for name in ("seguisb.ttf", "segoeuib.ttf", "segoeui.ttf", "arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def compose(paths, out, captions=CAPTIONS, title="", gutter=6):
    if not HAS_PILLOW:
        raise SystemExit("diag_sheet needs Pillow for the labelled sheet: pip install pillow")

    if len(paths) != len(PASSES):
        raise SystemExit("diag_sheet needs exactly %d images in the order %s (got %d)"
                         % (len(PASSES), ", ".join(PASSES), len(paths)))
    missing = [p for p in paths if not os.path.exists(p)]
    if missing:
        raise SystemExit("missing pass image(s): %s" % ", ".join(missing))

    tiles = [Image.open(p).convert("RGB") for p in paths]
    width, height = tiles[0].size
    for path, tile in zip(paths, tiles):
        if tile.size != (width, height):
            raise SystemExit("%s is %s, expected %s - the four passes must share one camera"
                             % (path, tile.size, (width, height)))

    cols, rows = 2, 2
    title_h = 34 if title else 0
    w = cols * width + (cols + 1) * gutter
    h = title_h + rows * height + (rows + 1) * gutter
    sheet = Image.new("RGB", (w, h), (22, 23, 25))
    draw = ImageDraw.Draw(sheet)
    font = load_font(max(12, width // 46))
    title_font = load_font(max(14, width // 34))

    if title:
        draw.text((gutter + 2, 8), title, fill=(238, 238, 238), font=title_font)

    for index, (caption, tile) in enumerate(zip(captions, tiles)):
        cx = gutter + (index % cols) * (width + gutter)
        cy = title_h + gutter + (index // cols) * (height + gutter)
        sheet.paste(tile, (cx, cy))
        if caption:
            # a dark plate under the text: the bottom-left of these frames is sometimes the body's skin, and
            # light text straight onto it is unreadable exactly where the item is least interesting.
            tx, ty = cx + 10, cy + height - 10
            box = draw.textbbox((tx, ty), caption, font=font, anchor="ls")
            draw.rectangle([box[0] - 4, box[1] - 3, box[2] + 4, box[3] + 3], fill=(12, 13, 15))
            draw.text((tx, ty), caption, fill=(232, 232, 232), font=font, anchor="ls")

    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    sheet.save(out)
    print("DIAG_SHEET %s (%dx%d)" % (os.path.abspath(out), w, h))
    return 0


def main(argv):
    if not argv or "--out" not in argv:
        print(__doc__)
        return 2
    out = argv[argv.index("--out") + 1]
    title = argv[argv.index("--title") + 1] if "--title" in argv else ""
    captions = CAPTIONS
    if "--captions" in argv:
        captions = tuple(c.strip() for c in argv[argv.index("--captions") + 1].split(","))
    paths = [a for i, a in enumerate(argv) if not a.startswith("--")
             and (i == 0 or argv[i - 1] not in ("--out", "--title", "--captions"))]
    return compose(paths[-len(PASSES):], out, captions=captions, title=title)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
