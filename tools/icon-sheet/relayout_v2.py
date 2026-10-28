#!/usr/bin/env python3
"""Rebuild hud_layout.json for the new art, with a measured choice per element.

Flow
  1. Back up hud_layout.json -> hud_layout.v1.json (never overwritten).
  2. Render that v1 layout through compose.py -> artifacts/icon-sheet/offline_v1_render.png.
  3. Refine every element from its v1 rect with the same masked-NCC local search
     used by refine_layout.py, but with the mandated +-8 px / +-12% envelope.
  4. Pick one sprite family per row (tabs, speed, bottom actions) by the per-element
     masked MAE, build the cards as fill + interior-detail + hollow frame, then pick
     the backplates by band MAE.
  5. Write tools/icon-sheet/hud_layout.json and a choice report.

Run with the *system* Python: numpy/OpenCV come from tools/icon-sheet/.venv via the
same sys.path insertion used by place_prototype.py.
"""

from __future__ import annotations

import json
import subprocess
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
BACKUP = TOOLS / "hud_layout.v1.json"
V1_RENDER = ARTIFACTS / "offline_v1_render.png"
REPORT = ARTIFACTS / "v2_choices.json"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

import cv2
import numpy as np
from PIL import Image, ImageDraw

WIDTH, HEIGHT = 1672, 940
TOP_BOTTOM = 105
BOTTOM_TOP = 757
CARD_FILL = "#262831"
POS = 8
PCT = 0.12

TAB_GROUP = [
    ("Tab_F1_Squad", "TopBtn_Tab_F1_Squad"),
    ("Tab_F2_Inventory", "TopBtn_Tab_F2_Inventory"),
    ("Tab_F3_Crafting", "TopBtn_Tab_F3_Crafting"),
    ("Tab_F4_Map", "TopBtn_Tab_F4_Map"),
    ("Tab_F5_Missions", "TopBtn_Tab_F5_Missions"),
    ("Tab_F6_Formations", "TopBtn_Tab_F6_Formations"),
    ("Tab_F7_Jobs", "TopBtn_Tab_F7_Jobs"),
    ("Tab_F8_Factions", "TopBtn_Tab_F8_Factions"),
]
SPEED_GROUP = [
    ("Pause", "TopBtn_Speed_Pause"),
    ("Speed1x", "TopBtn_Speed_1x_Selected"),
    ("Speed2x", "TopBtn_Speed_2x"),
    ("Speed4x", "TopBtn_Speed_4x"),
]
ACTION_GROUP = [
    ("ActShield", "IconBtn_Shield"),
    ("ActTarget", "IconBtn_Target"),
    ("ActGroup", "IconBtn_Group"),
    ("ActWarning", "IconBtn_Warning"),
    ("ActGrid", "IconBtn_Grid"),
]
ADD_GROUP = [("AddSquad", "IconBtn_Add_Red")]

CARD_FRAMES = {
    0: ["Card_L_CrownRed_Glow", "Card_L_CrownRed"],
    1: ["Card_L_Plain_A", "Card_L_Plain_B", "Card_L_Plain_C"],
    2: ["Card_L_Plain_A", "Card_L_Plain_B", "Card_L_Plain_C"],
    3: ["Card_L_Plain_A", "Card_L_Plain_B", "Card_L_Plain_C"],
    4: ["Card_L_Plain_A", "Card_L_Plain_B", "Card_L_Plain_C"],
    5: ["Card_L_CrownRed"],
    6: ["Card_L_CrownRed"],
    7: ["Card_L_CrownRed"],
    8: ["Card_L_CrownRed"],
}
TOP_PLATES = ["Bar_TopFrame", "Bar_LongDivided", "Bar_FrameLong_A", "solid"]
BOTTOM_PLATES = ["Bar_BottomLong", "Bar_FrameLong_A", "Bar_LongDivided", "solid"]
DECOR_PLATES = ["Strip_Plate", "Bar_DiagonalRed", "Bar_MeshStrip", "Bar_LongDivided"]

CACHE: dict[str, Image.Image] = {}
HOLLOW: dict[str, tuple[int, int, int, int]] = {}


