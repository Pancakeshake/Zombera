#!/usr/bin/env python3
"""Resolve an anchored design-frame layout to real pixels for a concrete screen.

The design frame is 1672x940 (hud_layout.json). A screen of WxH uses the
CanvasScaler match-height scale s = H / 940, so every element keeps its
designed pixel size at 16:9 and only the anchoring differs elsewhere.

Anchor vocabulary (schema extension consumed by the Unity builder):
  TL, TR, BL, BR  corner-pinned: offset from that corner of the design frame
  T, B            pinned to the top/bottom edge, horizontally keeps its offset
                  from the frame CENTRE
  TS, BS          top/bottom edge, STRETCHES horizontally: keeps left and right
                  margins (scaled)
  FILL            stretches all four edges: keeps the design insets as scaled
                  margins. Backdrop_World spans the frame horizontally, so its
                  insets are zero left/right (it covers the screen width) and
                  exactly the top/bottom bar heights vertically - zeroing those
                  would distort the world art and break 1672x940 parity.

Usage:
  python tools/icon-sheet/resolve_layout.py --width 1920 --height 1080
  python tools/icon-sheet/resolve_layout.py --layout dialogue_layout.json \
      --width 1920 --height 1080 --output artifacts/icon-sheet/resolved/dialogue_1920x1080.json
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
RESOLVED = ARTIFACTS / "resolved"
LAYOUT = TOOLS / "hud_layout.json"

ANCHORS = ("TL", "TR", "BL", "BR", "T", "B", "TS", "BS", "FILL")
DESIGN_HEIGHT = 940.0


def load_layout(path: Path) -> dict:
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def design_size(layout: dict) -> tuple[float, float]:
    design = layout.get("design") or {}
    return float(design.get("width", 1672)), float(design.get("height", 940))


def rounded_rect(element: dict, dw: float, dh: float, width: int, height: int, s: float):
    """Return the integer pixel rect (x, y, w, h) for one anchored element."""
    anchor = element.get("anchor")
    if anchor not in ANCHORS:
        raise SystemExit(
            f"element {element.get('name')!r} has no valid anchor (got {anchor!r}); "
            f"expected one of {', '.join(ANCHORS)}"
        )

    ox, oy = float(element["x"]), float(element["y"])
    ow, oh = float(element["w"]), float(element["h"])

    # Distance to the design frame's far edges, before scaling.
    right_margin = dw - ox - ow
    bottom_margin = dh - oy - oh
    centre_offset = (ox + ow / 2.0) - dw / 2.0

    w = max(1, int(round(ow * s)))
    h = max(1, int(round(oh * s)))

    if anchor == "FILL":
        left = int(round(ox * s))
        top = int(round(oy * s))
        return (left, top,
                max(1, width - left - int(round(right_margin * s))),
                max(1, height - top - int(round(bottom_margin * s))))

    # Horizontal placement.
    if anchor in ("TL", "BL", "TS", "BS"):
        x = int(round(ox * s))
        if anchor in ("TS", "BS"):
            # Stretch between the two scaled margins so both edges stay exact.
            left = int(round(ox * s))
            right = width - int(round(right_margin * s))
            x, w = left, max(1, right - left)
    elif anchor in ("TR", "BR"):
        x = width - int(round(right_margin * s)) - w
    else:  # T, B - keeps its offset from the frame centre
        x = int(round(width / 2.0 + (centre_offset - ow / 2.0) * s))

    # Vertical placement.
    if anchor in ("TL", "TR", "T", "TS"):
        y = int(round(oy * s))
    elif anchor in ("BL", "BR", "B", "BS"):
        y = height - int(round(bottom_margin * s)) - h
    else:  # pragma: no cover - every anchor is handled above
        y = int(round(oy * s))

    return x, y, w, h


def resolve(layout: dict, width: int, height: int) -> dict:
    dw, dh = design_size(layout)
    s = height / dh
    elements = []
    for element in layout["elements"]:
        x, y, w, h = rounded_rect(element, dw, dh, width, height, s)
        piece = element.get("sprite") or element.get("text") or ""
        resolved = {
            "name": element["name"],
            "piece": piece,
            "x": x,
            "y": y,
            "w": w,
            "h": h,
            "rot": float(element.get("rot") or 0),
            "anchor": element["anchor"],
            "order": int(element.get("order") or 0),
            "group": element.get("group") or "",
        }
        for key in ("sprite", "text", "color", "fontSize", "align", "bold",
                    "button", "gap"):
            if key in element and element[key] not in (None, ""):
                resolved[key] = element[key]
        if "sprite" not in resolved:
            resolved["sprite"] = ""
        elements.append(resolved)
    return {
        "screen": {"w": width, "h": height},
        "scale": round(s, 6),
        "design": {"w": int(dw), "h": int(dh)},
        "elements": elements,
    }


def default_output(layout_path: Path, width: int, height: int) -> Path:
    stem = layout_path.stem
    # hud_layout.json -> layout_<W>x<H>.json; dialogue_layout.json -> dialogue_<W>x<H>.json
    prefix = "layout" if stem == "hud_layout" else (
        stem[: -len("_layout")] if stem.endswith("_layout") else stem)
    return RESOLVED / f"{prefix}_{width}x{height}.json"


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--layout", type=Path, default=LAYOUT)
    parser.add_argument("--width", type=int, required=True)
    parser.add_argument("--height", type=int, required=True)
    parser.add_argument("--output", type=Path, default=None)
    args = parser.parse_args()

    layout_path = args.layout if args.layout.is_absolute() else (Path.cwd() / args.layout)
    layout = load_layout(layout_path)
    data = resolve(layout, args.width, args.height)
    output = args.output or default_output(layout_path, args.width, args.height)
    if not output.is_absolute():
        output = Path.cwd() / output
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    print(f"resolved: {output}")
    print(f"screen {args.width}x{args.height}  scale {data['scale']}  "
          f"elements {len(data['elements'])}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
