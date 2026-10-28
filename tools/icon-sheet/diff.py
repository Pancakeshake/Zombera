#!/usr/bin/env python3
"""Compare a rendered HUD against the prototype and write the evidence files.

Usage: python tools/icon-sheet/diff.py <render.png> [label]

Outputs, under artifacts/icon-sheet:
  <label>_side_by_side.png  prototype left, render right, 1:1, labelled
  <label>_diff.png          abs difference amplified x3, every spec rect outlined
  <label>_diff.txt          band MAE plus one masked MAE/NCC line per element
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
NAMES_ALL = ARTIFACTS / "named_all"
NAMED = ARTIFACTS / "named"
PROTOTYPE = ROOT / "Assets" / "Art" / "prototype.png"
LAYOUT = TOOLS / "hud_layout.json"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

import numpy as np
from PIL import Image, ImageDraw, ImageFont


GROUP_COLOURS = {
    "Backdrop": (150, 150, 150, 255),
    "TopBar": (60, 230, 255, 255),
    "BottomBar": (70, 255, 100, 255),
    "Cards": (255, 185, 40, 255),
}


def load_layout():
    with LAYOUT.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def sprite_path(name: str) -> Path:
    candidate = NAMES_ALL / f"{name}.png"
    return candidate if candidate.exists() else NAMED / f"{name}.png"


def element_mask(element: dict, size) -> np.ndarray:
    width, height = size
    if not element["sprite"]:
        mask = np.zeros((height, width), dtype=np.uint8)
        x, y, w, h = element["x"], element["y"], element["w"], element["h"]
        x0, y0 = max(0, x), max(0, y)
        x1, y1 = min(width, x + w), min(height, y + h)
        if x1 > x0 and y1 > y0:
            mask[y0:y1, x0:x1] = 255
        return mask

    image = Image.open(sprite_path(element["sprite"])).convert("RGBA")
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
    cw = min(image.width - sx0, width - dx0)
    ch = min(image.height - sy0, height - dy0)
    full = Image.new("L", (width, height), 0)
    if cw > 0 and ch > 0:
        alpha = image.getchannel("A").crop((sx0, sy0, sx0 + cw, sy0 + ch))
        full.paste(alpha, (dx0, dy0))
    return np.asarray(full, dtype=np.uint8)


def masked_stats(render: np.ndarray, prototype: np.ndarray, mask: np.ndarray):
    selected = mask > 15
    if not selected.any():
        return 0.0, 0.0
    a = render[selected]
    b = prototype[selected]
    mae = float(np.abs(a - b).mean() * 255.0)
    a0 = a - a.mean(axis=0, keepdims=True)
    b0 = b - b.mean(axis=0, keepdims=True)
    denominator = float(np.sqrt((a0 * a0).sum() * (b0 * b0).sum()))
    ncc = float((a0 * b0).sum() / denominator) if denominator > 1e-12 else 0.0
    return mae, ncc


def font(size: int):
    try:
        return ImageFont.truetype("C:/Windows/Fonts/consola.ttf", size)
    except OSError:
        return ImageFont.load_default()


def make_side_by_side(prototype: Image.Image, render: Image.Image, label: str):
    header = 36
    width, height = prototype.size
    canvas = Image.new("RGB", (width * 2, height + header), (16, 16, 16))
    canvas.paste(prototype, (0, header))
    canvas.paste(render, (width, header))
    draw = ImageDraw.Draw(canvas)
    draw.text((10, 9), f"PROTOTYPE  {width}x{height}", fill=(230, 230, 230), font=font(17))
    draw.text((width + 10, 9), f"RENDER  {label}  {width}x{height}",
              fill=(230, 230, 230), font=font(17))
    draw.line((width, 0, width, canvas.height), fill=(80, 80, 80), width=1)
    path = ARTIFACTS / f"{label}_side_by_side.png"
    canvas.save(path)
    return path


def make_diff(prototype: np.ndarray, render: np.ndarray, elements, label: str):
    delta = np.clip(np.abs(render - prototype) * 255.0 * 3.0, 0, 255).astype(np.uint8)
    image = Image.fromarray(delta, "RGB").convert("RGBA")
    draw = ImageDraw.Draw(image, "RGBA")
    label_font = font(9)
    for element in elements:
        colour = GROUP_COLOURS.get(element["group"], (255, 255, 255, 255))
        x, y, w, h = element["x"], element["y"], element["w"], element["h"]
        draw.rectangle((x, y, x + w - 1, y + h - 1), outline=colour, width=1)
        if element["rot"]:
            cx, cy = x + w / 2.0, y + h / 2.0
            # Visible corner polygon of the rotated box.
            import math
            radians = math.radians(element["rot"])
            cos_a, sin_a = math.cos(radians), math.sin(radians)
            points = []
            for px, py in ((-w / 2, -h / 2), (w / 2, -h / 2), (w / 2, h / 2), (-w / 2, h / 2)):
                rx = cx + px * cos_a + py * sin_a
                ry = cy - px * sin_a + py * cos_a
                points.append((rx, ry))
            draw.line(points + [points[0]], fill=(255, 255, 0, 255), width=1)
        text = element["name"]
        box = draw.textbbox((0, 0), text, font=label_font)
        tw, th = box[2] - box[0], box[3] - box[1]
        tx = max(1, min(image.width - tw - 3, x + 2))
        ty = max(1, min(image.height - th - 3, y + 2))
        draw.rectangle((tx - 1, ty - 1, tx + tw + 1, ty + th + 1), fill=(0, 0, 0, 190))
        draw.text((tx, ty), text, font=label_font, fill=colour)
    path = ARTIFACTS / f"{label}_diff.png"
    image.convert("RGB").save(path)
    return path


def main() -> int:
    if len(sys.argv) < 2:
        print("usage: diff.py <render.png> [label]")
        return 2
    render_path = Path(sys.argv[1])
    if not render_path.is_absolute():
        render_path = (Path.cwd() / render_path).resolve()
    label = sys.argv[2] if len(sys.argv) > 2 else "offline"

    layout = load_layout()
    elements = layout["elements"]
    prototype_image = Image.open(PROTOTYPE).convert("RGB")
    render_image = Image.open(render_path).convert("RGB")
    if prototype_image.size != render_image.size:
        raise SystemExit(f"size mismatch: {prototype_image.size} vs {render_image.size}")

    prototype = np.asarray(prototype_image, dtype=np.float32) / 255.0
    render = np.asarray(render_image, dtype=np.float32) / 255.0

    world = next(item for item in elements if item["name"] == "Backdrop_World")
    top_end = int(world["y"])
    bottom_start = int(world["y"] + world["h"])
    height, width = prototype.shape[:2]

    def band_mae(y0, y1):
        return float(np.abs(render[y0:y1] - prototype[y0:y1]).mean() * 255.0)

    top_mae = band_mae(0, top_end)
    bottom_mae = band_mae(bottom_start, height)
    whole_mae = float(np.abs(render - prototype).mean() * 255.0)

    lines = [
        f"prototype: {PROTOTYPE}",
        f"render: {render_path}",
        f"design: {width}x{height}",
        f"top band 0..{top_end}: meanAbsErr {top_mae:.4f}",
        f"bottom band {bottom_start}..{height}: meanAbsErr {bottom_mae:.4f}",
        f"whole frame: meanAbsErr {whole_mae:.4f}",
        "elements (masked by sprite alpha; MAE 0-255, NCC over RGB):",
    ]

    for element in elements:
        mask = element_mask(element, (width, height))
        mae, ncc = masked_stats(render, prototype, mask)
        lines.append(f"{element['name']} {mae:.4f} {ncc:.4f}")

    side = make_side_by_side(prototype_image, render_image, label)
    diff_path = make_diff(prototype, render, elements, label)
    text_path = ARTIFACTS / f"{label}_diff.txt"
    text_path.write_text("\n".join(lines) + "\n", encoding="utf-8")

    print(f"side: {side}")
    print(f"diff: {diff_path}")
    print(f"text: {text_path}")
    print(f"top band {top_end:3d}: {top_mae:.4f}")
    print(f"bottom band {bottom_start:3d}..{height}: {bottom_mae:.4f}")
    print(f"whole frame: {whole_mae:.4f}")
    for line in lines[6:]:
        print(line)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
