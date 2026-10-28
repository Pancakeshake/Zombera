#!/usr/bin/env python3
"""Derive the card detail sprites the v3 layout needs.

Sources are the two Icon_Sheet card tiles (through subrects.json) plus the
prototype, which supplies the flat silhouette colour.

Writes into artifacts/icon-sheet/named_all:
  Card_Silhouette.png        flat-coloured silhouette cut from Card_Empty
  Card_Chip.png              red chip, dark interior outside the ring keyed out
  Card_Plus.png              small white plus, dark interior keyed out
  Card_PlusRed.png           large red plus, dark interior keyed out
  Card_Portrait_Survivor.png face/shoulders only from Card_Filled_Survivor
  Clock_Plate_Blank.png      Clock_Plate with its baked "DAY 3 | 11:11" erased
  Trade_CashField*_Blank.png cash fields with their baked digit erased

Also writes artifacts/icon-sheet/sheets/Trade_Sheet/cashfield_blank_check.png,
an original/blank comparison sheet for the five cash fields.

Usage: python tools/icon-sheet/derive_card_parts.py
"""

from __future__ import annotations

import json
import statistics
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
NAMED_ALL = ARTIFACTS / "named_all"
SUBRECTS = TOOLS / "subrects.json"
ICON_SHEET = ROOT / "Assets" / "Art" / "Icon_Sheet.png"
PROTOTYPE = ROOT / "Assets" / "Art" / "prototype.png"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

# Measured inclusive digit boxes, padded by 3 px before the fill.
CASH_FIELD_BOXES = (
    ("Trade_CashField", (50, 16, 56, 28)),
    ("Trade_CashField_B", (40, 16, 46, 28)),
    ("Trade_CashField_Add", (42, 17, 47, 27)),
    ("Trade_CashField_Add_Red", (43, 17, 46, 27)),
    ("Trade_CashField_Add_Large", (53, 17, 61, 30)),
)

import cv2
import numpy as np
from PIL import Image


def load_rgba(path: Path) -> Image.Image:
    return Image.open(path).convert("RGBA")


def cut(sheet: Image.Image, rect) -> Image.Image:
    x, y, w, h = rect
    return sheet.crop((x, y, x + w, y + h)).convert("RGBA")


def key_background(image: Image.Image) -> Image.Image:
    """Make dark pixels connected to the crop border transparent.

    Dark pixels enclosed by the sprite (the chip's black face) stay opaque, so
    the crop is alpha-clean without eating the button interior.
    """
    rgba = np.asarray(image).copy()
    rgb = rgba[:, :, :3].astype(np.int16)
    dark = (rgb.max(axis=2) < 30).astype(np.uint8)
    count, labels, stats, _ = cv2.connectedComponentsWithStats(dark, 8)
    height, width = dark.shape
    border = set()
    for x in range(width):
        border.add(int(labels[0, x]))
        border.add(int(labels[height - 1, x]))
    for y in range(height):
        border.add(int(labels[y, 0]))
        border.add(int(labels[y, width - 1]))
    alpha = np.full((height, width), 255, dtype=np.uint8)
    for index in border:
        if index != 0:
            alpha[labels == index] = 0
    rgba[:, :, 3] = alpha
    return Image.fromarray(rgba, "RGBA")


def keep_largest_component(image: Image.Image) -> Image.Image:
    """Drop specks of unrelated art that share the crop (frame lines, etc.)."""
    rgba = np.asarray(image).copy()
    mask = (rgba[:, :, 3] > 0).astype(np.uint8)
    count, labels, stats, _ = cv2.connectedComponentsWithStats(mask, 8)
    if count <= 2:
        return image
    best = max(range(1, count), key=lambda index: int(stats[index, 4]))
    rgba[:, :, 3] = np.where(labels == best, rgba[:, :, 3], 0)
    return Image.fromarray(rgba, "RGBA")


def plus_alpha(image: Image.Image) -> Image.Image:
    """Keep only the red plus: everything that is not red becomes transparent."""
    rgba = np.asarray(image).copy()
    rgb = rgba[:, :, :3].astype(np.int16)
    red, green, blue = rgb[:, :, 0], rgb[:, :, 1], rgb[:, :, 2]
    keep = (red > np.maximum(green, blue) + 20) & (red > 40)
    rgba[:, :, 3] = np.where(keep, 255, 0)
    return Image.fromarray(rgba, "RGBA")


