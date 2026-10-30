import json
import os
from PIL import Image, ImageChops, ImageStat, ImageDraw, ImageFont

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
V5 = os.path.join(OUT, "bakery-v3-v5")
V13 = os.path.join(OUT, "bakery-v3-v13")
V16 = os.path.join(OUT, "bakery-v3-v16")
W, PAD, GAP, LAB, TITLE = 470, 20, 12, 54, 100


def font(s, b=False):
    return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", "arialbd.ttf" if b else "arial.ttf"), s)


def load(p, crop=None):
    im = Image.open(p).convert("RGBA")
    if crop:
        im = im.crop(crop)
    im.thumbnail((W, W), Image.LANCZOS)
    bg = Image.new("RGBA", (W, W), (140, 145, 153, 255))
    bg.alpha_composite(im, ((W - im.width) // 2, (W - im.height) // 2))
    return bg.convert("RGB")


def cd(a, b):
    ia = Image.open(a).convert("RGB"); ib = Image.open(b).convert("RGB").resize(ia.size)
    return sum(ImageStat.Stat(ImageChops.difference(ia, ib)).mean) / 3 / 255 * 100


cols = [("original", "ORIGINAL"), ("v5", "A v5"), ("v16", "A v16")]
rows = [("whole", None, "WHOLE"), ("goods", None, "GOODS"),
        ("boxes", None, "BOXES"),
        ("goods", (60, 260, 760, 760), "CAKE-SLICE SHELF"),
        ("whole", (150, 600, 900, 900), "BASE LIP")]
sheet = Image.new("RGB", (PAD * 2 + W * 3 + GAP * 2, TITLE + len(rows) * (W + LAB + GAP) + 330),
                  (22, 23, 26))
d = ImageDraw.Draw(sheet)
d.text((PAD, 14), "BAKERY v9 - ORIGINAL vs A v5 vs A v16", font=font(28, True), fill=(240, 240, 242))
d.text((PAD, 56), "v16: per-closed-component outward normals + no-hit black fallback.", font=font(15),
       fill=(190, 192, 200))
y = TITLE
for view, crop, label in rows:
    o = os.path.join(V16, "original-%s.png" % view)
    for c, (key, head) in enumerate(cols):
        x = PAD + c * (W + GAP)
        folder = V16 if key in ("original", "v16") else (V13 if key == "v13" else V5)
        path = os.path.join(folder, ("original" if key == "original" else "a") + "-%s.png" % view)
        sheet.paste(load(path, crop), (x, y))
        d.rectangle([x, y, x + W - 1, y + W - 1], outline=(70, 72, 78), width=2)
        d.rectangle([x, y + W, x + W, y + W + LAB], fill=(30, 31, 35))
        d.text((x + 8, y + W + 4), "%s - %s" % (head, label), font=font(12, True), fill=(235, 235, 240))
        if key == "original":
            d.text((x + 8, y + W + 28), "reference", font=font(10), fill=(172, 198, 224))
        else:
            d.text((x + 8, y + W + 28), "dCol %.1f%%" % cd(o, path) if not crop else "crop",
                   font=font(10), fill=(172, 198, 224))
    y += W + LAB + GAP
gy = y + 12
d.text((PAD, gy), "PIXELWISE GATE (median same-material dE)   |   BLACK FACES / BLACK %", font=font(14, True),
       fill=(240, 240, 242))
gy += 22
g13 = json.load(open(os.path.join(OUT, "visible-gate", "v13", "gate.json")))
g16 = json.load(open(os.path.join(OUT, "visible-gate", "v16", "gate.json")))
for name in sorted(set(g13) | set(g16)):
    def m(g):
        v = g.get(name)
        return max((x["median"] for x in v["views"].values()), default=0), all(
            x["pass"] for x in v["views"].values()) if v else False
    a, pa = m(g13); b, pb = m(g16)
    d.text((PAD, gy), "%-28s  v13 %6.2f %-4s   v16 %6.2f %-4s" % (
        name[:28], a, "PASS" if pa else "FAIL", b, "PASS" if pb else "FAIL"),
        font=font(10), fill=(210, 212, 218))
    gy += 15
d.text((PAD, gy + 6), "black %: v13 3.66  ->  v16 0.00   |   black faces: v13 135 box / 98 mat14 / 166 mat16  ->  v16 0",
       font=font(11), fill=(210, 212, 218))
sheet.save(os.path.join(OUT, "bakery-v9.png"))
print("SHEET", os.path.join(OUT, "bakery-v9.png"), sheet.size)
