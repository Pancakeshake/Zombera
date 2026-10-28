#!/usr/bin/env python3
"""Name every sprite in every sheet of tools/icon-sheet/sheets.json.

For each sheet this writes one PNG per sliced tile (plus its sub-rect cuts) to
artifacts/icon-sheet/named_all, using the sheet's prefix, then Backdrop_World.
It also writes artifacts/icon-sheet/sheets/<stem>/contact_named.png: the source
sheet over a checker, every rect outlined and labelled with the FINAL sprite
name.  Any duplicate final name aborts the run.

Run with the *system* Python.  Pillow/numpy come from tools/icon-sheet/.venv via
the same sys.path insertion used by place_prototype.py.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path(__file__).resolve().parent
ARTIFACTS = ROOT / "artifacts" / "icon-sheet"
NAMED = ARTIFACTS / "named"
NAMED_ALL = ARTIFACTS / "named_all"
SHEET_MANIFEST = TOOLS / "sheets.json"
VENV_SITE = TOOLS / ".venv" / "Lib" / "site-packages"
if VENV_SITE.exists():
    sys.path.insert(0, str(VENV_SITE))

from PIL import Image, ImageDraw, ImageFont


def load_json(path: Path):
    with path.open("r", encoding="utf-8") as handle:
        return json.load(handle)


def rect_tuple(entry: dict) -> tuple[int, int, int, int]:
    return (int(entry["xTop"]), int(entry["yTop"]), int(entry["w"]), int(entry["h"]))


def label_font() -> ImageFont.ImageFont:
    for name in ("consola.ttf", "arial.ttf", "segoeui.ttf"):
        try:
            return ImageFont.truetype(str(Path("C:/Windows/Fonts") / name), 9)
        except OSError:
            pass
    return ImageFont.load_default()


def text_box(draw: ImageDraw.ImageDraw, xy, text: str, font) -> tuple[int, int, int, int]:
    left, top, right, bottom = draw.textbbox(xy, text, font=font)
    return (left, top, right, bottom)


def overlap_area(a, b) -> int:
    x0, y0 = max(a[0], b[0]), max(a[1], b[1])
    x1, y1 = min(a[2], b[2]), min(a[3], b[3])
    return max(0, x1 - x0) * max(0, y1 - y0)


def place_labels(draw: ImageDraw.ImageDraw, entries, font, image_size):
    """Greedy collision-aware placement, copied from name_tiles.py."""
    placed: list[tuple[int, int, int, int]] = []
    labels = []
    for name, (x, y, w, h), _kind in entries:
        tw, th = draw.textbbox((0, 0), name, font=font)[2:]
        pad = 2
        bw, bh = tw + pad * 2, th + pad * 2
        candidates = []
        if w >= bw + 4 and h >= bh + 4:
            candidates.append((x + 2, y + 2))
        for dy in (0, -bh - 2, bh + 2, -bh - 10, bh + 10):
            candidates.append((x, y - bh - 2 + dy))
            candidates.append((x + w + 3, y + dy))
            candidates.append((x - bw - 3, y + dy))
            candidates.append((x, y + h + 2 + dy))
        candidates.append((4, max(4, y - bh - 3)))
        candidates.append((image_size[0] - bw - 4, max(4, y - bh - 3)))

        best = None
        best_key = None
        for cx, cy in candidates:
            cx = max(2, min(image_size[0] - bw - 2, cx))
            cy = max(2, min(image_size[1] - bh - 2, cy))
            box = (cx, cy, cx + bw, cy + bh)
            outside = cx + bw <= x or cx >= x + w or cy + bh <= y or cy >= y + h
            rect_overlap = 0 if outside else overlap_area(box, (x, y, x + w, y + h))
            label_overlap = sum(overlap_area(box, other) for other in placed)
            key = (label_overlap * 1000 + rect_overlap, abs(cy - y) + abs(cx - x))
            if best_key is None or key < best_key:
                best_key = key
                best = (cx, cy, box)
        cx, cy, box = best
        placed.append(box)
        labels.append((name, (x, y, w, h), cx, cy, tw, th))
    return labels


def make_contact(sheet: Image.Image, entries) -> Image.Image:
    contact = Image.new("RGBA", sheet.size, (28, 28, 30, 255))
    checker = ImageDraw.Draw(contact)
    for yy in range(0, sheet.height, 16):
        for xx in range(0, sheet.width, 16):
            if ((xx // 16) + (yy // 16)) & 1:
                checker.rectangle((xx, yy, xx + 15, yy + 15), fill=(38, 38, 41, 255))
    contact.alpha_composite(sheet)

    draw = ImageDraw.Draw(contact)
    font = label_font()
    for _name, (x, y, w, h), kind in entries:
        colour = (255, 168, 0, 255) if kind == "subrect" else (0, 255, 255, 255)
        draw.rectangle((x, y, x + w - 1, y + h - 1), outline=colour, width=1)

    for name, (x, y, w, h), lx, ly, tw, th in place_labels(draw, entries, font, contact.size):
        draw.rectangle((lx - 1, ly - 1, lx + tw + 1, ly + th + 1), fill=(0, 0, 0, 205))
        draw.text((lx, ly), name, font=font, fill=(255, 255, 255, 255))
    return contact.convert("RGB")


def sprite_entries(sheet: dict):
    """Return (sprite_name, crop_rect, kind) for every sprite on one sheet."""
    stem = sheet["stem"]
    prefix = sheet.get("prefix", "")
    rects = {int(item["index"]): rect_tuple(item)
             for item in load_json(ARTIFACTS / "sheets" / stem / "rects.json")}

    names: dict[str, str] = {}
    if sheet.get("namesFile"):
        names.update(load_json(ROOT / sheet["namesFile"]).get("tiles", {}))
    names.update(sheet.get("names") or {})

    entries = []
    for index, rect in sorted(rects.items()):
        named = names.get(str(index))
        sprite = f"{prefix}{named}" if named else f"{prefix}{stem}_{index:03d}"
        entries.append((sprite, rect, "tile", index))

    if sheet.get("subrectsFile"):
        subrects = load_json(ROOT / sheet["subrectsFile"])
        for name, rect in subrects.items():
            entries.append((prefix + name, tuple(int(v) for v in rect), "subrect", None))
    return entries


def main() -> int:
    manifest = load_json(SHEET_MANIFEST)
    NAMED_ALL.mkdir(parents=True, exist_ok=True)
    for stale in NAMED_ALL.glob("*.png"):
        stale.unlink()

    seen: dict[str, str] = {}
    total = 0
    per_sheet: list[tuple[str, int, int, int]] = []

    for sheet in manifest["sheets"]:
        stem = sheet["stem"]
        source = Image.open(ROOT / sheet["path"]).convert("RGBA")
        entries = sprite_entries(sheet)
        tiles_dir = ARTIFACTS / "sheets" / stem / "tiles"
        contact_entries = []
        tile_count = subrect_count = 0

        for sprite, rect, kind, index in entries:
            if sprite in seen:
                raise SystemExit(
                    f"duplicate sprite name '{sprite}' from {stem} (already from {seen[sprite]})")
            seen[sprite] = stem

            x, y, w, h = rect
            if x < 0 or y < 0 or w <= 0 or h <= 0 or x + w > source.width or y + h > source.height:
                raise SystemExit(f"{sprite}: rect {rect} is outside the "
                                 f"{source.width}x{source.height} sheet")
            if kind == "tile":
                tile = tiles_dir / f"tile_{index:03d}.png"
                if tile.exists():
                    image = Image.open(tile).convert("RGBA")
                else:
                    image = source.crop((x, y, x + w, y + h))
                tile_count += 1
            else:
                image = source.crop((x, y, x + w, y + h))
                subrect_count += 1
            image.save(NAMED_ALL / f"{sprite}.png")
            contact_entries.append((sprite, rect, kind))

        contact = make_contact(source, contact_entries)
        contact_path = ARTIFACTS / "sheets" / stem / "contact_named.png"
        contact.save(contact_path)

        count = len(entries)
        total += count
        per_sheet.append((stem, tile_count, subrect_count, count))
        print(f"{stem:32s} tiles {tile_count:3d}  subrects {subrect_count:3d}  total {count:3d}")

    backdrop = NAMED / "Backdrop_World.png"
    if not backdrop.exists():
        raise SystemExit(f"missing {backdrop}")
    if "Backdrop_World" in seen:
        raise SystemExit("duplicate sprite name 'Backdrop_World'")
    seen["Backdrop_World"] = "named"
    target = NAMED_ALL / "Backdrop_World.png"
    target.write_bytes(backdrop.read_bytes())
    total += 1
    print(f"{'Backdrop_World':32s}       (copy from {NAMED})  total   1")

    print(f"\nTOTAL SPRITES: {total}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