def prototype_silhouette_colour() -> tuple[int, int, int]:
    """Median RGB of the prototype's silhouette, away from frame and chip."""
    image = np.asarray(Image.open(PROTOTYPE).convert("RGB")).astype(np.int16)
    crop = image[840:901, 246:319]
    red = crop[:, :, 0]
    blue = crop[:, :, 2]
    grey = crop.mean(axis=2)
    mask = (grey < 37.0) & (red > 18) & (blue - red < 9)
    if not mask.any():
        return (31, 32, 38)
    median = np.median(crop[mask], axis=0)
    return tuple(int(round(value)) for value in median)


def derive_silhouette(interior_image: Image.Image) -> Image.Image:
    """Alpha = the Card_Empty silhouette shape, colour = prototype median."""
    image = np.asarray(interior_image.convert("RGB")).astype(np.int16)
    grey = image.mean(axis=2)
    chroma = image.max(axis=2) - image.min(axis=2)
    # The interior background sits near grey 10; the silhouette is grey ~41.
    # Bright metal, the white plus and the red chip all fail one of the tests.
    shape = (grey > 24) & (grey < 80) & (chroma < 12)
    count, labels, stats, _ = cv2.connectedComponentsWithStats(shape.astype(np.uint8), 8)
    if count <= 1:
        raise SystemExit("no silhouette found in Card_Empty")
    best = max(range(1, count), key=lambda index: int(stats[index, 4]))
    mask = (labels == best).astype(np.uint8) * 255
    x, y, w, h = (int(v) for v in stats[best, :4])
    mask = mask[y:y + h, x:x + w]
    # 1 px smoothing on the alpha edge.
    soft = cv2.GaussianBlur(mask, (3, 3), 1.0)
    soft[soft < 24] = 0
    colour = prototype_silhouette_colour()
    rgba = np.zeros((h, w, 4), dtype=np.uint8)
    rgba[:, :, 0] = colour[0]
    rgba[:, :, 1] = colour[1]
    rgba[:, :, 2] = colour[2]
    rgba[:, :, 3] = soft
    return Image.fromarray(rgba, "RGBA")


def longest_run(values: np.ndarray, low: int, high: int) -> tuple[int, int]:
    """The longest contiguous True run in values[low..high] (inclusive)."""
    best = (-1, -1)
    start = -1
    for index in range(low, high + 1):
        if values[index]:
            if start < 0:
                start = index
            if index - start > best[1] - best[0]:
                best = (start, index)
        else:
            start = -1
    return best


