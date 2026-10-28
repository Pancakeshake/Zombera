#!/usr/bin/env python3
# NOTE: This script writes hud_layout.auto.json, NOT hud_layout.json.
# hud_layout.json is hand-tuned (decorative plate, card grid, red-crown sprites)
# and must never be overwritten by an automated refine run.  Run this script to
# regenerate the automatic proposal, then hand-edit hud_layout.json if you want
# to adopt any of it.
"""Refine the HUD element layout against Assets/Art/prototype.png.

The prototype was redrawn from the named icon-sheet sprites: every element is
scaled independently in X and Y.  This script searches a small window around the
hand-measured seeds using masked RGB NCC, with a coarse size sweep followed by a
one-pixel refine.  It also scores backplate candidates by mean absolute error and
emits the automatic proposal at tools/icon-sheet/hud_layout.auto.json — it never
writes the hand-tuned hud_layout.json consumed by compose.py and Unity.

Run with the *system* Python.  numpy/OpenCV come from tools/icon-sheet/.venv via
the same sys.path insertion used by place_prototype.py.
"""

from __future__ import annotations

import json
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
NAMED = ARTIFACTS / "named"
PROTOTYPE = ROOT / "Assets" / "Art" / "prototype.png"
LAYOUT = TOOLS / "hud_layout.auto.json"
WORLD = NAMED / "Backdrop_World.png"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

import cv2
import numpy as np
from PIL import Image, ImageDraw

WIDTH, HEIGHT = 1672, 940
TOP_BOTTOM = 105          # first world pixel row
BOTTOM_TOP = 757          # first bottom-band pixel row
TOP_RECT = (0, 0, WIDTH, TOP_BOTTOM)
BOTTOM_RECT = (0, BOTTOM_TOP, WIDTH, HEIGHT - BOTTOM_TOP)
DECOR_RECT = (895, 760, 515, 45)

# element, candidate sprites (best NCC wins), seed x,y,w,h, group, order, button,
# allowed rotations for the *visible* image.  Rotation values are degrees CCW.
TOP_ELEMENTS = [
    ("Tab_F1_Squad", ["Tab_F1_Squad"], (7, 1, 156, 104), "TopBar", 10, True, (0,)),
    ("Tab_F2_Inventory", ["Tab_F2_Inventory"], (162, 1, 144, 103), "TopBar", 10, True, (0,)),
    ("Tab_F3_Crafting", ["Tab_F3_Crafting"], (304, 0, 148, 105), "TopBar", 10, True, (0,)),
    ("Tab_F4_Map", ["Tab_F4_Map"], (445, 0, 148, 105), "TopBar", 10, True, (0,)),
    ("Tab_F5_Missions", ["Tab_F5_Missions"], (592, 1, 146, 103), "TopBar", 10, True, (0,)),
    ("Tab_F6_Formations", ["Tab_F6_Formations"], (736, 1, 145, 103), "TopBar", 10, True, (0,)),
    ("Tab_F7_Jobs", ["Tab_F7_Jobs"], (879, 2, 144, 103), "TopBar", 10, True, (0,)),
    ("Tab_F8_Factions", ["Tab_F8_Factions"], (1024, 0, 149, 106), "TopBar", 10, True, (0,)),
    ("Pause", ["TopSpeed_Pause", "Speed_Pause"], (1186, 31, 121, 61), "TopBar", 11, True, (0,)),
    ("Speed1x", ["TopSpeed_1x_Selected", "Speed_1x_Selected"], (1316, 31, 112, 61), "TopBar", 11, True, (0,)),
    ("Speed2x", ["TopSpeed_2x", "Speed_2x"], (1434, 31, 109, 61), "TopBar", 11, True, (0,)),
    ("Speed4x", ["TopSpeed_4x", "Speed_4x"], (1551, 31, 109, 61), "TopBar", 11, True, (0,)),
]

