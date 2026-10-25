"""Contact sheets of the SWAT build survey: one row per build, front / three-quarter / back.

The point is to let a human pick the build whose outfit looks RIGHT, so the rows run in build order and
carry the timestamp, and a missing view is drawn as 'missing' rather than silently skipped - a run that
only rendered the female, or only one item, must not read as a build that had nothing wrong.

    python AgentScripts/make_build_sheets.py
"""
import os
import sys

from PIL import Image, ImageDraw, ImageFont

ROOT = r"A:\Zombera\clothes-fit"
OUT = os.path.join(ROOT, "build-sheets")
VIEWS = ("front", "three_quarter", "back")
THUMB = 340
PAD = 10
LABEL_W = 210
HEADER = 62
FONT = r"C:\Windows\Fonts\arialbd.ttf"
FONT_R = r"C:\Windows\Fonts\arial.ttf"


def font(path, size):
    try:
        return ImageFont.truetype(path, size)
    except OSError:
        return ImageFont.load_default()


def build_folders():
    rows = []
    for name in os.listdir(ROOT):
        path = os.path.join(ROOT, name)
        if not os.path.isdir(path) or not name.startswith("build") or not name.endswith("-M"):
            continue
        if not name[5:-2].isdigit():
            continue
        rows.append((name, os.path.getmtime(path)))
    rows.sort(key=lambda r: r[1])
    return rows


def cell(path):
    """One view, letterboxed into THUMB x THUMB so rows line up whatever the source aspect."""
    canvas = Image.new("RGB", (THUMB, THUMB), (38, 38, 40))
    if not os.path.exists(path):
        draw = ImageDraw.Draw(canvas)
        draw.text((12, 12), "missing", font=font(FONT_R, 22), fill=(170, 90, 90))
        return canvas
    image = Image.open(path).convert("RGB")
    image.thumbnail((THUMB, THUMB), Image.LANCZOS)
    canvas.paste(image, ((THUMB - image.width) // 2, (THUMB - image.height) // 2))
    return canvas


def sheet(chunk, index, total):
    width = LABEL_W + len(VIEWS) * (THUMB + PAD) + PAD
    height = HEADER + len(chunk) * (THUMB + PAD) + PAD
    page = Image.new("RGB", (width, height), (28, 28, 30))
    draw = ImageDraw.Draw(page)
    draw.text((PAD + 4, 10), "SWAT build survey   sheet %d / %d" % (index, total),
              font=font(FONT, 26), fill=(240, 240, 240))
    for column, view in enumerate(VIEWS):
        x = LABEL_W + column * (THUMB + PAD)
        draw.text((x + 4, HEADER - 24), view, font=font(FONT_R, 17), fill=(150, 150, 150))

    for row, (name, stamp) in enumerate(chunk):
        y = HEADER + row * (THUMB + PAD)
        number = name[5:-2]
        import datetime
        when = datetime.datetime.fromtimestamp(stamp).strftime("%d/%m  %H:%M")
        draw.text((PAD + 4, y + 120), "build " + number, font=font(FONT, 34), fill=(255, 255, 255))
        draw.text((PAD + 4, y + 164), when, font=font(FONT_R, 20), fill=(160, 160, 160))
        for column, view in enumerate(VIEWS):
            x = LABEL_W + column * (THUMB + PAD)
            page.paste(cell(os.path.join(ROOT, name, view + ".png")), (x, y))
    out = os.path.join(OUT, "sheet-%d.png" % index)
    page.save(out)
    print("wrote %s  (%d builds, %dx%d)" % (out, len(chunk), width, height))
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    rows = build_folders()
    print("%d build folders" % len(rows))
    per = 10
    chunks = [rows[i:i + per] for i in range(0, len(rows), per)]
    for index, chunk in enumerate(chunks, start=1):
        sheet(chunk, index, len(chunks))
        print("   " + ", ".join(n[5:-2] for n, _ in chunk))


main()
