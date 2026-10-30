import json
import os

from PIL import Image, ImageChops, ImageStat, ImageDraw, ImageFont

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
V5 = os.path.join(OUT, "bakery-v3-v5")
V6 = os.path.join(OUT, "bakery-v3-v6")
D = V6
ROWS = [("whole", "WHOLE"), ("goods", "CLOSE-UP GOODS"), ("boxes", "CLOSE-UP BOXES")]
COLS = [("original", "ORIGINAL (fixed+textured)"), ("v5", "A v5"), ("v6", "A v6")]
W = 470
PAD, GAP, LABEL, TITLE = 20, 12, 54, 100


def font(s, b=False):
    return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", "arialbd.ttf" if b else "arial.ttf"), s)


def load(path, cell=W, h=W):
    im = Image.open(path).convert("RGBA")
    im.thumbnail((cell, h), Image.LANCZOS)
    bg = Image.new("RGBA", (cell, h), (140, 145, 153, 255))
    bg.alpha_composite(im, ((cell - im.width) // 2, (h - im.height) // 2))
    return bg.convert("RGB")


def stats(path):
    im = Image.open(path).convert("RGBA")
    a = im.getchannel("A")
    lum = im.convert("L")
    hist = lum.histogram(mask=a)
    total = sum(hist)
    mean = sum(v * c for v, c in enumerate(hist)) / max(1, total) / 255.0
    cum, p05, p95 = 0, 0, 0
    for v, c in enumerate(hist):
        cum += c
        if cum >= .05 * total and not p05:
            p05 = v
        if cum >= .95 * total and not p95:
            p95 = v
            break
    return mean, p05 / 255.0, p95 / 255.0


def cdiff(a, b):
    ia = Image.open(a).convert("RGB")
    ib = Image.open(b).convert("RGB").resize(ia.size)
    m = ImageStat.Stat(ImageChops.difference(ia, ib)).mean
    return sum(m) / 3 / 255 * 100


rows = len(ROWS) + 1
sheet = Image.new("RGB", (PAD * 2 + W * 3 + GAP * 2, TITLE + PAD + rows * (W + LABEL + GAP) + 720),
                  (22, 23, 26))
d = ImageDraw.Draw(sheet)
d.text((PAD, 14), "BAKERY v3 - ORIGINAL (fixed, textured) vs A v5 vs A v6", font=font(28, True),
       fill=(240, 240, 242))
d.text((PAD, 56), "Same camera per row. 4th row: v6 atlas crop of box material vs T_Src_4d89510d3643.png.",
       font=font(15), fill=(190, 192, 200))
meas = {}
y = TITLE
for view, label in ROWS:
    meas[view] = {}
    o = os.path.join(D, "original-%s.png" % view)
    mo = stats(o)
    for c, (key, head) in enumerate(COLS):
        x = PAD + c * (W + GAP)
        folder = D if key in ("original", "v6") else V5
        path = os.path.join(folder, "%s-%s.png" % ("a" if key != "original" else "original", view))
        sheet.paste(load(path), (x, y))
        d.rectangle([x, y, x + W - 1, y + W - 1], outline=(70, 72, 78), width=2)
        d.rectangle([x, y + W, x + W, y + W + LABEL], fill=(30, 31, 35))
        d.text((x + 8, y + W + 4), "%s - %s" % (head, label), font=font(12, True),
               fill=(235, 235, 240))
        if key == "original":
            d.text((x + 8, y + W + 28), "lum %.3f p05 %.3f p95 %.3f" % mo,
                   font=font(11), fill=(172, 198, 224))
        else:
            mb, p05, p95 = stats(path)
            cd = cdiff(o, path)
            meas[view][key] = {"mean": round(mb, 4), "p05": round(p05, 4),
                               "p95": round(p95, 4), "colour_diff_pct": round(cd, 3)}
            d.text((x + 8, y + W + 28), "lum %.3f p05 %.3f p95 %.3f dCol %.1f%%" % (mb, p05, p95, cd),
                   font=font(10), fill=(172, 198, 224))
    y += W + LABEL + GAP
# fourth row: atlas crop and source texture
for c, (path, lab) in enumerate(((os.path.join(OUT, "bakery-v3-atlas-boxcrop.png"), "v6 atlas crop: box material _11"),
                                 (os.path.join(os.path.dirname(D), "..", "_provenance", "bakery-proxy-v6",
                                               "SourceTextures", "T_Src_4d89510d3643.png"),
                                  "T_Src_4d89510d3643.png (box texture)"))):
    x = PAD + c * (W + GAP)
    sheet.paste(load(path), (x, y))
    d.text((x + 8, y + W + 6), lab, font=font(13, True), fill=(235, 235, 240))
# colour gate table
gy = y + W + 44
rows5 = {}
for line in open(r"A:\Zombera\artifacts\prop-bake\_provenance\colour-gate-v5k.log", encoding="utf-16"):
    if line.startswith("MAT ") and not line.startswith("MAT idx"):
        p = line.split()
        rows5[p[1]] = (p[2], float(p[3]), float(p[7]), p[9])
rows6 = {}
for line in open(r"A:\Zombera\artifacts\prop-bake\_provenance\colour-gate-v6.log", encoding="utf-16"):
    if line.startswith("MAT ") and not line.startswith("MAT idx"):
        p = line.split()
        rows6[p[1]] = (p[2], float(p[3]), float(p[7]), p[9])
d.text((PAD, gy), "COLOUR GATE (per material, dE2000; flat limit 8, textured 12) - gate materials >= 1% low area",
       font=font(15, True), fill=(240, 240, 242))
gy += 26
d.text((PAD, gy), "idx  material                       share   v5 dE  v5    v6 dE  v6", font=font(11), fill=(172,198,224))
gy += 18
for idx in range(19):
    key = str(idx)
    a = rows5.get(key); b = rows6.get(key)
    name = a[0] if a else (b[0] if b else "")
    line = "%2d   %-28s %5.3f  %6.2f  %-4s  %6.2f  %-4s" % (
        idx, name[:28], a[1] if a else 0, a[2] if a else 0,
        a[3] if a else "?", b[2] if b else 0, b[3] if b else "?")
    d.text((PAD, gy), line, font=font(10), fill=(210, 212, 218))
    gy += 15
sheet.save(os.path.join(OUT, "bakery-v3.png"))
json.dump(meas, open(os.path.join(OUT, "bakery-v3-measurements.json"), "w"), indent=2)
print("SHEET", os.path.join(OUT, "bakery-v3.png"), sheet.size)
print(json.dumps(meas, indent=2))


