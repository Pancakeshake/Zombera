#!/usr/bin/env python3
"""Build hud_layout.json v3 from the orchestrator's card/HUD decisions.

v2 is backed up once to hud_layout.v2.json.  Every art swap keeps its v2 rect as
the seed and is re-refined only within +-6 px and +-8% w/h by masked NCC, then
the tab row and the speed row are unified to one y/height.  Cards are rebuilt
from hollow frame + #262831 fill + derived details.

Usage: python tools/icon-sheet/build_v3.py
"""

from __future__ import annotations

import json
import math
import shutil
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
NAMED_ALL = ARTIFACTS / "named_all"
NAMED = ARTIFACTS / "named"
PROTOTYPE = ROOT / "Assets" / "Art" / "prototype.png"
LAYOUT = TOOLS / "hud_layout.json"
BACKUP = TOOLS / "hud_layout.v2.json"
V1 = TOOLS / "hud_layout.v1.json"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

import cv2
import numpy as np
from PIL import Image

WIDTH, HEIGHT = 1672, 940
SHIFT = 6
PCT = 0.08
CARD_Y, CARD_H, CARD_W = 803, 128, 180


def sprite_path(name: str) -> Path:
    candidate = NAMED_ALL / f"{name}.png"
    return candidate if candidate.exists() else NAMED / f"{name}.png"


def load_rgba(name: str) -> Image.Image:
    return Image.open(sprite_path(name)).convert("RGBA")


def sample(source: Image.Image, w: int, h: int):
    resized = source.resize((w, h), Image.BILINEAR)
    arr = np.asarray(resized, dtype=np.float32) / 255.0
    rgb = np.ascontiguousarray(arr[:, :, :3])
    alpha = (arr[:, :, 3] > 0.06).astype(np.uint8)
    eroded = cv2.erode(alpha, np.ones((3, 3), np.uint8), iterations=1)
    if eroded.sum() > alpha.sum() * 0.30:
        alpha = eroded
    return rgb, alpha.astype(np.float32)


def ncc_map(image: np.ndarray, rgb: np.ndarray, mask: np.ndarray) -> np.ndarray:
    mask3 = np.repeat(mask[:, :, None], 3, axis=2)
    weighted = rgb * mask3
    sum_i = cv2.matchTemplate(image, mask3, cv2.TM_CCORR)
    sum_i2 = cv2.matchTemplate(image * image, mask3, cv2.TM_CCORR)
    sum_ti = cv2.matchTemplate(image, weighted, cv2.TM_CCORR)
    count = float(mask3.sum())
    sum_t = float(weighted.sum())
    sum_t2 = float((rgb * weighted).sum())
    covariance = sum_ti - sum_i * sum_t / count
    variance_i = sum_i2 - sum_i * sum_i / count
    variance_t = sum_t2 - sum_t * sum_t / count
    dominant = np.sqrt(np.maximum(variance_i, 1e-9) * max(variance_t, 1e-9))
    return covariance / dominant


def mask_ncc(prototype, sprite, x, y, w, h):
    rgb, mask = sample(sprite, w, h)
    if mask.sum() < 32:
        return -1.0
    crop = np.ascontiguousarray(prototype[y:y + h, x:x + w])
    scores = np.nan_to_num(ncc_map(crop, rgb, mask), nan=-1.0,
                           posinf=-1.0, neginf=-1.0)
    return float(scores.max())


