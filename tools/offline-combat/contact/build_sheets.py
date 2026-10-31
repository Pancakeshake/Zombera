#!/usr/bin/env python3
"""Build contact sheets from the frames rendered by RenderContactFrames.cs.

For every clip folder under artifacts/offline-combat/contact/frames/<clip>/ this writes one sheet to
artifacts/offline-combat/contact/sheets/<NN>_<Style>.png: an 8-column grid of every frame, each cell labelled
"f12  0.400s", the axis candidate outlined orange and the reach candidate outlined blue (both colours when they
agree), frames after 0.85*length dimmed, and a title bar naming the clip, length, effector and both candidates.

It also writes sheets/index.html (static, no scripts) and sheets/picks-template.csv (pickedFrame left empty).
The reach candidate is the frame of maximum Hips -> effector distance within [0, 0.85*length], computed from
tools/offline-combat/contact/data/samples.csv; the axis candidate comes from contact-frames.csv.

    python -I tools/offline-combat/contact/build_sheets.py
    python -I tools/offline-combat/contact/build_sheets.py --self-test
"""

import argparse
import csv
import math
import shutil
import sys
import tempfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageEnhance, ImageFont

ROOT = Path(__file__).resolve().parents[3]
ARTIFACTS = ROOT / "artifacts" / "offline-combat" / "contact"
FRAMES = ARTIFACTS / "frames"
SHEETS = ARTIFACTS / "sheets"
CONTACT_CSV = ARTIFACTS / "contact-frames.csv"
SAMPLES_CSV = ROOT / "tools" / "offline-combat" / "contact" / "data" / "samples.csv"

COLS = 8
CELL_W = 128
CELL_H = 160
LABEL_H = 14
GAP = 4
PAD = 8
TITLE_H = 30
FPS = 30.0

ORANGE = (255, 140, 0)
BLUE = (30, 144, 255)
BG = (26, 26, 26)
TITLE_BG = (38, 38, 38)
TEXT = (235, 235, 235)
MUTED = (165, 165, 165)
DIM_FILL = (95, 95, 95)

def load_font(size):
    """A font with an em dash; Pillow's bundled default renders U+2014 as a missing-glyph box."""
    for name in ("segoeui.ttf", "arial.ttf", "DejaVuSans.ttf", "LiberationSans-Regular.ttf"):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    try:
        return ImageFont.load_default(size=size)
    except TypeError:
        return ImageFont.load_default()


TITLE_FONT = load_font(13)
LABEL_FONT = load_font(11)


def load_contact_rows():
    if not CONTACT_CSV.exists():
        raise FileNotFoundError("contact-frames.csv not found: " + str(CONTACT_CSV))
    with CONTACT_CSV.open(newline="", encoding="utf-8") as handle:
        return list(csv.DictReader(handle))


def load_samples():
    if not SAMPLES_CSV.exists():
        raise FileNotFoundError("samples.csv not found: " + str(SAMPLES_CSV))
    samples = {}
    with SAMPLES_CSV.open(newline="", encoding="utf-8") as handle:
        for row in csv.DictReader(handle):
            frame = int(row["frame"])
            bone = row["bone"]
            key = (row["clip"], frame)
            samples.setdefault(key, {})[bone] = (float(row["x"]), float(row["y"]), float(row["z"]))
    return samples


def dim_limit(length):
    return int(math.floor(0.85 * length * FPS + 1e-9))


def reach_frame(clip, effector, length, samples):
    """Frame of max Hips -> effector distance inside [0, 0.85*length], or None when the data is absent."""
    best_frame = None
    best_distance = -1.0
    for frame in range(0, dim_limit(length) + 1):
        bones = samples.get((clip, frame))
        if not bones or "Hips" not in bones or effector not in bones:
            continue
        hip = bones["Hips"]
        tip = bones[effector]
        distance = math.dist(hip, tip)
        if distance > best_distance:
            best_distance = distance
            best_frame = frame
    return best_frame


def draw_marker(draw, rect, colour, inset, width=3):
    x, y, w, h = rect
    draw.rectangle(
        [x + inset, y + inset, x + w - 1 - inset, y + h - 1 - inset],
        outline=colour,
        width=width,
    )


