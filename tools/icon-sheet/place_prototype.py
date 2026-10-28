#!/usr/bin/env python3
"""Locate the named icon-sheet sprites in prototype.png with masked, multi-scale NCC.

Run it with the *system* Python; the script adds tools/icon-sheet/.venv/Lib/site-packages
to sys.path so numpy/opencv come from the venv while the process keeps the system
interpreter's write access to artifacts/.

Scores are true masked normalized cross-correlation over RGB: the alpha channel is a
pixel mask, and every candidate compares only the sprite's opaque/glowing pixels.
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

import cv2
import numpy as np
from PIL import Image, ImageDraw, ImageFont


SHEET_NAMED = ARTIFACTS / "named"
PROTOTYPE = ROOT / "Assets" / "Art" / "prototype.png"
LAYOUT = ARTIFACTS / "layout.json"
LAYOUT_CHECK = ARTIFACTS / "layout_check.png"
BACKPLATES = ARTIFACTS / "backplates.json"

# Left-to-right element order, with the sprite each one is known to wear.
TOP = [
    ("Tab_F1_Squad", "Tab_F1_Squad"),
    ("Tab_F2_Inventory", "Tab_F2_Inventory"),
    ("Tab_F3_Crafting", "Tab_F3_Crafting"),
    ("Tab_F4_Map", "Tab_F4_Map"),
    ("Tab_F5_Missions", "Tab_F5_Missions"),
    ("Tab_F6_Formations", "Tab_F6_Formations"),
    ("Tab_F7_Jobs", "Tab_F7_Jobs"),
    ("Tab_F8_Factions", "Tab_F8_Factions"),
    ("TimeGroup_Plate", "TimeGroup_Plate"),
    ("TopSpeed_Pause", "TopSpeed_Pause"),
    ("TopSpeed_1x_Selected", "TopSpeed_1x_Selected"),
    ("TopSpeed_2x", "TopSpeed_2x"),
    ("TopSpeed_4x", "TopSpeed_4x"),
    ("TopBar_Full", "TopBar_Full"),
]

BOTTOM = [
    ("Arrow_Left", "Arrow_Left", (0, 0, 90, 830), True),
    ("Arrow_Right", "Arrow_Right", (40, 0, 160, 830), True),
    ("SquadTab_1_Selected", "SquadTab_1_Selected", (90, 0, 260, 830), False),
    ("SquadTab_2", "SquadTab_2", (220, 0, 380, 830), False),
    ("SquadTab_3", "SquadTab_3", (330, 0, 490, 830), False),
    ("SquadTab_4", "SquadTab_4", (440, 0, 600, 830), False),
    ("SquadTab_Add", "SquadTab_Add", (550, 0, 680, 830), False),
    ("Action_Shield", "Action_Shield", (620, 0, 730, 830), False),
    ("Action_Target", "Action_Target", (680, 0, 790, 830), False),
    ("Action_Group", "Action_Group", (740, 0, 850, 830), False),
    ("Action_Warning", "Action_Warning", (800, 0, 910, 830), False),
    ("Action_Grid", "Action_Grid", (850, 0, 970, 830), False),
]

STRIP_CHOICES = ["Strip_Plate", "Strip_Thin"]

CARDS = [
    ("Card_0_Filled", "Card_Filled_Survivor", (0, 150, 220, 920)),
    ("Card_1_Empty", "Card_Empty", (155, 150, 410, 920)),
    ("Card_2_Empty", "Card_Empty", (340, 150, 600, 920)),
    ("Card_3_Empty", "Card_Empty", (530, 150, 790, 920)),
    ("Card_4_Empty", "Card_Empty", (710, 150, 970, 920)),
    ("Card_5_CrownRed", "Card_Empty_CrownRed", (890, 150, 1140, 920)),
    ("Card_6_CrownRed", "Card_Empty_CrownRed", (1065, 150, 1320, 920)),
    ("Card_7_CrownRed", "Card_Empty_CrownRed", (1250, 150, 1500, 920)),
    ("Card_8_CrownRed", "Card_Empty_CrownRed", (1430, 150, 1672, 920)),
]


def load_sprite(name: str):
    image = Image.open(SHEET_NAMED / f"{name}.png").convert("RGBA")
    array = np.array(image, dtype=np.float32) / 255.0
    rgb = np.ascontiguousarray(array[:, :, :3])
    alpha = np.ascontiguousarray(array[:, :, 3])
    mask = alpha > 0.06
    # Erode one pixel off the alpha fringe: the prototype composites each sprite over a
    # different backdrop, so the outermost antialiased row is not a reliable match.
    kernel = np.ones((3, 3), np.uint8)
    eroded = cv2.erode(mask.astype(np.uint8), kernel, iterations=1).astype(bool)
    if eroded.sum() > mask.sum() * 0.25:
        mask = eroded
    return rgb, mask.astype(np.float32)


def ncc_map(image: np.ndarray, template: np.ndarray, mask: np.ndarray) -> np.ndarray:
    """Masked RGB NCC at every top-left position."""
    height, width = template.shape[:2]
    mask3 = np.repeat(mask[:, :, None], 3, axis=2)
    weighted = template * mask3

    sum_i = cv2.matchTemplate(image, mask3, cv2.TM_CCORR)
    sum_i2 = cv2.matchTemplate(image * image, mask3, cv2.TM_CCORR)
    sum_ti = cv2.matchTemplate(image, weighted, cv2.TM_CCORR)

    count = float(mask3.sum())
    sum_t = float(weighted.sum())
    sum_t2 = float((template * weighted).sum())

    covariance = sum_ti - sum_i * sum_t / count
    variance_i = sum_i2 - sum_i * sum_i / count
    variance_t = sum_t2 - sum_t * sum_t / count
    denominator = np.sqrt(np.maximum(variance_i, 1e-9) * max(variance_t, 1e-9))
    return covariance / denominator


def scaled(rgb: np.ndarray, mask: np.ndarray, scale: float):
    height, width = rgb.shape[:2]
    size = (max(4, int(round(width * scale))), max(4, int(round(height * scale))))
    interpolation = cv2.INTER_AREA if scale < 1.0 else cv2.INTER_LINEAR
    rgb2 = cv2.resize(rgb, size, interpolation=interpolation)
    mask2 = cv2.resize(mask, size, interpolation=interpolation)
    return rgb2, (mask2 > 0.1).astype(np.float32)


def rotate(rgb: np.ndarray, mask: np.ndarray, degrees: int):
    if degrees == 0:
        return rgb, mask
    turns = {90: 1, -90: 3, 180: 2}[degrees]
    return np.ascontiguousarray(np.rot90(rgb, turns)), np.ascontiguousarray(np.rot90(mask, turns))


def search(image: np.ndarray, rgb: np.ndarray, mask: np.ndarray, roi, rotations):
    x0, y0, x1, y1 = roi
    crop = np.ascontiguousarray(image[y0:y1, x0:x1])

    best = None
    for degrees in rotations:
        r_rgb, r_mask = rotate(rgb, mask, degrees)
        base_h, base_w = r_rgb.shape[:2]
        max_scale = 1.35
        min_scale = 0.85
        # Don't let a huge template exceed the search crop.
        max_scale = min(max_scale, (crop.shape[1] - 1) / base_w, (crop.shape[0] - 1) / base_h)
        if max_scale < min_scale:
            continue
        scales = np.arange(min_scale, max_scale + 1e-9, 0.01)
        seen = set()
        for scale in scales:
            height = int(round(base_h * scale))
            width = int(round(base_w * scale))
            key = (degrees, height, width)
            if key in seen:
                continue
            seen.add(key)
            t_rgb, t_mask = scaled(r_rgb, r_mask, scale)
            if t_rgb.shape[0] >= crop.shape[0] or t_rgb.shape[1] >= crop.shape[1]:
                continue
            scores = ncc_map(crop, t_rgb, t_mask)
            index = int(np.nanargmax(scores))
            score = float(scores.flat[index])
            yy, xx = np.unravel_index(index, scores.shape)
            if best is None or score > best["score"]:
                best = {
                    "score": score,
                    "x": x0 + int(xx),
                    "y": y0 + int(yy),
                    "scale": float(scale),
                    "rotationDeg": degrees,
                    "w": t_rgb.shape[1],
                    "h": t_rgb.shape[0],
                }

    if best is None:
        raise RuntimeError("template does not fit the search region")

    # Refine scale around the coarse winner, then take the best exact integer position
    # that scale produces.  A second pass at 0.002 is enough to pin a 0.01 coarse step.
    base_rgb, base_mask = rotate(rgb, mask, best["rotationDeg"])
    base_h, base_w = base_rgb.shape[:2]
    for step, radius in ((0.002, 0.02),):
        for scale in np.arange(best["scale"] - radius, best["scale"] + radius + 1e-9, step):
            if scale < 0.85 or scale > 1.35:
                continue
            t_rgb, t_mask = scaled(base_rgb, base_mask, float(scale))
            if t_rgb.shape[0] >= crop.shape[0] or t_rgb.shape[1] >= crop.shape[1]:
                continue
            scores = ncc_map(crop, t_rgb, t_mask)
            index = int(np.nanargmax(scores))
            score = float(scores.flat[index])
            if score > best["score"] + 1e-9:
                yy, xx = np.unravel_index(index, scores.shape)
                best = {
                    "score": score,
                    "x": x0 + int(xx),
                    "y": y0 + int(yy),
                    "scale": float(scale),
                    "rotationDeg": best["rotationDeg"],
                    "w": t_rgb.shape[1],
                    "h": t_rgb.shape[0],
                }
    return best


def full_roi():
    return (0, 0, 1672, 940)


def with_offset(roi, dx=0, dy=0):
    x0, y0, x1, y1 = roi
    return (x0 + dx, y0 + dy, x1 + dx, y1 + dy)


def mean_dark_colour(image: np.ndarray, rect, luminance_max=105, chroma_max=30):
    x, y, w, h = rect
    block = image[y:y + h, x:x + w]
    lum = block @ np.array([0.299, 0.587, 0.114], dtype=np.float32)
    chroma = block.max(axis=2) - block.min(axis=2)
    chosen = block[(lum > 5) & (lum < luminance_max) & (chroma < chroma_max)]
    if chosen.size == 0:
        chosen = block.reshape(-1, 3)
    mean = chosen.mean(axis=0) * 255.0
    return [int(round(float(v))) for v in mean]


def backplate_findings(image: np.ndarray, top_match, strip_match):
    top = {"x": 0, "y": 0, "w": 1672, "h": 102}
    bottom = {"x": 0, "y": 759, "w": 1672, "h": 181}
    # The exposed strip between the bottom buttons and the card row, and the bottom
    # margin, are backplate rather than a control.
    bottom_samples = [(0, 797, 1672, 8), (0, 936, 1672, 4), (0, 760, 10, 180)]
    pixels = []
    for x, y, w, h in bottom_samples:
        pixels.append(image[y:y + h, x:x + w].reshape(-1, 3))
    bottom_pixels = np.concatenate(pixels, axis=0)
    bottom_lum = bottom_pixels @ np.array([0.299, 0.587, 0.114], dtype=np.float32)
    bottom_chroma = bottom_pixels.max(axis=1) - bottom_pixels.min(axis=1)
    chosen = bottom_pixels[(bottom_lum > 5) & (bottom_lum < 105) & (bottom_chroma < 30)]
    bottom_mean = [int(round(float(v))) for v in chosen.mean(axis=0) * 255.0] if len(chosen) else [0, 0, 0]

    top_mean = mean_dark_colour(image, (0, 0, 1672, 102))
    return {
        "Top": {
            "rect": [0, 0, 1672, 102],
            "meanColor": top_mean,
            "matches": "TopBar_Full" if top_match["score"] >= 0.90 else "none",
            "matchScore": round(float(top_match["score"]), 5),
            "matchScale": round(float(top_match["scale"]), 4),
            "note": "TopBar_Full is the only named sprite covering this plate; its transparent "
                    "gaps between tabs are part of the same sprite, not a separate backplate.",
        },
        "Bottom": {
            "rect": [0, 759, 1672, 181],
            "meanColor": bottom_mean,
            "matches": "none",
            "matchScore": round(float(strip_match["score"]), 5),
            "matchScale": round(float(strip_match["scale"]), 4),
            "note": "The full-width plate behind the bottom controls and cards is not a named "
                    "sprite. Strip_Plate/Strip_Thin match only the decorative strip drawn on top "
                    "of it; the measured score is that strip's, not the plate's.",
        },
    }


def draw_label(draw, xy, text, font, fill=(255, 255, 255, 255)):
    x, y = xy
    box = draw.textbbox((x, y), text, font=font)
    draw.rectangle((box[0] - 2, box[1] - 1, box[2] + 2, box[3] + 1), fill=(0, 0, 0, 210))
    draw.text((x, y), text, font=font, fill=fill)


def colour_for(score):
    if score >= 0.90:
        return (70, 255, 90, 255)
    if score >= 0.75:
        return (255, 228, 40, 255)
    return (255, 55, 55, 255)


def make_check(image: np.ndarray, layout, backplates):
    output = Image.fromarray(np.clip(image * 255.0, 0, 255).astype(np.uint8), "RGB").convert("RGBA")
    draw = ImageDraw.Draw(output)
    try:
        font = ImageFont.truetype("C:/Windows/Fonts/consola.ttf", 10)
    except OSError:
        font = ImageFont.load_default()

    # Backplates are measurement regions, not sprites; show them in grey dash and keep
    # the green/yellow/red language for the sprite matches.
    for name, item in (("Backplate_Top", backplates["Top"]), ("Backplate_Bottom", backplates["Bottom"])):
        x, y, w, h = item["rect"]
        for xx in range(x, x + w, 12):
            draw.line((xx, y, min(xx + 6, x + w), y), fill=(180, 180, 180, 220), width=1)
            draw.line((xx, y + h - 1, min(xx + 6, x + w), y + h - 1), fill=(180, 180, 180, 220), width=1)
        for yy in range(y, y + h, 12):
            draw.line((x, yy, x, min(yy + 6, y + h)), fill=(180, 180, 180, 220), width=1)
            draw.line((x + w - 1, yy, x + w - 1, min(yy + 6, y + h)), fill=(180, 180, 180, 220), width=1)
        draw_label(draw, (x + 4, y + 3), f"{name} {w}x{h} mean={tuple(item['meanColor'])}", font, (210, 210, 210, 255))

    placed_labels = []
    for item in layout:
        x, y, w, h = item["x"], item["y"], item["w"], item["h"]
        colour = colour_for(item["score"])
        draw.rectangle((x, y, x + w - 1, y + h - 1), outline=colour, width=1)
        # Label above when there is room, otherwise below; nudge to avoid earlier labels.
        tw, th = draw.textbbox((0, 0), item["origin"], font=font)[2:]
        candidates = [(x, y - th - 4), (x, y + h + 2), (x + w + 3, y), (x - tw - 3, y)]
        chosen = candidates[0]
        for cx, cy in candidates:
            cx = max(2, min(1670 - tw, cx))
            cy = max(2, min(938 - th, cy))
            box = (cx - 1, cy - 1, cx + tw + 1, cy + th + 1)
            if not any(box[0] < b[2] and box[2] > b[0] and box[1] < b[3] and box[3] > b[1]
                       for b in placed_labels):
                chosen = (cx, cy)
                break
        placed_labels.append((chosen[0] - 1, chosen[1] - 1, chosen[0] + tw + 1, chosen[1] + th + 1))
        draw_label(draw, chosen, item["origin"], font, (255, 255, 255, 255))

    output.convert("RGB").save(LAYOUT_CHECK)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--only", action="append", default=[], help="debug: element name to run")
    args = parser.parse_args()

    prototype = np.asarray(Image.open(PROTOTYPE).convert("RGB"), dtype=np.float32) / 255.0
    layout = []
    debug = {}

    only = set(args.only)

    def run(element, sprite, roi, rotations=(0,)):
        if only and element not in only and sprite not in only:
            return None
        rgb, mask = load_sprite(sprite)
        result = search(prototype, rgb, mask, roi, rotations)
        entry = {
            "element": element,
            "sprite": sprite,
            "x": int(result["x"]),
            "y": int(result["y"]),
            "w": int(result["w"]),
            "h": int(result["h"]),
            "scale": round(float(result["scale"]), 3),
            "score": round(float(result["score"]), 4),
            "rotationDeg": int(result["rotationDeg"]),
            "origin": element,
        }
        layout.append(entry)
        debug[element] = result
        print(f"{element:24s} {sprite:28s} {entry['x']:4d},{entry['y']:3d} "
              f"{entry['w']:4d}x{entry['h']:3d} scale {entry['scale']:.3f} "
              f"score {entry['score']:.4f} rot {entry['rotationDeg']}")
        return entry

    # Top bar.
    for element, sprite in TOP:
        roi = (0, 0, 1672, 140) if element != "TopBar_Full" else (0, 0, 1672, 140)
        run(element, sprite, roi)

    # Bottom bar row.
    for element, sprite, xroi, rotate_arrows in BOTTOM:
        roi = (xroi[0], 740, xroi[2], 825)
        rotations = (0, 90, -90, 180) if rotate_arrows else (0,)
        run(element, sprite, roi, rotations)

    # Strip: both candidates are measured, the better one is kept.
    strip_candidates = []
    for sprite in STRIP_CHOICES:
        if only and "DecorativeStrip" not in only and sprite not in only:
            continue
        rgb, mask = load_sprite(sprite)
        result = search(prototype, rgb, mask, (780, 740, 1500, 825), (0,))
        strip_candidates.append((result["score"], sprite, result))
    if strip_candidates:
        score, sprite, result = max(strip_candidates, key=lambda item: item[0])
        entry = {
            "element": "DecorativeStrip",
            "sprite": sprite,
            "x": int(result["x"]),
            "y": int(result["y"]),
            "w": int(result["w"]),
            "h": int(result["h"]),
            "scale": round(float(result["scale"]), 3),
            "score": round(float(score), 4),
            "rotationDeg": 0,
            "origin": "DecorativeStrip",
        }
        layout.append(entry)
        debug["DecorativeStrip"] = result
        print(f"{'DecorativeStrip':24s} {sprite:28s} {entry['x']:4d},{entry['y']:3d} "
              f"{entry['w']:4d}x{entry['h']:3d} scale {entry['scale']:.3f} "
              f"score {entry['score']:.4f} rot 0")
        for other_score, other_sprite, _ in strip_candidates:
            if other_sprite != sprite:
                print(f"  (rejected {other_sprite}: score {other_score:.4f})")
    else:
        result = {"score": 0.0, "scale": 0.0}
        sprite = "Strip_Plate"

    run("Clock_Plate", "Clock_Plate", (1350, 740, 1672, 825))

    # Cards: one window per slot, so four identical empty cards cannot collapse onto the
    # same best-looking position.
    for element, sprite, window in CARDS:
        run(element, sprite, (window[0], 790, window[2], 940))

    # The top-backplate judgement uses the already-measured TopBar_Full score.  The
    # bottom match score reported in backplates.json is Strip_Plate's, with a note that it
    # is the strip on top of the plate, not the plate itself.
    if "TopBar_Full" in debug:
        top_match = debug["TopBar_Full"]
        strip_match = debug.get("DecorativeStrip", {"score": 0.0, "scale": 0.0})
        backplates = backplate_findings(prototype, top_match, strip_match)
    else:
        backplates = None

    if only:
        return 0

    # Remove the debug-only origin key from the persisted schema.
    for item in layout:
        item.pop("origin", None)

    with LAYOUT.open("w", encoding="utf-8") as handle:
        json.dump(layout, handle, indent=2)
        handle.write("\n")
    with BACKPLATES.open("w", encoding="utf-8") as handle:
        json.dump(backplates, handle, indent=2)
        handle.write("\n")

    make_check(prototype, layout, backplates)
    print(f"layout  : {LAYOUT}")
    print(f"check   : {LAYOUT_CHECK}")
    print(f"plate   : {BACKPLATES}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