def load_json(path: Path):
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def load_rgba(name: str) -> Image.Image:
    if name not in CACHE:
        for base in (NAMED_ALL, NAMED):
            path = base / f"{name}.png"
            if path.exists():
                CACHE[name] = Image.open(path).convert("RGBA")
                break
        else:
            raise FileNotFoundError(name)
    return CACHE[name]


def make_element(name, sprite, x, y, w, h, rot, order, group, button, color=""):
    return {"name": name, "sprite": sprite, "x": int(x), "y": int(y), "w": int(w),
            "h": int(h), "rot": int(rot), "order": int(order), "group": group,
            "button": bool(button), "color": color}


def spec_to_visible(element):
    x, y, w, h, rot = element["x"], element["y"], element["w"], element["h"], element["rot"]
    if rot % 180 == 90:
        uw, uh = h, w
    else:
        uw, uh = w, h
    cx, cy = x + w / 2.0, y + h / 2.0
    return int(round(cx - uw / 2.0)), int(round(cy - uh / 2.0)), uw, uh


def visible_to_spec(x, y, w, h, rot):
    if rot % 180 == 90:
        uw, uh = h, w
    else:
        uw, uh = w, h
    cx, cy = x + w / 2.0, y + h / 2.0
    return int(round(cx - uw / 2.0)), int(round(cy - uh / 2.0)), uw, uh


def sample(rotated: Image.Image, w: int, h: int):
    resized = rotated.resize((w, h), Image.BILINEAR)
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


def size_values(seed: int, step: int):
    lo = max(4, int(np.ceil(seed * (1.0 - PCT))))
    hi = max(lo, int(np.floor(seed * (1.0 + PCT))))
    values = list(range(lo, hi + 1, step))
    if values[-1] != hi:
        values.append(hi)
    return values, lo, hi


def search_sprite(prototype: np.ndarray, sprite: str, seed, rot: int):
    source = load_rgba(sprite)
    sx, sy, sw, sh = seed
    step_w = 4 if sw >= 140 else (3 if sw >= 70 else 2)
    step_h = 4 if sh >= 140 else (3 if sh >= 70 else 2)
    w_values, w_lo, w_hi = size_values(sw, step_w)
    h_values, h_lo, h_hi = size_values(sh, step_h)
    base = source.rotate(rot, expand=True, resample=Image.BILINEAR) if rot else source
    best = None

    def consider(w, h, px, py, radius, score):
        nonlocal best
        if score is None:
            x0, y0 = max(0, px - radius), max(0, py - radius)
            x1 = min(WIDTH, px + radius + w + 1)
            y1 = min(HEIGHT, py + radius + h + 1)
            if x1 - x0 < w or y1 - y0 < h:
                return
            rgb, mask = sample(base, w, h)
            if mask.sum() < 32:
                return
            crop = np.ascontiguousarray(prototype[y0:y1, x0:x1])
            scores = np.nan_to_num(ncc_map(crop, rgb, mask), nan=-1.0,
                                   posinf=-1.0, neginf=-1.0)
            idx = int(np.nanargmax(scores))
            yy, xx = np.unravel_index(idx, scores.shape)
            score = float(scores[yy, xx])
            score_x, score_y = x0 + int(xx), y0 + int(yy)
        else:
            score_x, score_y = px, py
        if best is None or score > best["score"]:
            best = {"score": score, "x": score_x, "y": score_y,
                    "w": w, "h": h, "rot": rot, "sprite": sprite}

    for w in w_values:
        for h in h_values:
            consider(w, h, sx, sy, POS, None)
    if best is None:
        raise RuntimeError(f"no fit for {sprite}")

    coarse = best.copy()
    for w in range(max(w_lo, coarse["w"] - step_w - 1),
                   min(w_hi, coarse["w"] + step_w + 1) + 1):
        for h in range(max(h_lo, coarse["h"] - step_h - 1),
                       min(h_hi, coarse["h"] + step_h + 1) + 1):
            consider(w, h, coarse["x"], coarse["y"], 3, None)
    return best


