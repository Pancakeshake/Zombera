#!/usr/bin/env python3
"""Render an OFFLINE approximation of the live HUD after the v3 skin is applied.

No Unity, no prefab read: the rects are the v3 spec's canvas rects (the same
`x/y/w/h x 1920/1672, 1080/940` conversion the patch writes) and the sprites are
the published HudPreview sprites, falling back to the derived named_all copies.
The world backdrop is deliberately a flat dark grey, and the live strings are
placeholders ("Squad 1".."Squad 4", "DAY 3 | 11:11", "Survivor"), because those
are runtime text and not part of the prefab.

Decisions reflected here:
  * all nine cards wear Card_L_Plain_C, Card_L_Plain_C_Glow and Crown_Red;
  * cards 5-8 exist (authored), so the preview draws nine cards;
  * squad tabs wear the blank TopBtn_Plate_A pair, labels on top;
  * the clock wears Clock_Plate_Blank, with the live string over its text region;
  * NextArrow is present but its Button is not wired.

Usage: python tools/icon-sheet/live/preview_live.py
Output: artifacts/icon-sheet/live/live_offline_1920x1080.png
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
LAYOUT = ROOT / "tools/icon-sheet/hud_layout.json"
SPRITES = ROOT / "Assets/02_Shared/Art/UI/HudPreview/Sprites"
NAMED_ALL = ROOT / "artifacts/icon-sheet/named_all"
OUT = ROOT / "artifacts/icon-sheet/live/live_offline_1920x1080.png"

W, H = 1920, 1080
SX = W / 1672.0
SY = H / 940.0
BACKGROUND = (22, 24, 29, 255)
BOTTOM_BAR = "#1F1617"
CARD_FILL = "#262831"

# The full stock is on the venv site-packages like the other icon-sheet tools.
VENV_SITE = ROOT / "tools" / "icon-sheet" / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

import numpy as np  # noqa: E402
from PIL import Image, ImageDraw, ImageFont  # noqa: E402


def sprite_file(name: str) -> Path:
    direct = SPRITES / f"{name}.png"
    if direct.exists():
        return direct
    derived = NAMED_ALL / f"{name}.png"
    if derived.exists():
        return derived
    raise SystemExit(f"missing sprite: {name} (looked in HudPreview/Sprites and named_all)")


def load(name: str) -> Image.Image:
    return Image.open(sprite_file(name)).convert("RGBA")


def rect_of(element: dict) -> tuple[float, float, float, float]:
    return (element["x"] * SX, element["y"] * SY, element["w"] * SX, element["h"] * SY)


def hex_rgba(value: str, alpha: int = 255) -> tuple[int, int, int, int]:
    value = (value or "").lstrip("#")
    if len(value) != 6:
        return (255, 255, 255, alpha)
    return (int(value[0:2], 16), int(value[2:4], 16), int(value[4:6], 16), alpha)


def paste(canvas: Image.Image, image: Image.Image, x: float, y: float, w: float, h: float,
          rotation: float = 0.0) -> None:
    scaled = image.resize((max(1, round(w)), max(1, round(h))), Image.LANCZOS)
    if abs(rotation) > 0.01:
        scaled = scaled.rotate(rotation, expand=True, resample=Image.BICUBIC)
    canvas.alpha_composite(scaled, (round(x + (w - scaled.width) / 2),
                                   round(y + (h - scaled.height) / 2)))


def tint(image: Image.Image, rgba: tuple[float, float, float, float]) -> Image.Image:
    red, green, blue, alpha = (max(0.0, min(1.0, value)) for value in rgba)
    pixels = np.asarray(image).astype(np.float32)
    pixels[:, :, 0] *= red
    pixels[:, :, 1] *= green
    pixels[:, :, 2] *= blue
    pixels[:, :, 3] *= alpha
    return Image.fromarray(pixels.clip(0, 255).astype(np.uint8), "RGBA")


def font(size: float, bold: bool = True) -> ImageFont.FreeTypeFont:
    names = ("arialbd.ttf", "segoeuib.ttf") if bold else ("arial.ttf", "segoeui.ttf")
    for name in names:
        path = Path("C:/Windows/Fonts") / name
        if path.exists():
            return ImageFont.truetype(str(path), max(8, round(size)))
    return ImageFont.load_default()


def draw_label(canvas: Image.Image, text: str, box: tuple[float, float, float, float],
               size: float, colour, anchor: str = "mm", bold: bool = True) -> None:
    draw = ImageDraw.Draw(canvas)
    x, y, w, h = box
    if anchor == "mm":
        draw.text((x + w / 2, y + h / 2), text, font=font(size, bold), fill=colour, anchor="mm")
    elif anchor == "rm":
        draw.text((x + w - 4, y + h / 2), text, font=font(size, bold), fill=colour, anchor="rm")
    else:
        draw.text((x + 4, y + h / 2), text, font=font(size, bold), fill=colour, anchor="lm")


def main() -> int:
    layout = json.loads(LAYOUT.read_text(encoding="utf-8"))
    elements = layout["elements"]
    canvas = Image.new("RGBA", (W, H), BACKGROUND)

    # Stable sort: the design's `order` is the z-order; equal orders keep spec order.
    ordered = sorted(enumerate(elements), key=lambda pair: (pair[1].get("order", 0), pair[0]))
    drawn = 0

    for _, element in ordered:
        name = element["name"]
        if name == "Backdrop_World":
            continue

        x, y, w, h = rect_of(element)

        if name == "Backplate_Bottom":
            panel = Image.new("RGBA", (max(1, round(w)), max(1, round(h))), hex_rgba(BOTTOM_BAR))
            canvas.alpha_composite(panel, (round(x), round(y)))
            drawn += 1
            continue

        if name.endswith("_Fill"):
            # The fill is the authored inset Interior child at the v3 Fill rect; the card root is
            # transparent, so the frame's transparent corners do not show a rectangle.
            panel = Image.new("RGBA", (max(1, round(w)), max(1, round(h))),
                              hex_rgba(element.get("color") or CARD_FILL))
            canvas.alpha_composite(panel, (round(x), round(y)))
            drawn += 1
            continue

        if name == "Card0_Name":
            continue  # drawn with the card details after the loop

        if name == "Clock":
            paste(canvas, load("Clock_Plate_Blank"), x, y, w, h, element.get("rot", 0))
            box = (element["x"] + element["w"] * (89 / 281), element["y"] + element["h"] * (13 / 58),
                   element["w"] * (260 - 89) / 281, element["h"] * (46 - 13) / 58)
            cx, cy, cw, ch = (box[0] * SX, box[1] * SY, box[2] * SX, box[3] * SY)
            draw_label(canvas, "DAY 3 | 11:11", (cx, cy, cw, ch), 19 * SY,
                       (246, 246, 242, 255), anchor="rm")
            drawn += 1
            continue

        if name in ("SquadTab1", "SquadTab2", "SquadTab3", "SquadTab4"):
            index = int(name[-1])
            plate = "TopBtn_Plate_A_Selected" if index == 1 else "TopBtn_Plate_A"
            paste(canvas, load(plate), x, y, w, h)
            colour = (242, 247, 250, 255) if index == 1 else (209, 217, 224, 255)
            draw_label(canvas, f"Squad {index}", (x, y, w, h), 14, colour)
            drawn += 1
            continue

        sprite = element.get("sprite", "")
        if sprite:
            if name.endswith("_Frame"):
                sprite = "Card_L_Plain_C"
            paste(canvas, load(sprite), x, y, w, h, element.get("rot", 0))
            drawn += 1
        elif element.get("color"):
            panel = Image.new("RGBA", (max(1, round(w)), max(1, round(h))),
                              hex_rgba(element["color"]))
            canvas.alpha_composite(panel, (round(x), round(y)))
            drawn += 1

    cards = {element["name"]: element for element in elements if element["name"].startswith("Card")}
    card0 = rect_of(cards["Card0_Frame"])
    cx, cy, cw, ch = card0

    # Selection is runtime-driven; the live HUD starts with the player's card selected.
    paste(canvas, tint(load("Card_L_Plain_C_Glow"), (0.20, 0.55, 0.38, 0.50)), cx, cy, cw, ch)
    paste(canvas, load("Crown_Red"), cx + cw * 0.02, cy - ch * 0.02, cw * 0.24, ch * 0.24)
    draw_label(canvas, "Survivor", rect_of(cards["Card0_Name"]), 19.5 * SY, (255, 255, 255, 255),
               anchor="lm")

    OUT.parent.mkdir(parents=True, exist_ok=True)
    canvas.convert("RGB").save(OUT)
    print("wrote", OUT, canvas.size, "elements drawn", drawn)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
