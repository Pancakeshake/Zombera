"""A 3x3 grid of the FULL-OUTFIT builds at a legible size, one grid per view.

`build<N>-M/front.png` only exists for runs that rendered a whole body, and those stop at build 118.
Everything after that is a glove iteration whose proof images are hand close-ups, so a chronological
sheet makes the outfit work look older than it is. This isolates the nine builds that actually show the
complete SWAT set.

    python AgentScripts/make_build_grid.py
"""
import os

from PIL import Image, ImageDraw, ImageFont

ROOT = r"A:\Zombera\clothes-fit"
OUT = os.path.join(ROOT, "build-sheets")
BUILDS = [24, 27, 72, 73, 74, 75, 95, 111, 112]
CELL = 520
LABEL = 56
PAD = 12
FONT = r"C:\Windows\Fonts\arialbd.ttf"
FONT_R = r"C:\Windows\Fonts\arial.ttf"


def font(path, size):
    try:
        return ImageFont.truetype(path, size)
    except OSError:
        return ImageFont.load_default()


def grid(view):
    columns = 3
    rows = (len(BUILDS) + columns - 1) // columns
    width = columns * (CELL + PAD) + PAD
    height = rows * (CELL + LABEL + PAD) + PAD
    page = Image.new("RGB", (width, height), (28, 28, 30))
    draw = ImageDraw.Draw(page)
    for index, number in enumerate(BUILDS):
        column = index % columns
        row = index // columns
        x = PAD + column * (CELL + PAD)
        y = PAD + row * (CELL + LABEL + PAD)
        draw.text((x + 4, y + 10), "build %d" % number, font=font(FONT, 34), fill=(255, 255, 255))
        source = os.path.join(ROOT, "build%d-M" % number, view + ".png")
        cell = Image.new("RGB", (CELL, CELL), (38, 38, 40))
        if os.path.exists(source):
            image = Image.open(source).convert("RGB")
            image.thumbnail((CELL, CELL), Image.LANCZOS)
            cell.paste(image, ((CELL - image.width) // 2, (CELL - image.height) // 2))
            stamp = os.path.getmtime(source)
            import datetime
            when = datetime.datetime.fromtimestamp(stamp).strftime("%d/%m %H:%M")
            draw.text((x + 4 + CELL - 120, y + 18), when, font=font(FONT_R, 20), fill=(150, 150, 150))
        else:
            draw.text((x + 16, y + 18), "missing", font=font(FONT_R, 22), fill=(170, 90, 90))
        page.paste(cell, (x, y + LABEL))
    out = os.path.join(OUT, "full-sets-%s.png" % view)
    page.save(out)
    print("wrote %s (%dx%d)" % (out, width, height))


for view in ("front", "three_quarter", "back"):
    grid(view)