BOTTOM_ELEMENTS = [
    ("CollapseArrow", ["Arrow_Left"], (11, 769, 39, 32), "BottomBar", 10, True, (90, -90, 180, 0)),
    ("NextArrow", ["Arrow_Right"], (62, 769, 45, 32), "BottomBar", 10, True, (0,)),
    ("SquadTab1", ["SquadTab_1_Selected"], (131, 766, 108, 34), "BottomBar", 10, True, (0,)),
    ("SquadTab2", ["SquadTab_2"], (249, 766, 105, 34), "BottomBar", 10, True, (0,)),
    ("SquadTab3", ["SquadTab_3"], (365, 766, 104, 34), "BottomBar", 10, True, (0,)),
    ("SquadTab4", ["SquadTab_4"], (479, 766, 104, 34), "BottomBar", 10, True, (0,)),
    ("AddSquad", ["SquadTab_Add"], (594, 767, 42, 32), "BottomBar", 10, True, (0,)),
    ("ActShield", ["Action_Shield"], (655, 767, 39, 32), "BottomBar", 10, True, (0,)),
    ("ActTarget", ["Action_Target"], (702, 767, 40, 32), "BottomBar", 10, True, (0,)),
    ("ActGroup", ["Action_Group"], (752, 767, 38, 32), "BottomBar", 10, True, (0,)),
    ("ActWarning", ["Action_Warning"], (802, 767, 40, 32), "BottomBar", 10, True, (0,)),
    ("ActGrid", ["Action_Grid"], (856, 767, 34, 32), "BottomBar", 10, True, (0,)),
    ("Clock", ["Clock_Plate"], (1413, 769, 245, 32), "BottomBar", 11, False, (0,)),
]

CARD_ELEMENTS = [
    ("Card0", ["Card_Filled_Survivor"], (11, 807, 168, 120), "Cards", 20, True, (0,)),
    ("Card1", ["Card_Empty"], (192, 807, 179, 120), "Cards", 20, True, (0,)),
    ("Card2", ["Card_Empty"], (380, 807, 172, 120), "Cards", 20, True, (0,)),
    ("Card3", ["Card_Empty"], (560, 807, 172, 120), "Cards", 20, True, (0,)),
    ("Card4", ["Card_Empty"], (740, 807, 172, 120), "Cards", 20, True, (0,)),
    ("Card5", ["Card_Empty_CrownRed", "Card_Empty_CrownGrey"], (921, 807, 165, 120), "Cards", 20, True, (0,)),
    ("Card6", ["Card_Empty_CrownRed", "Card_Empty_CrownGrey"], (1098, 807, 173, 120), "Cards", 20, True, (0,)),
    ("Card7", ["Card_Empty_CrownRed", "Card_Empty_CrownGrey"], (1281, 807, 175, 120), "Cards", 20, True, (0,)),
    ("Card8", ["Card_Empty_CrownRed", "Card_Empty_CrownGrey"], (1467, 807, 175, 120), "Cards", 20, True, (0,)),
]

ALL_ELEMENTS = TOP_ELEMENTS + BOTTOM_ELEMENTS + CARD_ELEMENTS


def load_rgba(name: str) -> Image.Image:
    return Image.open(NAMED / f"{name}.png").convert("RGBA")


def sample(rotated: Image.Image, w: int, h: int):
    """Return RGB float array and eroded binary alpha mask at an exact size."""
    resized = rotated.resize((w, h), Image.BILINEAR)
    arr = np.asarray(resized, dtype=np.float32) / 255.0
    rgb = np.ascontiguousarray(arr[:, :, :3])
    alpha = (arr[:, :, 3] > 0.06).astype(np.uint8)
    eroded = cv2.erode(alpha, np.ones((3, 3), np.uint8), iterations=1)
    if eroded.sum() > alpha.sum() * 0.30:
        alpha = eroded
    return rgb, alpha.astype(np.float32), resized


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
    denominator = np.sqrt(np.maximum(variance_i, 1e-9) * max(variance_t, 1e-9))
    return covariance / denominator


def size_values(seed: int, step: int):
    lo = max(4, int(np.ceil(seed * 0.85)))
    hi = max(lo, int(np.floor(seed * 1.15)))
    values = list(range(lo, hi + 1, step))
    if values[-1] != hi:
        values.append(hi)
    return values, lo, hi