def refine(prototype, sprite_name, seed):
    """Masked-NCC search: position +-6 px, width/height +-8%."""
    source = load_rgba(sprite_name)
    sx, sy, sw, sh = (int(v) for v in seed)
    w_lo = max(4, int(math.ceil(sw * (1.0 - PCT))))
    w_hi = max(w_lo, int(math.floor(sw * (1.0 + PCT))))
    h_lo = max(4, int(math.ceil(sh * (1.0 - PCT))))
    h_hi = max(h_lo, int(math.floor(sh * (1.0 + PCT))))
    best = None
    for w in range(w_lo, w_hi + 1):
        for h in range(h_lo, h_hi + 1):
            rgb, mask = sample(source, w, h)
            if mask.sum() < 32:
                continue
            x0 = max(0, sx - SHIFT)
            y0 = max(0, sy - SHIFT)
            x1 = min(WIDTH, sx + SHIFT + w)
            y1 = min(HEIGHT, sy + SHIFT + h)
            if x1 - x0 < w or y1 - y0 < h:
                continue
            crop = np.ascontiguousarray(prototype[y0:y1, x0:x1])
            scores = np.nan_to_num(ncc_map(crop, rgb, mask), nan=-1.0,
                                   posinf=-1.0, neginf=-1.0)
            # Restrict the top-left to the +-6 px window.
            allowed = scores[:(y1 - y0 - h + 1), :(x1 - x0 - w + 1)]
            ax0 = sx - SHIFT - x0
            ay0 = sy - SHIFT - y0
            ax1 = min(allowed.shape[1], ax0 + 2 * SHIFT + 1)
            ay1 = min(allowed.shape[0], ay0 + 2 * SHIFT + 1)
            ax0, ay0 = max(0, ax0), max(0, ay0)
            window = allowed[ay0:ay1, ax0:ax1]
            if window.size == 0:
                continue
            index = int(np.nanargmax(window))
            yy, xx = np.unravel_index(index, window.shape)
            score = float(window[yy, xx])
            if best is None or score > best["score"]:
                best = {"score": score, "sprite": sprite_name,
                        "x": x0 + ax0 + int(xx), "y": y0 + ay0 + int(yy),
                        "w": w, "h": h}
    if best is None:
        raise RuntimeError(f"no fit for {sprite_name}")
    return best


def hollow_bbox(sprite_name: str):
    alpha = np.asarray(load_rgba(sprite_name))[:, :, 3]
    mask = (alpha < 16).astype(np.uint8)
    count, _labels, stats, _ = cv2.connectedComponentsWithStats(mask, 8)
    height, width = alpha.shape
    best = None
    for index in range(1, count):
        x, y, w, h, area = stats[index]
        if x == 0 or y == 0 or x + w == width or y + h == height:
            continue
        if best is None or area > best[4]:
            best = (int(x), int(y), int(w), int(h), int(area))
    if best is None:
        best = (int(width * 0.08), int(height * 0.08),
                int(width * 0.84), int(height * 0.84), 0)
    return best[:4], (width, height)


def inner_rect(element, sprite_name):
    (hx, hy, hw, hh), (sw, sh) = hollow_bbox(sprite_name)
    x = int(round(element["x"] + hx / sw * element["w"]))
    y = int(round(element["y"] + hy / sh * element["h"]))
    w = max(1, int(round(hw / sw * element["w"])))
    h = max(1, int(round(hh / sh * element["h"])))
    return x, y, w, h


def make_element(name, sprite, x, y, w, h, rot, order, group, button, colour=""):
    return {"name": name, "sprite": sprite, "x": int(x), "y": int(y),
            "w": int(w), "h": int(h), "rot": int(rot), "order": int(order),
            "group": group, "button": bool(button), "color": colour}


