#!/usr/bin/env python3
"""Stack the prototype, v1 and v3 renders into offline_compare.png.

Six full-width strips (three sources x top 0-108 / bottom 752-940), each
labelled.  The v1 render must have been produced with compose.py --layout
hud_layout.v1.json.
"""

from __future__ import annotations

import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

from PIL import Image, ImageDraw, ImageFont

PROTOTYPE = ROOT / "Assets" / "Art" / "prototype.png"
V1 = ARTIFACTS / "offline_v1_render.png"
V3 = ARTIFACTS / "offline_render.png"
OUTPUT = ARTIFACTS / "offline_compare.png"
TOP = (0, 0, 1672, 108)
BOTTOM = (0, 752, 1672, 940)
HEADER = 22


def font(size=14):
    for name in ("C:/Windows/Fonts/consola.ttf", "C:/Windows/Fonts/arial.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def main() -> int:
    rows = [
        ("PROTOTYPE", PROTOTYPE),
        ("V1 RENDER", V1),
        ("V3 RENDER", V3),
    ]
    images = [(label, Image.open(path).convert("RGB")) for label, path in rows]
    width = images[0][1].width
    height = len(images) * (2 * HEADER + (TOP[3] - TOP[1]) + (BOTTOM[3] - BOTTOM[1]))
    canvas = Image.new("RGB", (width, height), (18, 18, 18))
    draw = ImageDraw.Draw(canvas)
    label_font = font(14)
    y = 0
    for label, image in images:
        for band_name, box in (("TOP", TOP), ("BOTTOM", BOTTOM)):
            draw.rectangle((0, y, width, y + HEADER - 1), fill=(48, 48, 48))
            draw.text((8, y + 3), f"{label}  {band_name}  y {box[1]}-{box[3]}",
                      font=label_font, fill=(235, 235, 235))
            y += HEADER
            strip = image.crop(box)
            canvas.paste(strip, (0, y))
            y += strip.height
    OUTPUT.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(OUTPUT)
    print(f"compare: {OUTPUT} ({canvas.width}x{canvas.height})")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