def visible_to_spec(x: int, y: int, w: int, h: int, rot: int):
    """Convert visible post-rotation bounds to the schema's pre-rotation box."""
    if rot % 180 == 90:
        uw, uh = h, w
    else:
        uw, uh = w, h
    cx, cy = x + w / 2.0, y + h / 2.0
    sx = int(round(cx - uw / 2.0))
    sy = int(round(cy - uh / 2.0))
    return sx, sy, uw, uh


def search_sprite(prototype: np.ndarray, sprite: str, seed, rotations):
    source = load_rgba(sprite)
    sx, sy, sw, sh = seed
    step_w = 4 if sw >= 140 else (3 if sw >= 70 else 2)
    step_h = 4 if sh >= 140 else (3 if sh >= 70 else 2)
    w_values, w_lo, w_hi = size_values(sw, step_w)
    h_values, h_lo, h_hi = size_values(sh, step_h)
    best = None

    for rot in rotations:
        base = source.rotate(rot, expand=True, resample=Image.BILINEAR) if rot else source
        for w in w_values:
            for h in h_values:
                x0, y0 = max(0, sx - 10), max(0, sy - 10)
                x1, y1 = min(WIDTH, sx + 10 + w + 1), min(HEIGHT, sy + 10 + h + 1)
                if x1 - x0 < w or y1 - y0 < h:
                    continue
                rgb, mask, _ = sample(base, w, h)
                if mask.sum() < 32:
                    continue
                crop = np.ascontiguousarray(prototype[y0:y1, x0:x1])
                scores = np.nan_to_num(ncc_map(crop, rgb, mask), nan=-1.0, posinf=-1.0, neginf=-1.0)
                idx = int(np.nanargmax(scores))
                yy, xx = np.unravel_index(idx, scores.shape)
                score = float(scores[yy, xx])
                if best is None or score > best["score"]:
                    best = {"score": score, "x": x0 + xx, "y": y0 + yy,
                            "w": w, "h": h, "rot": rot, "sprite": sprite}

    if best is None:
        raise RuntimeError(f"no fit for {sprite}")

    # One-pixel refinement around the coarse winner.  Keep all sizes inside the
    # mandated seed +/-15% envelope.
    coarse = best.copy()
    for w in range(max(w_lo, coarse["w"] - step_w - 1), min(w_hi, coarse["w"] + step_w + 1) + 1):
        for h in range(max(h_lo, coarse["h"] - step_h - 1), min(h_hi, coarse["h"] + step_h + 1) + 1):
            rot = coarse["rot"]
            base = source.rotate(rot, expand=True, resample=Image.BILINEAR) if rot else source
            x0, y0 = max(0, coarse["x"] - 3), max(0, coarse["y"] - 3)
            x1 = min(WIDTH, coarse["x"] + 3 + w + 1)
            y1 = min(HEIGHT, coarse["y"] + 3 + h + 1)
            if x1 - x0 < w or y1 - y0 < h:
                continue
            rgb, mask, _ = sample(base, w, h)
            if mask.sum() < 32:
                continue
            crop = np.ascontiguousarray(prototype[y0:y1, x0:x1])
            scores = np.nan_to_num(ncc_map(crop, rgb, mask), nan=-1.0, posinf=-1.0, neginf=-1.0)
            idx = int(np.nanargmax(scores))
            yy, xx = np.unravel_index(idx, scores.shape)
            score = float(scores[yy, xx])
            if score > best["score"]:
                best = {"score": score, "x": x0 + xx, "y": y0 + yy,
                        "w": w, "h": h, "rot": rot, "sprite": sprite}
    return best


def search_element(prototype: np.ndarray, entry):
    name, sprites, seed, group, order, button, rotations = entry
    results = [search_sprite(prototype, sprite, seed, rotations) for sprite in sprites]
    best = max(results, key=lambda item: item["score"])
    x, y, w, h = best["x"], best["y"], best["w"], best["h"]
    bx, by, bw, bh = visible_to_spec(x, y, w, h, best["rot"])
    element = {
        "name": name,
        "sprite": best["sprite"],
        "x": int(bx),
        "y": int(by),
        "w": int(bw),
        "h": int(bh),
        "rot": int(best["rot"]),
        "order": int(order),
        "group": group,
        "button": bool(button),
        "color": "",
    }
    detail = dict(best)
    detail["visible"] = [int(x), int(y), int(w), int(h)]
    detail["alternatives"] = [(item["sprite"], round(float(item["score"]), 4)) for item in results]
    return element, detail


