#!/usr/bin/env python3
"""Build artifacts/icon-sheet/resolved/review_sheet.png.

Rows:
  1  prototype.png and hud_1672x940.png, 1:1, side by side
  2  hud_1920x1080.png and hud_3440x1440.png, scaled to one shared row height
  3  dialogue_1920x1080.png (dialogue panel composited on the HUD)
"""

from __future__ import annotations

import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
RESOLVED = ARTIFACTS / "resolved"
PROTOTYPE = ROOT / "Assets" / "Art" / "prototype.png"
OUTPUT = RESOLVED / "review_sheet.png"
VENV_SITE = ROOT / "tools" / "icon-sheet" / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

from PIL import Image, ImageDraw, ImageFont

MARGIN = 24
CAPTION = 30
ROW_GAP = 26
ROW2_HEIGHT = 700
ROW3_HEIGHT = 700


def font(size: int):
    for name in ("C:/Windows/Fonts/consola.ttf", "C:/Windows/Fonts/consolab.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def scaled(path: Path, height: int) -> Image.Image:
    image = Image.open(path).convert("RGB")
    if image.height == height:
        return image
    width = int(round(image.width * height / image.height))
    return image.resize((width, height), Image.LANCZOS)


def main() -> int:
    prototype = Image.open(PROTOTYPE).convert("RGB")
    hud_design = Image.open(RESOLVED / "hud_1672x940.png").convert("RGB")
    hud_1080 = scaled(RESOLVED / "hud_1920x1080.png", ROW2_HEIGHT)
    hud_uw = scaled(RESOLVED / "hud_3440x1440.png", ROW2_HEIGHT)
    dialogue = scaled(RESOLVED / "dialogue_1920x1080.png", ROW3_HEIGHT)

    rows = [
        [("prototype.png  %dx%d" % prototype.size, prototype),
         ("hud_1672x940.png  %dx%d" % hud_design.size, hud_design)],
        [("hud_1920x1080.png  scaled to %dpx" % ROW2_HEIGHT, hud_1080),
         ("hud_3440x1440.png  scaled to %dpx" % ROW2_HEIGHT, hud_uw)],
        [("dialogue_1920x1080.png  HUD + dialogue panel  %dx%d"
          % Image.open(RESOLVED / "dialogue_1920x1080.png").size, dialogue)],
    ]

    row_widths = [sum(image.width for _, image in row) + 16 * (len(row) - 1)
                  for row in rows]
    width = max(row_widths) + 2 * MARGIN
    height = 2 * MARGIN + sum(CAPTION + row[0][1].height for row in rows) \
        + ROW_GAP * (len(rows) - 1)

    canvas = Image.new("RGB", (width, height), (18, 18, 20))
    draw = ImageDraw.Draw(canvas)
    caption_font = font(16)

    y = MARGIN
    for row, row_width in zip(rows, row_widths):
        x = MARGIN + (width - 2 * MARGIN - row_width) // 2
        draw.text((x, y + 6), "  |  ".join(label for label, _ in row),
                  fill=(232, 232, 232), font=caption_font)
        y += CAPTION
        for _, image in row:
            canvas.paste(image, (x, y))
            draw.rectangle((x - 1, y - 1, x + image.width, y + image.height),
                           outline=(70, 70, 74), width=1)
            x += image.width + 16
        y += row[0][1].height + ROW_GAP

    canvas.save(OUTPUT)
    print(f"review sheet: {OUTPUT}  {canvas.width}x{canvas.height}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
