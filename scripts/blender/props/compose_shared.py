"""Compose shared-material sheets and print the numbers table."""
import csv
import json
import os

from PIL import Image, ImageDraw, ImageFont

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
ROOT = r"A:\Condran_Game_Assets\Condran_Cleaned_Models"
PROPS = [
    ("TwinHeadStreetLamp", r"StreetEquipment\Lighting\TwinHeadStreetLamp"),
    ("AngledHeadTrafficLight", r"StreetEquipment\Lighting\AngledHeadTrafficLight"),
    ("FrontFacingTrafficLight", r"StreetEquipment\Lighting\FrontFacingTrafficLight"),
    ("BusStopShelter", r"StreetEquipment\Outdoor\BusStopShelter"),
    ("CurvedSlatReceptionDesk", r"OfficeFurniture\Tables\CurvedSlatReceptionDesk"),
    ("WoodSlatReceptionDesk", r"OfficeFurniture\Tables\WoodSlatReceptionDesk"),
    ("RoundReceptionCounter", r"OfficeFurniture\Tables\RoundReceptionCounter"),
    ("WoodDoorSideboard", r"OfficeFurniture\Storage\WoodDoorSideboard"),
    ("TieredMetalShelf", r"Decor\Storage\TieredMetalShelf"),
    ("AtmMachine", r"MallEquipment\Electronics\AtmMachine"),
]
DARK = (22, 23, 26)
PANEL = (30, 31, 35)
PAD, GAP, LABEL = 18, 10, 64
CELL = 380


def font(size, bold=False):
    name = "arialbd.ttf" if bold else "arial.ttf"
    return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", name), size)


def load(path):
    if not os.path.isfile(path):
        im = Image.new("RGB", (CELL, CELL), PANEL)
        ImageDraw.Draw(im).text((20, 20), "MISSING", font=font(24), fill=(230, 80, 80))
        return im
    im = Image.open(path).convert("RGB")
    im.thumbnail((CELL, CELL), Image.LANCZOS)
    box = Image.new("RGB", (CELL, CELL), (140, 145, 153))
    box.paste(im, ((CELL - im.width) // 2, (CELL - im.height) // 2))
    return box


def stats():
    rows = list(csv.DictReader(open(os.path.join(OUT, "shared-map.csv"), encoding="utf-8")))
    per = {}
    for r in rows:
        p = per.setdefault(r["prop"], {"orig": set(), "shared": set(), "de": 0.0})
        p["orig"].add(r["original"])
        p["shared"].add(r["shared"])
        p["de"] = max(p["de"], float(r["delta_e"]))
    return per


def sheet_pass():
    per = stats()
    width = PAD * 2 + CELL * 2 + GAP
    height = 90 + PAD + len(PROPS) * (CELL + LABEL + GAP)
    sheet = Image.new("RGB", (width, height), DARK)
    d = ImageDraw.Draw(sheet)
    d.text((PAD, 14), "PASS-THROUGH - ORIGINAL vs SHARED MATERIALS",
           font=font(26, True), fill=(240, 240, 242))
    d.text((PAD, 48), "One slot per shared material; UVs unchanged; 1024 px EEVEE.",
           font=font(16), fill=(190, 192, 200))
    y = 90
    for name, rel in PROPS:
        st = per.get(name, {"orig": set(), "shared": set(), "de": 0.0})
        for c, key in enumerate(("original", "shared")):
            x = PAD + c * (CELL + GAP)
            sheet.paste(load(os.path.join(OUT, name, key + ".png")), (x, y))
            d.rectangle([x, y, x + CELL - 1, y + CELL - 1], outline=(70, 72, 78), width=2)
        d.rectangle([PAD, y + CELL, width - PAD, y + CELL + LABEL], fill=PANEL)
        d.text((PAD + 8, y + CELL + 4), name, font=font(18, True), fill=(238, 238, 240))
        d.text((PAD + 8, y + CELL + 28),
               "materials %d -> %d  |  max dE %.2f  |  slots after %d" % (
                   len(st["orig"]), len(st["shared"]), st["de"], len(st["shared"])),
               font=font(14), fill=(172, 198, 224))
        y += CELL + LABEL + GAP
    out = os.path.join(OUT, "pass-through-before-after.png")
    sheet.save(out)
    print("SHEET", out, sheet.size)


def sheet_bakery():
    d = os.path.join(OUT, "bakery")
    rows = [("whole", "WHOLE"), ("game", "GAME"), ("closeup", "CLOSE-UP")]
    cols = [("original", "ORIGINAL HIGH"), ("a", "A BAKED"),
            ("b", "B SHARED"), ("c", "C HYBRID")]
    cw, ch = 500, 340
    width = PAD * 2 + cw * 4 + GAP * 3
    height = 90 + PAD + len(rows) * (ch + 46 + GAP)
    sheet = Image.new("RGB", (width, height), DARK)
    dd = ImageDraw.Draw(sheet)
    dd.text((PAD, 14), "BAKERY - ORIGINAL HIGH vs A BAKED vs B SHARED vs C HYBRID",
            font=font(22, True), fill=(240, 240, 242))
    dd.text((PAD, 46), "Whole / game / close-up. B uses shared materials only; "
            "C keeps the atlas on textured faces.", font=font(14),
            fill=(190, 192, 200))
    y = 90
    for view, label in rows:
        for c, (key, head) in enumerate(cols):
            x = PAD + c * (cw + GAP)
            path = os.path.join(d, "%s-%s.png" % (key, view))
            if os.path.isfile(path):
                im = Image.open(path).convert("RGB")
                im.thumbnail((cw, ch), Image.LANCZOS)
                sheet.paste(im, (x + (cw - im.width) // 2, y))
            dd.text((x + 4, y + ch + 4), "%s - %s" % (head, label),
                    font=font(14, True), fill=(235, 235, 240))
        y += ch + 46 + GAP
    out = os.path.join(OUT, "bakery-variants.png")
    sheet.save(out)
    print("SHEET", out, sheet.size)


if __name__ == "__main__":
    sheet_pass()
    sheet_bakery()
