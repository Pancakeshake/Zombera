#!/usr/bin/env python3
"""Render tools/icon-sheet/hud_layout.json to artifacts/icon-sheet/offline_render.png.

Every sprite is resized independently in X and Y with PIL bilinear resampling,
then rotated about its box centre, then alpha-composited in ascending draw order.
Solid elements are painted from their #RRGGBB colour.

Two input modes:

  --layout <file>       design-frame layout (x/y/w/h in 1672x940 design px)
  --resolved <file>     resolve_layout.py output (x/y/w/h already in screen px);
                        fonts and gap furniture scale by the file's "scale"

A resolved dialogue panel can be composited on top of a resolved HUD with
--overlay, and --backdrop <sprite> paints a full-screen backdrop first.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
NAMED_ALL = ARTIFACTS / "named_all"
NAMED = ARTIFACTS / "named"
LAYOUT = TOOLS / "hud_layout.json"
OUTPUT = ARTIFACTS / "offline_render.png"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

from PIL import Image, ImageDraw, ImageFont

TEXT_FONT = ROOT / "Assets" / "TextMesh Pro" / "Fonts" / "LiberationSans.ttf"
MAGENTA = (255, 0, 255, 255)


def load_layout(path=LAYOUT):
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def sprite_path(name: str) -> Path:
    """Prefer the fully named sprites; fall back to the legacy named/ set."""
    candidate = NAMED_ALL / f"{name}.png"
    return candidate if candidate.exists() else NAMED / f"{name}.png"


def load_sprite(name: str) -> Image.Image:
    return Image.open(sprite_path(name)).convert("RGBA")


def text_font(element: dict, scale: float) -> ImageFont.FreeTypeFont:
    size = max(1, int(round((element.get("fontSize") or 20) * scale)))
    return ImageFont.truetype(str(TEXT_FONT), size)


def draw_text(canvas: Image.Image, element: dict, scale: float = 1.0):
    """Schema extension: text/fontSize/align/bold rendered with LiberationSans.

    Text is vertically centred inside the element box; bold is the same glyphs
    drawn again 1 px to the right.
    """
    colour = element.get("color") or "#FFFFFF"
    rgb = tuple(int(colour[i:i + 2], 16) for i in (1, 3, 5))
    font = text_font(element, scale)
    ascent, descent = font.getmetrics()
    x, y, w, h = (element["x"], element["y"], element["w"], element["h"])
    text = element["text"]
    overlay = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    draw = ImageDraw.Draw(overlay)
    text_width = draw.textlength(text, font=font)
    align = element.get("align") or "left"
    if align == "center":
        tx = x + (w - text_width) / 2.0
    elif align == "right":
        tx = x + w - text_width
    else:
        tx = x
    ty = y + (h - (ascent + descent)) / 2.0
    draw.text((tx, ty), text, font=font, fill=rgb + (255,))
    if element.get("bold"):
        draw.text((tx + 1, ty), text, font=font, fill=rgb + (255,))
    canvas.alpha_composite(overlay)


def dashed_segment(draw, x0, y0, x1, y1, dash, gap, width):
    """Dashed line from (x0, y0) to (x1, y1)."""
    dx, dy = x1 - x0, y1 - y0
    length = (dx * dx + dy * dy) ** 0.5
    if length <= 0:
        return
    ux, uy = dx / length, dy / length
    step = dash + gap
    pos = 0.0
    while pos < length:
        end = min(pos + dash, length)
        draw.line((x0 + ux * pos, y0 + uy * pos, x0 + ux * end, y0 + uy * end),
                  fill=MAGENTA, width=width)
        pos += step


def draw_gap(canvas: Image.Image, element: dict, scale: float = 1.0):
    """Schema extension: dashed magenta box + small magenta label for a MISSING piece."""
    x, y, w, h = element["x"], element["y"], element["w"], element["h"]
    dash = max(3, int(round(6 * scale)))
    gap = max(2, int(round(4 * scale)))
    width = max(1, int(round(2 * scale)))
    overlay = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    draw = ImageDraw.Draw(overlay, "RGBA")
    draw.rectangle((x, y, x + w - 1, y + h - 1), fill=(255, 0, 255, 32))
    dashed_segment(draw, x, y, x + w - 1, y, dash, gap, width)
    dashed_segment(draw, x + w - 1, y, x + w - 1, y + h - 1, dash, gap, width)
    dashed_segment(draw, x + w - 1, y + h - 1, x, y + h - 1, dash, gap, width)
    dashed_segment(draw, x, y + h - 1, x, y, dash, gap, width)

    label = element["gap"]
    font = ImageFont.truetype(str(TEXT_FONT), max(8, int(round(10 * scale))))
    text_width = draw.textlength(label, font=font)
    ascent, descent = font.getmetrics()
    text_height = ascent + descent
    lx = x + (w - text_width) / 2.0
    lx = max(1, min(canvas.width - text_width - 1, lx))
    ly = y + h + 2
    if ly + text_height > canvas.height - 1:
        ly = max(1, y - text_height - 2)
    # Dark backing keeps the small magenta label readable over bright art.
    draw.rectangle((lx - 2, ly - 1, lx + text_width + 2, ly + text_height + 1),
                   fill=(0, 0, 0, 170))
    draw.text((lx + 1, ly + 1), label, font=font, fill=(0, 0, 0, 220))
    draw.text((lx, ly), label, font=font, fill=MAGENTA)
    canvas.alpha_composite(overlay)


def draw_sprite(canvas: Image.Image, element: dict):
    image = load_sprite(element["sprite"])
    if image.size != (element["w"], element["h"]):
        image = image.resize((element["w"], element["h"]), Image.BILINEAR)
    if element["rot"]:
        image = image.rotate(element["rot"], expand=True, resample=Image.BILINEAR)
    cx = element["x"] + element["w"] / 2.0
    cy = element["y"] + element["h"] / 2.0
    dx = int(round(cx - image.width / 2.0))
    dy = int(round(cy - image.height / 2.0))
    sx0, sy0 = max(0, -dx), max(0, -dy)
    dx0, dy0 = max(0, dx), max(0, dy)
    cw = min(image.width - sx0, canvas.width - dx0)
    ch = min(image.height - sy0, canvas.height - dy0)
    if cw > 0 and ch > 0:
        canvas.alpha_composite(image.crop((sx0, sy0, sx0 + cw, sy0 + ch)), (dx0, dy0))


def draw_solid(canvas: Image.Image, element: dict):
    colour = element.get("color") or "#000000"
    rgb = tuple(int(colour[i:i + 2], 16) for i in (1, 3, 5))
    overlay = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    draw = ImageDraw.Draw(overlay)
    x, y, w, h = element["x"], element["y"], element["w"], element["h"]
    draw.rectangle((x, y, x + w - 1, y + h - 1), fill=rgb + (255,))
    canvas.alpha_composite(overlay)


def draw_element(canvas: Image.Image, element: dict, scale: float = 1.0):
    if element.get("gap"):
        if element.get("sprite"):
            draw_sprite(canvas, element)
        draw_gap(canvas, element, scale)
        return
    if element.get("text"):
        draw_text(canvas, element, scale)
        return
    if element.get("sprite"):
        draw_sprite(canvas, element)
        return
    draw_solid(canvas, element)


def draw_elements(canvas: Image.Image, elements, scale: float = 1.0):
    for _, element in sorted(enumerate(elements),
                             key=lambda pair: (pair[1]["order"], pair[0])):
        draw_element(canvas, element, scale)


def as_resolved(layout: dict) -> dict:
    """Design-frame layout treated as an unscaled, already-pixel-identical frame."""
    width = int(layout["design"]["width"])
    height = int(layout["design"]["height"])
    return {"screen": {"w": width, "h": height}, "scale": 1.0,
            "elements": layout["elements"]}


def render(data: dict, backdrop: str | None = None, overlays=()) -> Image.Image:
    width = int(data["screen"]["w"])
    height = int(data["screen"]["h"])
    scale = float(data.get("scale") or 1.0)
    canvas = Image.new("RGBA", (width, height), (0, 0, 0, 255))
    if backdrop:
        image = load_sprite(backdrop).resize((width, height), Image.BILINEAR)
        canvas.alpha_composite(image)
    draw_elements(canvas, data["elements"], scale)
    for overlay in overlays:
        draw_elements(canvas, overlay["elements"], float(overlay.get("scale") or scale))
    return canvas


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--layout", type=Path, default=None,
                        help="design-frame layout (default hud_layout.json if no --resolved)")
    parser.add_argument("--resolved", type=Path, default=None,
                        help="resolve_layout.py output: draw from its pixel rects")
    parser.add_argument("--overlay", type=Path, action="append", default=[],
                        help="resolved json drawn on top (repeatable)")
    parser.add_argument("--backdrop", default=None,
                        help="sprite name painted full-screen before the elements")
    parser.add_argument("--output", type=Path, default=None)
    args = parser.parse_args()

    if args.resolved:
        data = load_layout(args.resolved)
        overlays = [load_layout(path) for path in args.overlay]
        if args.output is None:
            name = "hud" if not overlays else "composite"
            output = ARTIFACTS / "resolved" / f"{name}_{data['screen']['w']}x{data['screen']['h']}.png"
        else:
            output = args.output
    else:
        layout = load_layout(args.layout or LAYOUT)
        data = as_resolved(layout)
        overlays = [load_layout(path) for path in args.overlay]
        output = args.output or OUTPUT

    if not output.is_absolute():
        output = Path.cwd() / output
    canvas = render(data, backdrop=args.backdrop, overlays=overlays)
    output.parent.mkdir(parents=True, exist_ok=True)
    canvas.convert("RGB").save(output)
    print(f"render: {output}")
    print(f"screen {canvas.width}x{canvas.height}  scale {data.get('scale')}")
    if args.backdrop:
        print(f"backdrop: {args.backdrop}")
    for path in args.overlay:
        print(f"overlay: {path}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
