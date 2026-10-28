#!/usr/bin/env python3
"""Name and sub-cut the project's icon sheet, then draw a labelled 1x contact sheet.

The project's CharacterCreator extractors do not infer these boundaries at runtime: they use a
hand-measured, verified rect table (CharacterCreatorIconTable.cs) and separate measured splits for
the few tiles that are pictures of a whole control (CharacterCreatorIconExtractor.Slider.cs).  This
script follows that approach.  The sub-cuts below were measured from the sheet, are written to
tools/icon-sheet/subrects.json, and are then used verbatim for every crop.

Only Pillow is required, so the system Python can run this script.
"""

from __future__ import annotations

import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
SHEET = ROOT / "Assets" / "Art" / "Icon_Sheet.png"
RECTS = ARTIFACTS / "rects.json"
NAMES = TOOLS / "names.json"
NAMED = ARTIFACTS / "named"
SUBRECTS = TOOLS / "subrects.json"
CONTACT = ARTIFACTS / "contact_named.png"

# ---------------------------------------------------------------------------
# Measured sub-cuts.  Values are [xTop, yTop, w, h] in SHEET pixels, exactly as
# the rest of the project's slicer reports them.
#
# TILE 88 (1512x98 at 13,45) is the joined top bar.  Running a per-column
# profile inside the tile puts the eight tab seams at local x
# 147, 285, 423, 561, 699, 837, 975 and 1113; the time plate's own frame starts
# at local x 1113.  The four speed buttons are the framed faces inside that
# plate, separated at local x 1243, 1328 and 1416.  The vertical extents are the
# measured frame/glow bands of each face.
#
# TILE 63 (222x47 at 132,272) holds two squad tabs.  The selected tab's right
# glow ends at local x 118 and the second tab's left glow begins at 121, so the
# seam is local x 119.
#
# TILE 21 (353x130 at 14,685) is four stacked stat bars, split at the dark rows
# local y 32, 64 and 96.
#
# TILE 1 (234x145 at 832,820) is three stacked toasts, split at local y 48 and
# 97.
# ---------------------------------------------------------------------------
SUBRECT_TABLE: dict[str, tuple[int, int, int, int]] = {
    # ---- tile 88: the joined top bar -------------------------------------
    "TopBar_Full": (13, 45, 1512, 98),
    "Tab_F1_Squad": (13, 45, 147, 98),
    "Tab_F2_Inventory": (160, 45, 138, 98),
    "Tab_F3_Crafting": (298, 45, 138, 98),
    "Tab_F4_Map": (436, 45, 138, 98),
    "Tab_F5_Missions": (574, 45, 138, 98),
    "Tab_F6_Formations": (712, 45, 138, 98),
    "Tab_F7_Jobs": (850, 45, 138, 98),
    "Tab_F8_Factions": (988, 45, 138, 98),
    "TimeGroup_Plate": (1126, 45, 399, 98),
    "TopSpeed_Pause": (1138, 65, 112, 72),
    "TopSpeed_1x_Selected": (1256, 63, 85, 76),
    "TopSpeed_2x": (1341, 67, 88, 68),
    "TopSpeed_4x": (1429, 67, 95, 68),
    # ---- tile 63: the pair of squad tabs ---------------------------------
    "SquadTab_1_Selected": (132, 272, 119, 47),
    "SquadTab_2": (251, 272, 103, 47),
    # ---- tile 21: four stacked stat bars ---------------------------------
    "Bar_Health": (14, 685, 353, 32),
    "Bar_Stamina": (14, 717, 353, 32),
    "Bar_Hunger": (14, 749, 353, 32),
    "Bar_XP": (14, 781, 353, 34),
    # ---- tile 1: three stacked toasts ------------------------------------
    "Toast_Success": (832, 820, 234, 48),
    "Toast_Warning": (832, 868, 234, 49),
    "Toast_Error": (832, 917, 234, 48),
    # ---- tiles 23 and 25: kept whole -------------------------------------
    "Slider_Cluster": (1099, 687, 186, 121),
    "Stepper": (1135, 729, 150, 35),
}


def load_json(path: Path):
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def rect_tuple(entry: dict) -> tuple[int, int, int, int]:
    return (int(entry["xTop"]), int(entry["yTop"]), int(entry["w"]), int(entry["h"]))


def crop(sheet: Image.Image, rect: tuple[int, int, int, int], name: str) -> Image.Image:
    x, y, w, h = rect
    if x < 0 or y < 0 or w <= 0 or h <= 0 or x + w > sheet.width or y + h > sheet.height:
        raise ValueError(f"{name}: rect {rect} is outside the {sheet.width}x{sheet.height} sheet")
    return sheet.crop((x, y, x + w, y + h))


def label_font() -> ImageFont.ImageFont:
    for name in ("consola.ttf", "arial.ttf", "segoeui.ttf"):
        try:
            return ImageFont.truetype(str(Path("C:/Windows/Fonts") / name), 9)
        except OSError:
            pass
    return ImageFont.load_default()


def text_box(draw: ImageDraw.ImageDraw, xy, text: str, font) -> tuple[int, int, int, int]:
    left, top, right, bottom = draw.textbbox(xy, text, font=font)
    return (left, top, right, bottom)


