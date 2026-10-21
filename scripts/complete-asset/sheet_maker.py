"""Paste rendered PNGs into one sheet, row by row, in the order given.

    blender -b --factory-startup --python scripts/complete-asset/sheet_maker.py -- \
        --out clothes-fit/neck-armour/compare.png --columns 3 a.png b.png c.png d.png e.png f.png

Written because the interesting comparison is BETWEEN runs - a before and an after - and no per-run renderer can
make that sheet. Blender's pixel buffer is bottom-up, so the rows are flipped once on the way out; getting that
wrong stacks the comparison backwards, which on a before/after reads as the fix being the bug.
"""

import os
import sys

import bpy


def say(message=""):
    print(message, flush=True)


def main(argv):
    out, columns, paths = "", 2, []
    i = 0
    while i < len(argv):
        key = argv[i]
        if key == "--out" and i + 1 < len(argv):
            out = argv[i + 1]
            i += 2
        elif key == "--columns" and i + 1 < len(argv):
            columns = int(argv[i + 1])
            i += 2
        else:
            paths.append(argv[i])
            i += 1
    if not out or not paths:
        say("SHEET_FAIL need --out and at least one image")
        return

    import numpy

    images = [bpy.data.images.load(os.path.abspath(path)) for path in paths]
    width, height = images[0].size
    blocks = []
    for image in images:
        if tuple(image.size) != (width, height):
            say("SHEET_FAIL %s is %s, expected %s" % (image.filepath, tuple(image.size), (width, height)))
            return
        buffer = numpy.empty(len(image.pixels), dtype=numpy.float32)
        image.pixels.foreach_get(buffer)
        blocks.append(buffer.reshape(height, width, 4))
    while len(blocks) % columns:
        blocks.append(blocks[-1] * 0.0)

    rows = [numpy.concatenate(blocks[start:start + columns], axis=1)
            for start in range(0, len(blocks), columns)]
    sheet = bpy.data.images.new("sheet", width=width * columns, height=height * len(rows), alpha=True)
    sheet.pixels.foreach_set(numpy.concatenate(list(reversed(rows)), axis=0).ravel())
    sheet.filepath_raw = os.path.abspath(out)
    sheet.file_format = "PNG"
    sheet.save()
    say("SHEET %s  %dx%d from %d image(s)" % (sheet.filepath_raw, width * columns, height * len(rows), len(paths)))


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
