"""Stitch renders into one contact sheet so a turnaround can be looked at as a single image.

    blender -b --factory-startup --python AgentScripts\\glove_sheet.py -- \
        --out clothes-fit/gloves/deliver/sheet.png \
        --row "clothes-fit/gloves/uv/conformed-M-front.png,clothes-fit/gloves/uv/conformed-M-side.png"
"""

import os
import sys

import bpy
import numpy as np


def options(argv, defaults):
    box = dict(defaults)
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


def load(path):
    image = bpy.data.images.load(os.path.abspath(path))
    width, height = image.size
    buffer = np.empty(width * height * 4, dtype=np.float32)
    image.pixels.foreach_get(buffer)
    return buffer.reshape(height, width, 4)


def main(argv):
    box = _box(argv)
    rows = []
    for index in range(1, 9):
        spec = box.get("row%d" % index)
        if not spec:
            break
        rows.append([load(path.strip()) for path in spec.split(",") if path.strip()])
    if not rows:
        print("SHEET no rows", flush=True)
        return
    tile_height = rows[0][0].shape[0]
    tile_width = rows[0][0].shape[1]
    gap = 8
    columns = max(len(row) for row in rows)
    canvas = np.zeros((tile_height * len(rows) + gap * (len(rows) - 1),
                       tile_width * columns + gap * (columns - 1), 4), dtype=np.float32)
    canvas[..., 3] = 1.0
    for row_index, row in enumerate(rows):
        for column_index, tile in enumerate(row):
            top = row_index * (tile_height + gap)
            left = column_index * (tile_width + gap)
            canvas[top:top + tile_height, left:left + tile_width] = tile
    out = os.path.abspath(box["out"])
    os.makedirs(os.path.dirname(out), exist_ok=True)
    image = bpy.data.images.new("sheet", canvas.shape[1], canvas.shape[0], alpha=False)
    image.pixels.foreach_set(canvas.ravel())
    image.filepath_raw = out
    image.file_format = "PNG"
    image.save()
    print("SHEET %dx%d -> %s (%.2f MB)" % (canvas.shape[1], canvas.shape[0], out,
                                           os.path.getsize(out) / 1048576.0), flush=True)


def _box(argv):
    box = {}
    i = 0
    while i < len(argv):
        if argv[i].startswith("--") and i + 1 < len(argv):
            box[argv[i][2:]] = argv[i + 1]
            i += 2
        else:
            i += 1
    return box


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
