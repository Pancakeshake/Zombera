"""HOW MUCH OF A TEXTURE IS BLACK, and where the padding stopped.

    blender -b --factory-startup --python scripts/complete-asset/texture_black.py -- \
        --files "<baked.png>,<padded.png>" [--floor 0.02]

The bake writes into the retopo's UV islands and leaves everything between them black; stage 2b pads each island's
colour outward precisely so mipmapping cannot average that black into the garment. So "the model has dark spots" is
answerable from the maps alone: black that survives the pad is dark spots on the model, and black that the pad
filled is not. A fraction of pixels, per file, is a fact both maps can carry.
"""

import os
import sys

import bpy


def say(message=""):
    print(message, flush=True)


def stats(path, floor):
    image = bpy.data.images.load(os.path.abspath(path), check_existing=False)
    width, height = image.size
    pixels = list(image.pixels)
    total = width * height
    dark = 0
    very_dark = 0
    brightness = 0.0
    for index in range(0, len(pixels), 4):
        r, g, b = pixels[index], pixels[index + 1], pixels[index + 2]
        value = 0.2126 * r + 0.7152 * g + 0.0722 * b
        brightness += value
        if value < 0.02:
            very_dark += 1
        elif value < floor:
            dark += 1
    say("TEXTURE %-46s %dx%d mean_black=%.4f below_%.2f=%.2f%% near_zero=%.2f%%"
        % (os.path.basename(path), width, height, brightness / total, floor,
           dark * 100.0 / total, very_dark * 100.0 / total))
    return very_dark * 100.0 / total


def main(argv):
    files, floor = [], 0.02
    i = 0
    while i < len(argv):
        if argv[i] == "--files" and i + 1 < len(argv):
            files = [p.strip() for p in argv[i + 1].split(",") if p.strip()]
            i += 2
        elif argv[i] == "--floor" and i + 1 < len(argv):
            floor = float(argv[i + 1])
            i += 2
        else:
            i += 1
    if not files:
        say("TEXTURE_FAIL nothing to measure")
        return
    for path in files:
        if not os.path.exists(path):
            say("TEXTURE_SKIP missing %s" % path)
            continue
        stats(path, floor)
    say("TEXTURE_DONE")


tail = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
main(tail)