def build_sheet(meta, frame_paths, out_path, cols=COLS):
    """Write one sheet. Returns layout information (size, cell rects, marker rects) for tests and callers."""
    if not frame_paths:
        raise ValueError("no frames for " + meta["clip"])

    count = len(frame_paths)
    rows = math.ceil(count / cols)
    width = PAD * 2 + cols * CELL_W + (cols - 1) * GAP
    height = TITLE_H + PAD + rows * (CELL_H + LABEL_H) + (rows - 1) * GAP + PAD

    canvas = Image.new("RGB", (width, height), BG)
    draw = ImageDraw.Draw(canvas)
    draw.rectangle([0, 0, width, TITLE_H - 1], fill=TITLE_BG)

    axis = meta.get("axis")
    reach = meta.get("reach")
    axis_text = "f=" + str(axis) if axis is not None else "f=n/a"
    reach_text = "f=" + str(reach) if reach is not None else "f=n/a"
    title = "{} \u2014 {} \u2014 {:.3f}s \u2014 {} \u2014 axis {}, reach {}".format(
        meta["style"], meta["clip"], meta["length"], meta["effector"], axis_text, reach_text
    )
    draw.text((PAD, 7), title, font=TITLE_FONT, fill=TEXT)

    limit = dim_limit(meta["length"])
    cells = []
    for index, path in enumerate(frame_paths):
        row, col = divmod(index, cols)
        x = PAD + col * (CELL_W + GAP)
        y = TITLE_H + PAD + row * (CELL_H + LABEL_H + GAP)
        image = Image.open(path).convert("RGB")
        if image.size != (CELL_W, CELL_H):
            image = image.resize((CELL_W, CELL_H), Image.LANCZOS)
        if index > limit:
            image = ImageEnhance.Brightness(image).enhance(0.45)
        canvas.paste(image, (x, y))

        label = "f{}  {:.3f}s".format(index, index / FPS)
        draw.text((x, y + CELL_H + 1), label, font=LABEL_FONT,
                  fill=TEXT if index <= limit else DIM_FILL)
        cells.append((x, y, CELL_W, CELL_H))

    axis_rect = cells[axis] if axis is not None and 0 <= axis < count else None
    reach_rect = cells[reach] if reach is not None and 0 <= reach < count else None
    if axis_rect is not None:
        draw_marker(draw, axis_rect, ORANGE, 1)
    if reach_rect is not None:
        inset = 5 if reach == axis else 1
        draw_marker(draw, reach_rect, BLUE, inset)

    out_path.parent.mkdir(parents=True, exist_ok=True)
    canvas.save(out_path, "PNG")
    return {
        "size": (width, height),
        "cells": cells,
        "axis_rect": axis_rect,
        "reach_rect": reach_rect,
        "rows": rows,
    }


def write_index(metas, built):
    body = []
    for meta in metas:
        style = meta["style"]
        index = meta["index"]
        body.append("<section>")
        body.append("<h2>{}</h2>".format(style))
        if style in built:
            body.append(
                '<p class="meta">{clip} &mdash; {length:.3f} s &mdash; {effector} &mdash; '
                "axis f={axis}, reach f={reach}</p>".format(
                    clip=meta["clip"], length=meta["length"], effector=meta["effector"],
                    axis=meta["axis"], reach=meta["reach"] if meta["reach"] is not None else "n/a")
            )
            body.append('<img src="{:02d}_{}.png" width="{}" alt="{} contact sheet">'.format(
                index, style, 1068, style))
        else:
            body.append('<p class="missing">sheet not rendered &mdash; frames absent</p>')
        body.append("<p>pick: ____</p>")
        body.append("</section>")

    html = """<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<title>Offline combat contact sheets</title>
<style>
body {{ background: #1a1a1a; color: #e6e6e6; font-family: Segoe UI, Arial, sans-serif; margin: 24px; }}
h1 {{ font-size: 22px; }}
h2 {{ font-size: 16px; margin-bottom: 4px; }}
section {{ margin-bottom: 28px; }}
img {{ border: 1px solid #444; display: block; }}
p.meta {{ color: #b0b0b0; font-size: 12px; margin: 4px 0; }}
p.missing {{ color: #d08a3c; }}
p {{ font-size: 13px; }}
</style>
</head>
<body>
<h1>Contact sheets</h1>
<p>Orange outline = axis candidate, blue outline = reach candidate (both when they agree).
Frames after 0.85&middot;length are dimmed.</p>
{}
</body>
</html>
""".format("\n".join(body))

    SHEETS.mkdir(parents=True, exist_ok=True)
    (SHEETS / "index.html").write_text(html, encoding="utf-8")


def write_picks_template(metas):
    SHEETS.mkdir(parents=True, exist_ok=True)
    path = SHEETS / "picks-template.csv"
    with path.open("w", newline="", encoding="utf-8") as handle:
        writer = csv.writer(handle)
        writer.writerow(["style", "clip", "lengthSeconds", "axisFrame", "reachFrame", "pickedFrame"])
        for meta in metas:
            writer.writerow([
                meta["style"], meta["clip"], meta["lengthText"], meta["axis"],
                "" if meta["reach"] is None else meta["reach"], "",
            ])