def draw_element(canvas: Image.Image, element: dict):
    if element["sprite"]:
        image = load_rgba(element["sprite"])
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
        return
    color = element.get("color") or "#000000"
    rgb = tuple(int(color[i:i + 2], 16) for i in (1, 3, 5))
    overlay = Image.new("RGBA", canvas.size, (0, 0, 0, 0))
    draw = ImageDraw.Draw(overlay)
    x, y, w, h = element["x"], element["y"], element["w"], element["h"]
    draw.rectangle((x, y, x + w - 1, y + h - 1), fill=rgb + (255,))
    canvas.alpha_composite(overlay)


def compose(elements):
    canvas = Image.new("RGBA", (WIDTH, HEIGHT), (0, 0, 0, 255))
    for element in sorted(elements, key=lambda item: item["order"]):
        draw_element(canvas, element)
    return canvas


def band_error(canvas: Image.Image, prototype: np.ndarray, rect) -> float:
    x, y, w, h = rect
    render = np.asarray(canvas.convert("RGB"), dtype=np.float32) / 255.0
    error = np.abs(render[y:y + h, x:x + w] - prototype[y:y + h, x:x + w]).mean() * 255.0
    return float(error)


def median_colour(prototype: np.ndarray, rect):
    x, y, w, h = rect
    block = prototype[y:y + h, x:x + w].reshape(-1, 3)
    median = np.median(block, axis=0) * 255.0
    return "#" + "".join(f"{int(round(float(v))):02X}" for v in median)


def jsonable(value):
    if isinstance(value, dict):
        return {key: jsonable(item) for key, item in value.items()}
    if isinstance(value, (list, tuple)):
        return [jsonable(item) for item in value]
    if isinstance(value, np.generic):
        return value.item()
    return value


def plate_element(name, candidate, rect, colour, order=2):
    x, y, w, h = rect
    if candidate == "solid":
        return {"name": name, "sprite": "", "x": x, "y": y, "w": w, "h": h,
                "rot": 0, "order": order, "group": "Backdrop", "button": False,
                "color": colour}
    return {"name": name, "sprite": candidate, "x": x, "y": y, "w": w, "h": h,
            "rot": 0, "order": order, "group": "Backdrop", "button": False, "color": ""}


def choose_plate(prototype, world_element, overlay, candidates, rect, band_rect, colour, label):
    scored = []
    for candidate in candidates:
        plate = plate_element(label, candidate, rect, colour)
        canvas = compose([world_element, plate] + overlay)
        error = band_error(canvas, prototype, band_rect)
        scored.append((error, candidate))
        print(f"  backplate {label:16s} {candidate:14s} MAE {error:7.3f}")
    scored.sort(key=lambda item: (item[0], item[1] != "solid"))
    winner = scored[0][1]
    print(f"  -> {label}: {winner} ({scored[0][0]:.3f})")
    return plate_element(label, winner, rect, colour), scored