def derive_clock_blank() -> tuple[Image.Image, int, int, int, int, int]:
    """Erase the baked clock text, keeping the sun icon and its divider.

    The live clock draws its own day/time string, so a plate carrying
    "DAY 3 | 11:11" would double it. Everything right of the divider and inside
    the inner border is filled with the plate's own inner colour (the median of
    its neutral-dark face), which keeps the divider line and the bevelled frame.
    """
    image = load_rgba(NAMED_ALL / "Clock_Plate.png")
    rgba = np.asarray(image).copy()
    rgb = rgba[:, :, :3].astype(np.int16)
    grey = rgb.mean(axis=2)
    chroma = rgb.max(axis=2) - rgb.min(axis=2)
    alpha = rgba[:, :, 3]
    neutral = (grey < 40) & (chroma < 14) & (alpha > 128)
    dark = (grey < 40) & (alpha > 128)
    height, width = grey.shape

    # The inner face is one tall run of mostly-dark rows. Measuring it over a
    # central column band avoids the sun on the left and the red bevel on the
    # right. Chroma is ignored here because the face's bottom edge shades red;
    # it is used for the columns, where the bevel is what must be excluded.
    band = dark[:, int(width * 0.30):int(width * 0.70)]
    rows = band.mean(axis=1) >= 0.30
    top, bottom = longest_run(rows, int(height * 0.12), int(height * 0.90))
    if top < 0:
        raise SystemExit("Clock_Plate: could not find the inner face rows")

    # The divider is the thin mid-grey vertical line between the sun and the text.
    divider = -1
    for x in range(int(width * 0.10), int(width * 0.40)):
        column = grey[top:bottom + 1, x]
        column_chroma = chroma[top:bottom + 1, x]
        lit = ((column >= 35) & (column <= 210) & (column_chroma < 35)).mean()
        if lit >= 0.85:
            divider = x
            break
    if divider < 0:
        raise SystemExit("Clock_Plate: could not find the sun divider")
    left = divider + 1

    # Walk in from the right bevel until a column is mostly inner face again.
    right = left
    for x in range(width - 1, divider, -1):
        if neutral[top:bottom + 1, x].mean() >= 0.50:
            right = x + 1
            break
    if right <= left:
        raise SystemExit("Clock_Plate: could not find the text region")

    region = neutral[top:bottom + 1, left:right]
    if not region.any():
        raise SystemExit("Clock_Plate: text region has no inner-face pixels")
    pixels = rgb[top:bottom + 1, left:right][region]
    colour = tuple(int(round(value)) for value in np.median(pixels, axis=0))
    fill_alpha = int(round(float(np.median(alpha[top:bottom + 1, left:right][region]))))
    rgba[top:bottom + 1, left:right, :3] = colour
    rgba[top:bottom + 1, left:right, 3] = fill_alpha
    return Image.fromarray(rgba, "RGBA"), divider, left, right, top, bottom


def padded_box(size, box, pad=3):
    """The inclusive box grown by pad on every side, clamped to the image."""
    width, height = size
    x0, y0, x1, y1 = box
    return (max(0, x0 - pad), max(0, y0 - pad),
            min(width - 1, x1 + pad), min(height - 1, y1 + pad))


def row_median_rgb(pixels, y, first_x, last_x):
    """Per-channel median RGB of one row's pixels in first_x..last_x."""
    samples = [pixels[x, y] for x in range(first_x, last_x + 1)]
    if not samples:
        raise SystemExit(f"cash field: no sample columns at y={y}")
    return tuple(int(round(statistics.median([sample[channel] for sample in samples])))
                 for channel in range(3))


def assert_outside_untouched(name, original, blank, box):
    """The money glyph and any + button must stay pixel-identical."""
    left, top, right, bottom = box
    source = original.load()
    pixels = blank.load()
    for y in range(blank.height):
        for x in range(blank.width):
            if left <= x <= right and top <= y <= bottom:
                continue
            if pixels[x, y] != source[x, y]:
                raise SystemExit(f"{name}: pixel outside the box changed at ({x}, {y})")


def blank_cash_field(name, box):
    """Paint out the baked digit, keeping the field's vertical shading.

    Each row of the padded box is filled with the per-channel median of the 12
    pixels immediately to its right, so the fill follows the field's own colour
    falloff while alpha and everything outside the box stay untouched.
    """
    original = load_rgba(NAMED_ALL / f"{name}.png")
    blank = original.copy()
    pixels = blank.load()
    source = original.load()
    width, _height = blank.size
    left, top, right, bottom = padded_box(blank.size, box)
    for y in range(top, bottom + 1):
        fill = row_median_rgb(source, y, right + 1, min(width - 1, right + 12))
        for x in range(left, right + 1):
            pixels[x, y] = (fill[0], fill[1], fill[2], pixels[x, y][3])
    assert_outside_untouched(name, original, blank, (left, top, right, bottom))
    return original, blank, (left, top, right, bottom)


def box_max_min_rgb(image, box):
    """Largest min(R,G,B) inside the box; bright residue shows up here."""
    pixels = image.load()
    left, top, right, bottom = box
    worst = 0
    for y in range(top, bottom + 1):
        for x in range(left, right + 1):
            red, green, blue, _alpha = pixels[x, y]
            worst = max(worst, min(red, green, blue))
    return worst