def collect_frames(folder):
    paths = []
    if not folder.is_dir():
        return paths
    for path in sorted(folder.glob("f*.png")):
        try:
            index = int(path.stem[1:])
        except ValueError:
            continue
        paths.append((index, path))
    paths.sort(key=lambda item: item[0])
    return [path for _, path in paths]


def run_build():
    metas = []
    for index, row in enumerate(load_contact_rows(), start=1):
        metas.append({
            "index": index,
            "style": row["style"],
            "clip": row["clip"],
            "length": float(row["length"]),
            "lengthText": row["length"],
            "effector": row["effector"],
            "axis": int(row["contactFrame"]),
            "reach": None,
        })

    samples = load_samples()
    for meta in metas:
        meta["reach"] = reach_frame(meta["clip"], meta["effector"], meta["length"], samples)

    built = set()
    total_frames = 0
    missing = []
    for meta in metas:
        paths = collect_frames(FRAMES / meta["clip"])
        if not paths:
            missing.append(meta["style"])
            continue
        out_path = SHEETS / "{:02d}_{}.png".format(meta["index"], meta["style"])
        layout = build_sheet(meta, paths, out_path)
        built.add(meta["style"])
        total_frames += len(paths)
        print("sheet {:02d} {:<13s} {:3d} frames  {}x{}  -> {}".format(
            meta["index"], meta["style"], len(paths), layout["size"][0], layout["size"][1], out_path.name))

    write_index(metas, built)
    write_picks_template(metas)

    print("sheets={}/{} frames={}".format(len(built), len(metas), total_frames))
    if missing:
        print("MISSING frames for {} clip(s): {}".format(len(missing), ", ".join(missing)))
        print("Run RenderContactFrames.cs to produce artifacts/offline-combat/contact/frames/<clip>/fNNN.png")
        return 1
    return 0


def self_test():
    temp = Path(tempfile.mkdtemp(prefix="contact-sheet-selftest-"))
    try:
        frames = temp / "Synthetic_12"
        frames.mkdir()
        paths = []
        for index in range(12):
            colour = (30 + index * 15, 60 + index * 8, 120)
            image = Image.new("RGB", (256, 320), colour)
            draw = ImageDraw.Draw(image)
            draw.rectangle([16, 16, 240, 90], fill=(255, 255, 255))
            path = frames / "f{:03d}.png".format(index)
            image.save(path, "PNG")
            paths.append(path)

        meta = {
            "style": "Selftest",
            "clip": "Synthetic_12",
            "length": 11.0 / FPS,
            "effector": "RightHand",
            "axis": 3,
            "reach": 7,
        }
        out_path = temp / "01_Selftest.png"
        layout = build_sheet(meta, paths, out_path)

        expected_size = (1068, 398)  # 8 cols x (128+4) + 2*8; 30 + 8 + 2*(160+14) + 4 + 8
        assert layout["size"] == expected_size, "sheet size {} != {}".format(layout["size"], expected_size)
        assert len(layout["cells"]) == 12, "cell count {} != 12".format(len(layout["cells"]))
        assert out_path.exists(), "sheet was not written"
        assert Image.open(out_path).size == expected_size, "written PNG has the wrong size"

        canvas = Image.open(out_path).convert("RGB")
        axis_rect = layout["axis_rect"]
        reach_rect = layout["reach_rect"]
        assert canvas.getpixel((axis_rect[0] + 1, axis_rect[1] + 1)) == ORANGE, "orange marker absent"
        assert canvas.getpixel((reach_rect[0] + 1, reach_rect[1] + 1)) == BLUE, "blue marker absent"

        equal = dict(meta)
        equal["reach"] = equal["axis"]
        equal_path = temp / "02_Equal.png"
        equal_layout = build_sheet(equal, paths, equal_path)
        equal_canvas = Image.open(equal_path).convert("RGB")
        rect = equal_layout["axis_rect"]
        assert equal_canvas.getpixel((rect[0] + 1, rect[1] + 1)) == ORANGE, "orange missing when equal"
        assert equal_canvas.getpixel((rect[0] + 5, rect[1] + 5)) == BLUE, "blue missing when equal"

        print("SELF-TEST OK sheet={}x{} cells={} orange=yes blue=yes both-when-equal=yes".format(
            layout["size"][0], layout["size"][1], len(layout["cells"])))
        return 0
    except AssertionError as error:
        print("SELF-TEST FAILED: " + str(error))
        return 1
    finally:
        shutil.rmtree(temp, ignore_errors=True)


def main(argv):
    parser = argparse.ArgumentParser(description="Build offline combat contact sheets.")
    parser.add_argument("--self-test", action="store_true", help="build a sheet from 12 synthetic frames")
    args = parser.parse_args(argv)
    if args.self_test:
        return self_test()
    return run_build()


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