def refine(prototype, element, sprite):
    best = search_sprite(prototype, sprite, spec_to_visible(element), element["rot"])
    x, y, w, h = visible_to_spec(best["x"], best["y"], best["w"], best["h"], best["rot"])
    refined = dict(element)
    refined.update(sprite=sprite, x=x, y=y, w=w, h=h, rot=int(best["rot"]))
    return refined, best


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
    colour = element.get("color") or "#000000"
    rgb = tuple(int(colour[i:i + 2], 16) for i in (1, 3, 5))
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


def element_mask(element, size):
    width, height = size
    if not element["sprite"]:
        mask = np.zeros((height, width), dtype=np.uint8)
        x, y, w, h = element["x"], element["y"], element["w"], element["h"]
        x0, y0 = max(0, x), max(0, y)
        x1, y1 = min(width, x + w), min(height, y + h)
        if x1 > x0 and y1 > y0:
            mask[y0:y1, x0:x1] = 255
        return mask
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
    cw = min(image.width - sx0, width - dx0)
    ch = min(image.height - sy0, height - dy0)
    full = Image.new("L", (width, height), 0)
    if cw > 0 and ch > 0:
        alpha = image.getchannel("A").crop((sx0, sy0, sx0 + cw, sy0 + ch))
        full.paste(alpha, (dx0, dy0))
    return np.asarray(full, dtype=np.uint8)


def masked_mae(render: np.ndarray, prototype: np.ndarray, mask: np.ndarray):
    selected = mask > 15
    if not selected.any():
        return 0.0
    return float(np.abs(render[selected] - prototype[selected]).mean() * 255.0)


def measure(elements, names, prototype):
    render = np.asarray(compose(elements).convert("RGB"), dtype=np.float32) / 255.0
    by_name = {element["name"]: element for element in elements}
    return {name: masked_mae(render, prototype, element_mask(by_name[name], (WIDTH, HEIGHT)))
            for name in names}


def band_mae(render, prototype, y0, y1):
    return float(np.abs(render[y0:y1] - prototype[y0:y1]).mean() * 255.0)


def rect_mae(render, prototype, rect):
    x, y, w, h = rect
    x0, y0 = max(0, x), max(0, y)
    x1, y1 = min(WIDTH, x + w), min(HEIGHT, y + h)
    return float(np.abs(render[y0:y1, x0:x1] - prototype[y0:y1, x0:x1]).mean() * 255.0)


def hollow_bbox(sprite: str):
    if sprite in HOLLOW:
        return HOLLOW[sprite]
    image = load_rgba(sprite)
    alpha = np.asarray(image)[:, :, 3]
    mask = (alpha < 16).astype(np.uint8)
    count, _labels, stats, _centroids = cv2.connectedComponentsWithStats(mask, 8)
    height, width = alpha.shape
    best = None
    for i in range(1, count):
        x, y, w, h, area = stats[i]
        if x == 0 or y == 0 or x + w == width or y + h == height:
            continue
        if best is None or area > best[4]:
            best = (int(x), int(y), int(w), int(h), int(area))
    if best is None:
        best = (int(width * 0.08), int(height * 0.08),
                int(width * 0.84), int(height * 0.84), 0)
    HOLLOW[sprite] = best[:4]
    return HOLLOW[sprite]


def inner_rect(element, sprite):
    image = load_rgba(sprite)
    hx, hy, hw, hh = hollow_bbox(sprite)
    x = int(round(element["x"] + hx / image.width * element["w"]))
    y = int(round(element["y"] + hy / image.height * element["h"]))
    w = max(1, int(round(hw / image.width * element["w"])))
    h = max(1, int(round(hh / image.height * element["h"])))
    return x, y, w, h


