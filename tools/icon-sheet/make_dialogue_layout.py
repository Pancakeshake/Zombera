#!/usr/bin/env python3
"""Generate tools/icon-sheet/dialogue_layout.json (design frame 1672x940).

The NPC dialogue panel is centred above the card row and anchored B, so it
keeps its offset from the frame centre horizontally and its distance from the
bottom edge. Everything inside it shares that anchor, which is why the whole
panel moves as one block at any resolution.

Run: python tools/icon-sheet/make_dialogue_layout.py
"""

from __future__ import annotations

import json
from pathlib import Path

OUT = Path(__file__).resolve().parent / "dialogue_layout.json"

DESIGN_W, DESIGN_H = 1672, 940

# Panel geometry (design px). Bottom sits 83 px above the card row (y=803).
PANEL_X, PANEL_Y, PANEL_W, PANEL_H = 456, 300, 760, 420
PAD = 14
INNER_X = PANEL_X + PAD                 # 470
INNER_W = PANEL_W - 2 * PAD             # 732

HEADER = (INNER_X, 312, INNER_W, 86)
TEXT_LINE = (INNER_X, 406, INNER_W, 34)

# 2 columns x 4 rows of options.
COL_W = 348
COL_GAP = 20
ROW_H = 56
ROW_GAP = 8
GRID_Y = 452
GRID_PAD = 22
COL_X = (PANEL_X + GRID_PAD, PANEL_X + GRID_PAD + COL_W + COL_GAP)

ELEMENTS: list[dict] = []


def add(name, sprite, x, y, w, h, order, *, anchor="B", button=False, color="",
        text=None, font_size=None, align=None, bold=False, gap=None):
    element = {
        "name": name,
        "anchor": anchor,
        "sprite": sprite,
        "x": x,
        "y": y,
        "w": w,
        "h": h,
        "rot": 0,
        "order": order,
        "group": "Dialogue",
        "button": button,
        "color": color,
    }
    if text is not None:
        element["text"] = text
        element["fontSize"] = font_size or 18
        element["align"] = align or "left"
        element["bold"] = bold
    if gap:
        element["gap"] = gap
    ELEMENTS.append(element)
    return element


# --- panel + header -------------------------------------------------------
add("Panel", "Bar_Panel_Large", PANEL_X, PANEL_Y, PANEL_W, PANEL_H, 100)
add("Panel_Header", "Strip_Thin", *HEADER, 102)

add("Portrait", "Card_Portrait_Survivor", 486, 326, 58, 58, 103)
add("Portrait_Frame", "Card_S_Plain_A", 480, 320, 70, 70, 104, button=True)
add("Portrait_RoundMask_Gap", "", 552, 320, 42, 42, 105,
    gap="MISSING: round portrait mask")

add("Name", "", 604, 326, 270, 36, 106, text="Marla Voss", font_size=26,
    bold=True, color="#F2E9E4")

# --- mood / trust / fear mini-bars ---------------------------------------
BARS = (
    ("Mood", "Slider_BarS_Red", "#E2564E"),
    ("Trust", "Slider_BarS_Blue", "#6FA8E8"),
    ("Fear", "Slider_BarS_Yellow", "#E8C25A"),
)
for index, (label, bar, _colour) in enumerate(BARS):
    y = 316 + index * 22
    add(f"Bar_{label}_Label", "", 1000, y - 2, 58, 14, 106, text=label.upper(),
        font_size=12, color="#CFC4C6")
    add(f"Bar_{label}", bar, 1060, y, 136, 10, 105)

add("NpcLine", "", *TEXT_LINE, 110, text="You look like you could use a friend out here.",
    font_size=20, color="#E8E2DC")

# --- options --------------------------------------------------------------
# (label, icon sprite or None for a GAP, success chance, gap label)
OPTIONS = (
    ("Follow", "IconBtn_Group", "72%", "MISSING: follow icon"),
    ("Beg / Money", "Slider_Badge_Coin_A", "40%", None),
    ("Recruit", "IconBtn_Group", "55%", None),
    ("Charm", "Slider_Badge_Heart_A", "85%", None),
    ("Trade", None, "60%", "MISSING: trade icon"),
    ("Info", "IconBtn_Info", "90%", None),
    ("Threaten", None, "25%", "MISSING: threaten icon"),
    ("Rumours", None, "50%", "MISSING: rumours icon"),
)

ICON = 28
ICON_X = 44          # inside the plate's corner bevel
CHIP_W, CHIP_H = 48, 24
CHIP_X = COL_W - CHIP_W - 24

for index, (label, icon, chance, gap) in enumerate(OPTIONS):
    row, col = divmod(index, 2)
    x = COL_X[col]
    y = GRID_Y + row * (ROW_H + ROW_GAP)
    order = 120 + index * 6

    plate = "TopBtn_Plate_A_Selected" if index == 0 else "TopBtn_Plate_A"
    add(f"Opt{index + 1}_{label.split()[0]}_Plate", plate, x, y, COL_W, ROW_H,
        order, button=True)

    # Icon sits high enough that a gap label still lands inside the plate.
    icon_y = y + 6
    if icon:
        add(f"Opt{index + 1}_Icon", icon, x + ICON_X, icon_y, ICON, ICON, order + 2)
    if gap:
        # Stand-ins stay visible and are still marked as a gap.
        add(f"Opt{index + 1}_Icon_Gap", "", x + ICON_X, icon_y, ICON, ICON,
            order + 4, gap=gap)

    add(f"Opt{index + 1}_Label", "", x + 88, y + 12, 190, 34, order + 3,
        text=label, font_size=19, color="#F0E6E4")

    add(f"Opt{index + 1}_Chip", "Card_Chip", x + CHIP_X, y + 17, CHIP_W, CHIP_H,
        order + 2, button=True)
    add(f"Opt{index + 1}_Chance", "", x + CHIP_X, y + 17, CHIP_W, CHIP_H,
        order + 4, text=chance, font_size=14, align="center", bold=True,
        color="#FFFFFF")


def main() -> int:
    layout = {
        "design": {"width": DESIGN_W, "height": DESIGN_H},
        "description": "NPC dialogue panel, centred above the card row (anchor B).",
        "elements": ELEMENTS,
    }
    OUT.write_text(json.dumps(layout, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {OUT} ({len(ELEMENTS)} elements)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