def overlap_area(a, b) -> int:
    x0, y0 = max(a[0], b[0]), max(a[1], b[1])
    x1, y1 = min(a[2], b[2]), min(a[3], b[3])
    return max(0, x1 - x0) * max(0, y1 - y0)


def place_labels(draw: ImageDraw.ImageDraw, entries, font, image_size):
    """Greedy collision-aware placement: inside first, then just outside the rect."""
    placed: list[tuple[int, int, int, int]] = []
    labels = []

    for name, (x, y, w, h), _kind in entries:
        tw, th = draw.textbbox((0, 0), name, font=font)[2:]
        pad = 2
        bw, bh = tw + pad * 2, th + pad * 2
        candidates = []

        # Inside the top-left corner when the tile is large enough.
        if w >= bw + 4 and h >= bh + 4:
            candidates.append((x + 2, y + 2))
        # Outside: above, below, right, left, with a couple of vertical shoves.
        for dy in (0, -bh - 2, bh + 2, -bh - 10, bh + 10):
            candidates.append((x, y - bh - 2 + dy))
            candidates.append((x + w + 3, y + dy))
            candidates.append((x - bw - 3, y + dy))
            candidates.append((x, y + h + 2 + dy))
        candidates.append((4, max(4, y - bh - 3)))
        candidates.append((image_size[0] - bw - 4, max(4, y - bh - 3)))

        best = None
        best_key = None
        for cx, cy in candidates:
            cx = max(2, min(image_size[0] - bw - 2, cx))
            cy = max(2, min(image_size[1] - bh - 2, cy))
            box = (cx, cy, cx + bw, cy + bh)
            # Penalise overlap with already placed labels heavily, and with the
            # label's own rect (when outside) lightly so the leader stays short.
            outside = cx + bw <= x or cx >= x + w or cy + bh <= y or cy >= y + h
            rect_overlap = 0 if outside else overlap_area(box, (x, y, x + w, y + h))
            label_overlap = sum(overlap_area(box, other) for other in placed)
            key = (label_overlap * 1000 + rect_overlap, abs(cy - y) + abs(cx - x))
            if best_key is None or key < best_key:
                best_key = key
                best = (cx, cy, box)
        cx, cy, box = best
        placed.append(box)
        labels.append((name, (x, y, w, h), cx, cy, tw, th))

    return labels


def make_contact(sheet: Image.Image, entries):
    # A mid-dark checker makes the sheet's transparent gaps legible without
    # changing any art pixel.
    contact = Image.new("RGBA", sheet.size, (28, 28, 30, 255))
    checker = ImageDraw.Draw(contact)
    for yy in range(0, sheet.height, 16):
        for xx in range(0, sheet.width, 16):
            if ((xx // 16) + (yy // 16)) & 1:
                checker.rectangle((xx, yy, xx + 15, yy + 15), fill=(38, 38, 41, 255))
    contact.alpha_composite(sheet)

    draw = ImageDraw.Draw(contact)
    font = label_font()

    base_colour = (0, 255, 255, 255)
    split_colour = (255, 168, 0, 255)
    for _name, (x, y, w, h), kind in entries:
        colour = split_colour if kind == "split" else base_colour
        draw.rectangle((x, y, x + w - 1, y + h - 1), outline=colour, width=1)

    labels = place_labels(draw, entries, font, contact.size)
    for name, (x, y, w, h), lx, ly, tw, th in labels:
        # A compact dark plate keeps the 9px text readable over bright frames.
        draw.rectangle((lx - 1, ly - 1, lx + tw + 1, ly + th + 1), fill=(0, 0, 0, 205))
        draw.text((lx, ly), name, font=font, fill=(255, 255, 255, 255))

    return contact.convert("RGB")


def main() -> int:
    sheet = Image.open(SHEET).convert("RGBA")
    if sheet.size != (1536, 1024):
        raise SystemExit(f"unexpected sheet size {sheet.size}, expected 1536x1024")

    rects = {int(item["index"]): rect_tuple(item) for item in load_json(RECTS)}
    names = load_json(NAMES)
    NAMED.mkdir(parents=True, exist_ok=True)

    entries = []
    seen = set()
    for key, name in names["tiles"].items():
        rect = rects[int(key)]
        if name in seen:
            raise ValueError(f"duplicate sprite name {name}")
        seen.add(name)
        entries.append((name, rect, "base"))

    for name, rect in SUBRECT_TABLE.items():
        if name in seen:
            raise ValueError(f"duplicate sprite name {name}")
        seen.add(name)
        entries.append((name, rect, "split"))

    for name, rect, _kind in entries:
        crop(sheet, rect, name).save(NAMED / f"{name}.png")

    with SUBRECTS.open("w", encoding="utf-8") as handle:
        json.dump({name: list(rect) for name, rect in SUBRECT_TABLE.items()}, handle, indent=2)
        handle.write("\n")

    make_contact(sheet, entries).save(CONTACT)

    base_count = sum(1 for _n, _r, kind in entries if kind == "base")
    split_count = sum(1 for _n, _r, kind in entries if kind == "split")
    print(f"named sprites: {len(entries)} ({base_count} base + {split_count} split)")
    print(f"named dir    : {NAMED}")
    print(f"subrects     : {SUBRECTS}")
    print(f"contact      : {CONTACT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
