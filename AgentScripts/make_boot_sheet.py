"""Boot crops from every build that rendered a whole body, one row of cells per build.

The proof sheet frames a 1.9913 m body with `--pad 1.06` on a 900 px image, so the frame is fixed and the
boots always land in the same band: z 0-0.35 m maps to y 725..875, and +/-0.35 m in x is 300..600. Using
that instead of an auto-bbox is deliberate - several builds (47, 50, 55, 68) rendered ONLY the boots, so an
auto-bbox would frame those four differently from the rest and the comparison would be meaningless.

    python AgentScripts/make_boot_sheet.py
"""
import datetime
import os

from PIL import Image, ImageDraw, ImageFont

ROOT = r"A:\Zombera\clothes-fit"
OUT = os.path.join(ROOT, "build-sheets")
BUILDS = [24, 27, 47, 50, 55, 68, 72, 73, 74, 75, 95, 111, 112]
VIEW = "three_quarter"
BOX = (296, 706, 604, 884)          # x0, y0, x1, y1 in the 900 px frame
CELL = (700, 405)
COLUMNS = 4
PAD = 12
LABEL = 46
FONT = r"C:\Windows\Fonts\arialbd.ttf"
FONT_R = r"C:\Windows\Fonts\arial.ttf"


def font(path, size):
    try:
        return ImageFont.truetype(path, size)
    except OSError:
        return ImageFont.load_default()


def main():
    rows = (len(BUILDS) + COLUMNS - 1) // COLUMNS
    width = COLUMNS * (CELL[0] + PAD) + PAD
    height = rows * (CELL[1] + LABEL + PAD) + PAD
    page = Image.new("RGB", (width, height), (28, 28, 30))
    draw = ImageDraw.Draw(page)
    for index, number in enumerate(BUILDS):
        column = index % COLUMNS
        row = index // COLUMNS
        x = PAD + column * (CELL[0] + PAD)
        y = PAD + row * (CELL[1] + LABEL + PAD)
        draw.text((x + 4, y + 6), "build %d" % number, font=font(FONT, 30), fill=(255, 255, 255))
        source = os.path.join(ROOT, "build%d-M" % number, VIEW + ".png")
        if not os.path.exists(source):
            draw.text((x + 4, y + LABEL + 40), "missing", font=font(FONT_R, 24), fill=(170, 90, 90))
            continue
        when = datetime.datetime.fromtimestamp(os.path.getmtime(source)).strftime("%d/%m %H:%M")
        draw.text((x + CELL[0] - 128, y + 12), when, font=font(FONT_R, 20), fill=(150, 150, 150))
        image = Image.open(source).convert("RGB").crop(BOX).resize(CELL, Image.LANCZOS)
        page.paste(image, (x, y + LABEL))
    out = os.path.join(OUT, "boots-%s.png" % VIEW)
    page.save(out)
    print("wrote %s (%dx%d)" % (out, width, height))


main()