def main() -> int:
    started = time.time()
    prototype_image = Image.open(PROTOTYPE).convert("RGB")
    prototype = np.asarray(prototype_image, dtype=np.float32) / 255.0

    # The first spec element is the 3D world, cropped exactly between the bands.
    world_element = {
        "name": "Backdrop_World",
        "sprite": "Backdrop_World",
        "x": 0,
        "y": TOP_BOTTOM,
        "w": WIDTH,
        "h": BOTTOM_TOP - TOP_BOTTOM,
        "rot": 0,
        "order": 0,
        "group": "Backdrop",
        "button": False,
        "color": "",
    }
    crop = prototype_image.crop((0, TOP_BOTTOM, WIDTH, BOTTOM_TOP))
    crop.save(WORLD)

    elements = [world_element]
    details = {}
    for entry in ALL_ELEMENTS:
        element, detail = search_element(prototype, entry)
        elements.append(element)
        details[element["name"]] = detail
        vis = detail["visible"]
        print(f"{element['name']:16s} {element['sprite']:24s} "
              f"spec {element['x']:4d},{element['y']:3d} {element['w']:3d}x{element['h']:3d} "
              f"rot {element['rot']:3d} ncc {detail['score']:.4f} vis {vis}")

    top_elements = [item for item in elements if item["group"] == "TopBar"]
    bottom_elements = [item for item in elements if item["group"] in ("BottomBar", "Cards")]

    top_colour = median_colour(prototype, TOP_RECT)
    bottom_colour = median_colour(prototype, BOTTOM_RECT)
    print(f"\nTop median {top_colour}  Bottom median {bottom_colour}")

    top_plate, top_scores = choose_plate(
        prototype, world_element, top_elements,
        ["TopBar_Full", "solid"], TOP_RECT, TOP_RECT, top_colour, "Backplate_Top")

    bottom_plate, bottom_scores = choose_plate(
        prototype, world_element, bottom_elements,
        ["Strip_Plate", "Strip_Thin", "Panel_Header", "Panel_Large", "solid"],
        BOTTOM_RECT, BOTTOM_RECT, bottom_colour, "Backplate_Bottom")

    # The decorative strip sits over the bottom plate, under the controls.  Only
    # named sprites are considered: this is the element that must carry the red
    # line, so a flat fill is not an acceptable reproduction.
    rescored = []
    base_bottom = [world_element, bottom_plate] + bottom_elements
    for candidate in ["Strip_Plate", "Strip_Thin", "Panel_Header", "Panel_Large"]:
        best = search_sprite(prototype, candidate, DECOR_RECT, (0,))
        x, y, w, h = (int(best["x"]), int(best["y"]), int(best["w"]), int(best["h"]))
        # Keep the decorative plate inside the bottom band.  The NCC search can
        # creep a pixel or two into the world crop, which costs more whole-frame
        # error than it saves inside this small plate.
        if y < BOTTOM_TOP:
            h -= BOTTOM_TOP - y
            y = BOTTOM_TOP
        box = (x, y, w, h)
        decor = plate_element("DecorativePlate", candidate, box, bottom_colour, order=4)
        canvas = compose(base_bottom + [decor])
        error = band_error(canvas, prototype, DECOR_RECT)
        rescored.append((error, candidate, box, float(best["score"])))
        print(f"  decorative      {candidate:14s} box {box} MAE {error:7.3f} NCC {best['score']:.4f}")
    rescored.sort(key=lambda item: item[0])
    winner = rescored[0]
    decor_plate = plate_element("DecorativePlate", winner[1], winner[2], bottom_colour, order=4)
    print(f"  -> DecorativePlate: {winner[1]} {winner[2]} ({winner[0]:.3f})")

    elements = [world_element, top_plate, bottom_plate, decor_plate] + \
               top_elements + bottom_elements
    elements = sorted(elements, key=lambda item: item["order"])

    with LAYOUT.open("w", encoding="utf-8") as handle:
        json.dump({"design": {"width": WIDTH, "height": HEIGHT}, "elements": elements},
                  handle, indent=2)
        handle.write("\n")

    # Persist the measurement detail separately; the Unity schema stays exact.
    report = {
        "topBand": [0, TOP_BOTTOM],
        "bottomBand": [BOTTOM_TOP, HEIGHT],
        "worldBand": [TOP_BOTTOM, BOTTOM_TOP],
        "topColour": top_colour,
        "bottomColour": bottom_colour,
        "topScores": [{"candidate": c, "mae": round(e, 4)} for e, c in top_scores],
        "bottomScores": [{"candidate": c, "mae": round(e, 4)} for e, c in bottom_scores],
        "decorScores": [{"candidate": c, "box": list(b), "mae": round(e, 4),
                         "ncc": round(n, 4)} for e, c, b, n in rescored],
        "elements": details,
    }
    with (ARTIFACTS / "refine_report.json").open("w", encoding="utf-8") as handle:
        json.dump(jsonable(report), handle, indent=2)
        handle.write("\n")

    print(f"\nlayout: {LAYOUT}")
    print(f"world : {WORLD}")
    print(f"elapsed {time.time() - started:.1f}s")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