def main() -> int:
    started = time.time()
    if not BACKUP.exists():
        BACKUP.write_bytes(LAYOUT.read_bytes())
        print(f"backup  : {BACKUP}")
    else:
        print(f"backup  : {BACKUP} (kept)")

    # The v1 render is produced by compose.py itself, so it is the real v1 output.
    subprocess.run([sys.executable, str(TOOLS / "compose.py"),
                    "--layout", str(BACKUP), "--output", str(V1_RENDER)],
                   check=True)

    prototype = np.asarray(Image.open(PROTOTYPE).convert("RGB"), dtype=np.float32) / 255.0
    v1 = load_json(BACKUP)
    v1_elements = v1["elements"]
    by_name = {element["name"]: element for element in v1_elements}
    world = by_name["Backdrop_World"]

    # --- local search for every ordinary element --------------------------------
    refined = {}
    for element in v1_elements:
        name = element["name"]
        if name == "Backdrop_World" or name.startswith("Card") or name in (
                "Backplate_Top", "Backplate_Bottom", "DecorativePlate"):
            continue
        refined[name] = {"v1": refine(prototype, element, element["sprite"])[0]}

    for group in (TAB_GROUP, SPEED_GROUP, ACTION_GROUP, ADD_GROUP):
        for name, new_sprite in group:
            element = by_name[name]
            refined[name]["new"] = refine(prototype, element, new_sprite)[0]

    decor_refined = {}
    for sprite in DECOR_PLATES:
        decor_refined[sprite] = refine(prototype, by_name["DecorativePlate"], sprite)[0]

    # Base v1 cards (option C) - refined exactly like every other element.
    cards_v1 = {f"Card{i}": refine(prototype, by_name[f"Card{i}"],
                                   by_name[f"Card{i}"]["sprite"])[0] for i in range(9)}

    chosen = {name: candidates["v1"] for name, candidates in refined.items()}
    chosen["DecorativePlate"] = decor_refined["Strip_Plate"]

    def layout_for(overrides):
        elements = []
        for element in v1_elements:
            name = element["name"]
            if name == "Backdrop_World":
                elements.append(element)
            elif name in ("Backplate_Top", "Backplate_Bottom"):
                elements.append(element)
            elif name == "DecorativePlate":
                elements.append(chosen["DecorativePlate"])
            elif name.startswith("Card"):
                elements.append(cards_v1[name])
            elif name in overrides:
                elements.append(overrides[name])
            else:
                elements.append(chosen[name])
        return elements

    choices = {"backup": str(BACKUP), "v1Render": str(V1_RENDER)}

    # --- one family per row, chosen by mean per-element masked MAE --------------
    for label, group in (("tabs", TAB_GROUP), ("speed", SPEED_GROUP),
                         ("actions", ACTION_GROUP), ("add", ADD_GROUP)):
        names = [name for name, _sprite in group]
        scores = {}
        per_element = {}
        for family in ("new", "v1"):
            overrides = {name: refined[name][family] for name in names}
            measured = measure(layout_for(overrides), names, prototype)
            scores[family] = float(np.mean(list(measured.values())))
            per_element[family] = measured
        winner = min(scores, key=scores.get)
        for name in names:
            chosen[name] = refined[name][winner]
        choices[label] = {"chosen": winner, "meanMae": scores, "perElement": per_element}
        print(f"{label:8s} -> {winner:3s}  new {scores['new']:.3f}  v1 {scores['v1']:.3f}")

    # --- cards: fill + interior detail + new hollow frame vs v1 -----------------
    base_elements = [world, by_name["Backplate_Bottom"]] + \
                    [chosen[name] for name in chosen if not name.startswith("Card")]
    base = np.asarray(compose(base_elements).convert("RGB"), dtype=np.float32) / 255.0

    card_results = {}
    for i in range(9):
        card_name = f"Card{i}"
        detail_sprite = "CardInterior_Survivor" if i == 0 else "CardInterior_Empty"
        per_frame = {}
        for frame_sprite in CARD_FRAMES[i]:
            frame_el, _fit = refine(prototype, by_name[card_name], frame_sprite)
            ix, iy, iw, ih = inner_rect(frame_el, frame_sprite)
            fill = make_element(f"{card_name}_Fill", "", ix, iy, iw, ih, 0, 20,
                                "Cards", True, CARD_FILL)
            detail = make_element(f"{card_name}_Detail", detail_sprite,
                                  ix, iy, iw, ih, 0, 21, "Cards", True)
            frame_rect = (frame_el["x"], frame_el["y"], frame_el["w"], frame_el["h"])
            canvas = Image.fromarray((base * 255).astype(np.uint8), "RGB").convert("RGBA")
            draw_element(canvas, fill)
            draw_element(canvas, detail)
            draw_element(canvas, frame_el)
            arr = np.asarray(canvas.convert("RGB"), dtype=np.float32) / 255.0
            err_a = rect_mae(arr, prototype, frame_rect)
            canvas = Image.fromarray((base * 255).astype(np.uint8), "RGB").convert("RGBA")
            draw_element(canvas, fill)
            draw_element(canvas, frame_el)
            arr = np.asarray(canvas.convert("RGB"), dtype=np.float32) / 255.0
            err_b = rect_mae(arr, prototype, frame_rect)
            per_frame[frame_sprite] = {"frame": frame_el, "fill": fill, "detail": detail,
                                       "A": err_a, "B": err_b, "rect": list(frame_rect)}
        best_a = min(per_frame, key=lambda key: per_frame[key]["A"])
        best_b = min(per_frame, key=lambda key: per_frame[key]["B"])
        err_c = rect_mae(base, prototype, (cards_v1[card_name]["x"], cards_v1[card_name]["y"],
                                          cards_v1[card_name]["w"], cards_v1[card_name]["h"]))
        card_results[card_name] = {
            "bestFrameA": best_a, "bestFrameB": best_b,
            "A": per_frame[best_a]["A"], "B": per_frame[best_b]["B"], "C": err_c,
            "frames": {key: per_frame[key]["A"] for key in per_frame},
            "frameRects": {key: per_frame[key]["rect"] for key in per_frame},
            "frameElements": {key: per_frame[key]["frame"] for key in per_frame},
        }
        print(f"{card_name}: A-frame {best_a:18s} A {per_frame[best_a]['A']:7.3f}  "
              f"B-frame {best_b:18s} B {per_frame[best_b]['B']:7.3f} C {err_c:7.3f}")

    totals = {option: float(np.mean([card_results[f"Card{i}"][option] for i in range(9)]))
              for option in ("A", "B", "C")}
    card_option = min(totals, key=totals.get)
    choices["cards"] = {"chosen": card_option, "meanMae": totals,
                        "perCard": card_results,
                        "frames": {f"Card{i}": card_results[f"Card{i}"]["bestFrameA"
                                                           if card_option == "A" else
                                                           "bestFrameB"]
                                   for i in range(9)}}
    print(f"cards   -> {card_option}  A {totals['A']:.3f}  B {totals['B']:.3f} "
          f"C {totals['C']:.3f}")

    card_elements = []
    for i in range(9):
        card_name = f"Card{i}"
        record = card_results[card_name]
        if card_option == "C":
            card_elements.append(cards_v1[card_name])
            continue
        if card_option == "A":
            frame_sprite = record["bestFrameA"]
            frame_el = dict(record["frameElements"][frame_sprite])
        else:
            frame_sprite = record["bestFrameB"]
            frame_el = dict(record["frameElements"][frame_sprite])
        ix, iy, iw, ih = inner_rect(frame_el, frame_sprite)
        detail_sprite = "CardInterior_Survivor" if i == 0 else "CardInterior_Empty"
        fill = make_element(f"{card_name}_Fill", "", ix, iy, iw, ih, 0, 20,
                            "Cards", True, CARD_FILL)
        detail = make_element(f"{card_name}_Detail", detail_sprite, ix, iy, iw, ih,
                              0, 21, "Cards", True)
        frame_el.update(name=f"{card_name}_Frame", order=22)
        card_elements.append(fill)
        if card_option == "A":
            card_elements.append(detail)
        card_elements.append(frame_el)

    # --- backplates -------------------------------------------------------------
    prepared = [world] + list(chosen.values()) + card_elements
    prepared = [element for element in prepared if element["name"] != "DecorativePlate"]

    top_scores = {}
    top_elements = {}
    for candidate in TOP_PLATES:
        if candidate == "solid":
            plate = make_element("Backplate_Top", "", 0, 0, WIDTH, TOP_BOTTOM, 0, 2,
                                 "Backdrop", False, "#1B1110")
        else:
            plate = make_element("Backplate_Top", candidate, 0, 0, WIDTH, TOP_BOTTOM, 0, 2,
                                 "Backdrop", False)
        arr = np.asarray(compose([plate] + prepared).convert("RGB"), dtype=np.float32) / 255.0
        top_scores[candidate] = band_mae(arr, prototype, 0, TOP_BOTTOM)
        top_elements[candidate] = plate
        print(f"top     {candidate:16s} MAE {top_scores[candidate]:7.3f}")
    top_winner = min(top_scores, key=top_scores.get)
    print(f"top     -> {top_winner} ({top_scores[top_winner]:.3f})")

    bottom_scores = {}
    bottom_elements = {}
    for candidate in BOTTOM_PLATES:
        card_area = make_element("Backplate_Bottom", "", 0, BOTTOM_TOP, WIDTH,
                                 HEIGHT - BOTTOM_TOP, 0, 2, "Backdrop", False, "#1F1617")
        extras = []
        if candidate == "solid":
            plate = make_element("Backplate_Bottom", "", 0, BOTTOM_TOP, WIDTH,
                                 HEIGHT - BOTTOM_TOP, 0, 2, "Backdrop", False, "#1F1617")
        else:
            card_area = make_element("Backplate_Bottom", "", 0, 805, WIDTH, HEIGHT - 805,
                                     0, 2, "Backdrop", False, "#1F1617")
            plate = make_element("Backplate_BottomBar", candidate, 0, BOTTOM_TOP, WIDTH,
                                 48, 0, 3, "Backdrop", False)
            extras = [plate]
        arr = np.asarray(compose([card_area] + extras + prepared).convert("RGB"),
                         dtype=np.float32) / 255.0
        bottom_scores[candidate] = band_mae(arr, prototype, BOTTOM_TOP, HEIGHT)
        bottom_elements[candidate] = (card_area, extras)
        print(f"bottom  {candidate:16s} MAE {bottom_scores[candidate]:7.3f}")
    bottom_winner = min(bottom_scores, key=bottom_scores.get)
    print(f"bottom  -> {bottom_winner} ({bottom_scores[bottom_winner]:.3f})")

    # Decorative plate is scored over its own band, with the bottom plate settled.
    bottom_card_area, bottom_extras = bottom_elements[bottom_winner]
    decor_final = {}
    decor_scores = {}
    for candidate in DECOR_PLATES:
        decor = dict(decor_refined[candidate])
        decor["order"] = 4
        # Keep the plate inside the bottom band, exactly as refine_layout.py does.
        if decor["y"] < BOTTOM_TOP:
            decor["h"] -= BOTTOM_TOP - decor["y"]
            decor["y"] = BOTTOM_TOP
        decor_final[candidate] = decor
        elements = [bottom_card_area] + bottom_extras + prepared + [decor]
        arr = np.asarray(compose(elements).convert("RGB"), dtype=np.float32) / 255.0
        decor_scores[candidate] = rect_mae(arr, prototype, (893, 757, 520, 48))
        print(f"decor   {candidate:16s} MAE {decor_scores[candidate]:7.3f}")
    decor_winner = min(decor_scores, key=decor_scores.get)
    print(f"decor   -> {decor_winner} ({decor_scores[decor_winner]:.3f})")

    # --- final layout -----------------------------------------------------------
    controls = [chosen[name] for name in
                [element["name"] for element in v1_elements]
                if name in chosen and name != "DecorativePlate"]
    final = [world, top_elements[top_winner], bottom_card_area] + bottom_extras + \
            [decor_final[decor_winner]] + controls + card_elements
    final = [element for element in final if element is not None]
    final.sort(key=lambda item: item["order"])

    with LAYOUT.open("w", encoding="utf-8") as handle:
        json.dump({"design": {"width": WIDTH, "height": HEIGHT}, "elements": final},
                  handle, indent=2)
        handle.write("\n")

    choices.update({
        "top": {"chosen": top_winner, "scores": top_scores},
        "bottom": {"chosen": bottom_winner, "scores": bottom_scores},
        "decor": {"chosen": decor_winner, "scores": decor_scores},
        "elements": {element["name"]: element for element in final},
    })
    with REPORT.open("w", encoding="utf-8") as handle:
        json.dump(choices, handle, indent=2)
        handle.write("\n")

    print(f"\nlayout : {LAYOUT}")
    print(f"report : {REPORT}")
    print(f"elapsed: {time.time() - started:.1f}s")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