def main() -> int:
    started = time.time()
    if not BACKUP.exists():
        shutil.copyfile(LAYOUT, BACKUP)
        print(f"backup  : {BACKUP}")
    else:
        print(f"backup  : {BACKUP} (kept)")

    # Always seed from the v2 backup, so repeated runs are identical.
    v2 = json.loads(BACKUP.read_text(encoding="utf-8"))
    v1 = json.loads(V1.read_text(encoding="utf-8"))
    by2 = {element["name"]: element for element in v2["elements"]}
    by1 = {element["name"]: element for element in v1["elements"]}
    prototype = np.asarray(Image.open(PROTOTYPE).convert("RGB"),
                           dtype=np.float32) / 255.0

    elements = []

    # --- backdrop -----------------------------------------------------------
    elements.append(dict(by2["Backdrop_World"]))
    elements.append(make_element("Backplate_Top", "Bar_TopFrame", 0, 0,
                                 WIDTH, 105, 0, 2, "Backdrop", False))
    elements.append(dict(by2["Backplate_Bottom"]))
    plate = dict(by2["DecorativePlate"])
    plate.update(sprite="Bar_MeshStrip", color="")
    elements.append(plate)

    # --- top bar art swaps --------------------------------------------------
    tab_map = {
        "Tab_F1_Squad": "TopBtn_Tab_F1_Squad",
        "Tab_F2_Inventory": "TopBtn_Tab_F2_Inventory",
        "Tab_F3_Crafting": "TopBtn_Tab_F3_Crafting",
        "Tab_F4_Map": "TopBtn_Tab_F4_Map",
        "Tab_F5_Missions": "TopBtn_Tab_F5_Missions",
        "Tab_F6_Formations": "TopBtn_Tab_F6_Formations",
        "Tab_F7_Jobs": "TopBtn_Tab_F7_Jobs",
        "Tab_F8_Factions": "TopBtn_Tab_F8_Factions",
    }
    speed_map = {
        "Pause": "TopBtn_Speed_Pause",
        "Speed1x": "TopBtn_Speed_1x_Selected",
        "Speed2x": "TopBtn_Speed_2x",
        "Speed4x": "TopBtn_Speed_4x",
    }
    action_map = {
        "ActShield": "IconBtn_Shield",
        "ActTarget": "IconBtn_Target",
        "ActGroup": "IconBtn_Group",
        "ActWarning": "IconBtn_Warning",
        "ActGrid": "IconBtn_Grid",
        "AddSquad": "IconBtn_Add_Red",
    }

    refined = {}
    for name, sprite in {**tab_map, **speed_map, **action_map}.items():
        element = dict(by2[name])
        fit = refine(prototype, sprite, (element["x"], element["y"],
                                         element["w"], element["h"]))
        element.update(sprite=sprite, x=fit["x"], y=fit["y"],
                       w=fit["w"], h=fit["h"])
        refined[name] = element
        print(f"refine {name:22s} -> {sprite:30s} "
              f"({fit['x']},{fit['y']},{fit['w']},{fit['h']}) ncc {fit['score']:.4f}")

    def unify(names):
        heights = sorted(refined[name]["h"] for name in names)
        ys = sorted(refined[name]["y"] for name in names)
        height = heights[len(heights) // 2]
        y = ys[len(ys) // 2]
        for name in names:
            refined[name]["y"] = y
            refined[name]["h"] = height
        return y, height

    tab_y, tab_h = unify(list(tab_map))
    speed_y, speed_h = unify(list(speed_map))
    print(f"tab row    : y={tab_y} h={tab_h}")
    print(f"speed row  : y={speed_y} h={speed_h}")

    for name in tab_map:
        elements.append(refined[name])

    # Arrows, squad tabs and clock stay v1.
    for name in ("CollapseArrow", "NextArrow", "SquadTab1", "SquadTab2",
                 "SquadTab3", "SquadTab4", "Clock"):
        elements.append(dict(by1[name]))
    for name in action_map:
        elements.append(refined[name])
    for name in speed_map:
        elements.append(refined[name])

    # --- cards --------------------------------------------------------------
    gap = (1648 - 6 - 9 * CARD_W) / 8.0
    card_pitch = CARD_W + gap
    xs = [6 + int(math.floor(index * card_pitch + 0.5)) for index in range(9)]
    assert xs[0] == 6 and xs[-1] + CARD_W == 1648, xs

    # The selected leader: glow or no glow, whichever matches card0 better.
    scores = {}
    for candidate in ("Card_L_CrownRed_Glow", "Card_L_CrownRed"):
        element = make_element("probe", candidate, xs[0], CARD_Y, CARD_W, CARD_H,
                               0, 22, "Cards", True)
        ix, iy, iw, ih = inner_rect(element, candidate)
        # Compose fill + frame only, then score against the prototype card.
        canvas = Image.new("RGBA", (WIDTH, HEIGHT), (0, 0, 0, 255))
        from PIL import ImageDraw
        draw = ImageDraw.Draw(canvas)
        draw.rectangle((ix, iy, ix + iw - 1, iy + ih - 1), fill=(0x26, 0x28, 0x31, 255))
        frame = load_rgba(candidate).resize((CARD_W, CARD_H), Image.BILINEAR)
        canvas.alpha_composite(frame, (xs[0], CARD_Y))
        render = np.asarray(canvas.convert("RGB"), dtype=np.float32) / 255.0
        mask = sample(load_rgba(candidate), CARD_W, CARD_H)[1]
        selected = mask > 0.5
        a = render[CARD_Y:CARD_Y + CARD_H, xs[0]:xs[0] + CARD_W][selected]
        b = prototype[CARD_Y:CARD_Y + CARD_H, xs[0]:xs[0] + CARD_W][selected]
        a0 = a - a.mean(axis=0)
        b0 = b - b.mean(axis=0)
        denom = float(np.sqrt((a0 * a0).sum() * (b0 * b0).sum()))
        ncc = float((a0 * b0).sum() / denom) if denom > 1e-12 else 0.0
        scores[candidate] = ncc
    card0_sprite = max(scores, key=scores.get)
    print(f"card0 frame: {card0_sprite} (ncc " +
          ", ".join(f"{name}={score:.4f}" for name, score in scores.items()) + ")")

    frame_sprites = ([card0_sprite] + ["Card_L_Plain_C"] * 4 +
                     ["Card_L_CrownRed"] * 4)
    for index, sprite in enumerate(frame_sprites):
        x = xs[index]
        frame = make_element(f"Card{index}_Frame", sprite, x, CARD_Y, CARD_W,
                             CARD_H, 0, 22, "Cards", True)
        ix, iy, iw, ih = inner_rect(frame, sprite)
        fill = make_element(f"Card{index}_Fill", "", ix, iy, iw, ih, 0, 20,
                            "Cards", True, "#262831")
        elements.append(fill)
        elements.append(frame)

    details = []

    def detail(name, sprite, x, y, w, h, order=21):
        details.append(make_element(name, sprite, x, y, w, h, 0, order,
                                    "Cards", True))

    # Card0: portrait, chip, red plus, two bars, badges, name.
    detail("Card0_Portrait", "Card_Portrait_Survivor", xs[0] + 54, 830, 76, 70)
    detail("Card0_Bar_Red", "Slider_BarS_Red", xs[0] + 16, 900, 127, 11, 23)
    detail("Card0_Bar_Yellow", "Slider_BarS_Yellow", xs[0] + 16, 910, 127, 12, 23)
    detail("Card0_Badge_Heart", "Slider_BadgeS_Heart", xs[0] + 8, 900, 13, 10, 23)
    detail("Card0_Badge_Coin", "Slider_BadgeS_Coin", xs[0] + 7, 912, 13, 10, 23)
    detail("Card0_Chip", "Card_Chip", xs[0] + 14, 881, 43, 21, 23)
    detail("Card0_Plus", "Card_PlusRed", xs[0] + 149, 902, 16, 15, 23)

    for index in range(1, 9):
        x = xs[index]
        detail(f"Card{index}_Silhouette", "Card_Silhouette", x + 57, 840, 72, 61)
        detail(f"Card{index}_Chip", "Card_Chip", x + 14, 881, 43, 21, 23)
        detail(f"Card{index}_Plus", "Card_Plus", x + 160, 890, 14, 14, 23)

    for element in details:
        elements.append(element)

    name = {"name": "Card0_Name", "sprite": "", "x": 66, "y": 810, "w": 80,
            "h": 24, "rot": 0, "order": 23, "group": "Cards", "button": False,
            "color": "#FFFFFF", "text": "Survivor", "fontSize": 17,
            "align": "left", "bold": True}
    elements.append(name)

    layout = {"design": {"width": WIDTH, "height": HEIGHT}, "elements": elements}
    LAYOUT.write_text(json.dumps(layout, indent=2) + "\n", encoding="utf-8")
    print(f"layout  : {LAYOUT} ({len(elements)} elements, "
          f"{time.time() - started:.1f}s)")
    print("cards   : " + " ".join(str(x) for x in xs))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