def write_cashfield_check_sheet(rows):
    """Left = original (padded box in magenta), right = blank, both 3x."""
    from PIL import ImageDraw, ImageFont

    scale = 3
    margin = 14
    gap = 14
    label_height = 22
    row_gap = 10
    try:
        font = ImageFont.truetype("arial.ttf", 15)
    except OSError:
        font = ImageFont.load_default()

    scaled = []
    for name, original, blank, box in rows:
        left = original.resize(
            (original.width * scale, original.height * scale), Image.NEAREST)
        right = blank.resize(
            (blank.width * scale, blank.height * scale), Image.NEAREST)
        x0, y0, x1, y1 = box
        ImageDraw.Draw(left).rectangle(
            (x0 * scale, y0 * scale, (x1 + 1) * scale - 1, (y1 + 1) * scale - 1),
            outline=(255, 0, 255, 255), width=2)
        scaled.append((name, left, right))

    left_width = max(image.width for _name, image, _right in scaled)
    right_width = max(image.width for _name, _left, image in scaled)
    image_height = max(image.height for _name, left, right in scaled
                       for image in (left, right))
    step = label_height + image_height + row_gap
    canvas = Image.new(
        "RGBA",
        (margin * 2 + left_width + gap + right_width,
         margin * 2 + len(scaled) * step - row_gap),
        (45, 45, 45, 255))
    draw = ImageDraw.Draw(canvas)
    y = margin
    for name, left, right in scaled:
        draw.text((margin, y), name, font=font, fill=(235, 235, 235, 255))
        image_y = y + label_height
        canvas.paste(left, (margin, image_y), left)
        canvas.paste(right, (margin + left_width + gap, image_y), right)
        y += step

    path = ARTIFACTS / "sheets" / "Trade_Sheet" / "cashfield_blank_check.png"
    path.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(path)
    return path


def main() -> int:
    rects = json.loads(SUBRECTS.read_text(encoding="utf-8"))
    sheet = load_rgba(ICON_SHEET)
    NAMED_ALL.mkdir(parents=True, exist_ok=True)

    written = []

    def save(name: str, image: Image.Image):
        path = NAMED_ALL / f"{name}.png"
        image.save(path)
        written.append(f"{name}.png {image.width}x{image.height}")
        return path

    card_interior = cut(sheet, rects["CardInterior_Empty"])
    silhouette = derive_silhouette(card_interior)
    save("Card_Silhouette", silhouette)

    save("Card_Chip", key_background(cut(sheet, rects["Card_Chip"])))
    save("Card_Plus", keep_largest_component(
        key_background(cut(sheet, rects["Card_Plus"]))))
    save("Card_PlusRed", keep_largest_component(
        plus_alpha(cut(sheet, rects["Card_PlusRed"]))))
    save("Card_Portrait_Survivor", cut(sheet, rects["Card_Portrait_Survivor"]).convert("RGB"))

    clock_blank, divider, left, right, top, bottom = derive_clock_blank()
    save("Clock_Plate_Blank", clock_blank)

    cash_rows = []
    for name, box in CASH_FIELD_BOXES:
        original, blank, padded = blank_cash_field(name, box)
        residue = box_max_min_rgb(blank, padded)
        if residue > 120:
            raise SystemExit(
                f"blank {name} box={padded} max_min_rgb={residue} exceeds 120")
        save(f"{name}_Blank", blank)
        on_disk = load_rgba(NAMED_ALL / f"{name}_Blank.png")
        residue = box_max_min_rgb(on_disk, padded)
        if residue > 120:
            raise SystemExit(
                f"blank {name} box={padded} max_min_rgb={residue} exceeds 120 after save")
        print(f"blank {name} box={padded} max_min_rgb={residue}")
        cash_rows.append((name, original, on_disk, padded))
    check_path = write_cashfield_check_sheet(cash_rows)
    print(f"check sheet: {check_path.relative_to(ROOT)}")

    for line in written:
        print(f"derived {line}")
    print(f"silhouette colour: #{silhouette.getpixel((silhouette.width // 2, 0))[0]:02X}"
          f"{silhouette.getpixel((silhouette.width // 2, 0))[1]:02X}"
          f"{silhouette.getpixel((silhouette.width // 2, 0))[2]:02X}")
    print(f"clock blank: divider x={divider}, text fill x={left}..{right - 1}, y={top}..{bottom}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
