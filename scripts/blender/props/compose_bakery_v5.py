import json
import os
from PIL import Image, ImageChops, ImageStat, ImageDraw, ImageFont

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
V5 = os.path.join(OUT, "bakery-v3-v5")
V7 = os.path.join(OUT, "bakery-v3-v7")
W, PAD, GAP, LAB, TITLE = 470, 20, 12, 54, 100
ROWS = [("whole", "WHOLE"), ("goods", "CLOSE-UP GOODS"), ("boxes", "CLOSE-UP BOXES")]
COLS = [("original", "ORIGINAL (fixed+textured)"), ("v5", "A v5"), ("v7", "A v7")]


def font(s, b=False):
    return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", "arialbd.ttf" if b else "arial.ttf"), s)


def load(p):
    im = Image.open(p).convert("RGBA")
    im.thumbnail((W, W), Image.LANCZOS)
    bg = Image.new("RGBA", (W, W), (140, 145, 153, 255))
    bg.alpha_composite(im, ((W - im.width) // 2, (W - im.height) // 2))
    return bg.convert("RGB")


def st(p):
    im = Image.open(p).convert("RGB")
    h = im.convert("L").histogram()
    t = sum(h)
    return sum(i * c for i, c in enumerate(h)) / t / 255


def cd(a, b):
    ia = Image.open(a).convert("RGB")
    ib = Image.open(b).convert("RGB").resize(ia.size)
    return sum(ImageStat.Stat(ImageChops.difference(ia, ib)).mean) / 3 / 255 * 100


rows = 4
sheet = Image.new("RGB", (PAD * 2 + W * 3 + GAP * 2, TITLE + rows * (W + LAB + GAP) + 470), (22, 23, 26))
d = ImageDraw.Draw(sheet)
d.text((PAD, 14), "BAKERY v5 - ORIGINAL (fixed, textured) vs A v5 vs A v7", font=font(28, True), fill=(240, 240, 242))
d.text((PAD, 56), "Same camera per row. Bottom: material-ID bakes and the corrected colour gate.", font=font(15), fill=(190, 192, 200))
meas = {}
y = TITLE
for view, label in ROWS:
    o = os.path.join(V7, "original-%s.png" % view)
    meas[view] = {}
    for c, (key, head) in enumerate(COLS):
        x = PAD + c * (W + GAP)
        folder = V7 if key in ("original", "v7") else V5
        path = os.path.join(folder, ("original" if key == "original" else "a") + "-%s.png" % view)
        sheet.paste(load(path), (x, y))
        d.rectangle([x, y, x + W - 1, y + W - 1], outline=(70, 72, 78), width=2)
        d.rectangle([x, y + W, x + W, y + W + LAB], fill=(30, 31, 35))
        d.text((x + 8, y + W + 4), "%s - %s" % (head, label), font=font(12, True), fill=(235, 235, 240))
        if key == "original":
            d.text((x + 8, y + W + 28), "lum %.3f" % st(path), font=font(11), fill=(172, 198, 224))
        else:
            m = st(path); cdiff = cd(o, path)
            meas[view][key] = {"mean": round(m, 4), "colour_diff_pct": round(cdiff, 3)}
            d.text((x + 8, y + W + 28), "lum %.3f  dCol %.1f%%" % (m, cdiff), font=font(10), fill=(172, 198, 224))
    y += W + LAB + GAP
# ID row
for c, (p, lab) in enumerate(((os.path.join(OUT, "..", "_provenance", "bakery-proxy-v7", "id-object.png"), "v7 per-object ID"),
                              (os.path.join(OUT, "..", "_provenance", "bakery-proxy-v7", "uv-probe.png"), "v7 UV probe"),
                              (os.path.join(OUT, "bakery-v3-atlas-boxcrop.png"), "v7 atlas box region"))):
    x = PAD + c * (W + GAP)
    sheet.paste(load(p), (x, y))
    d.text((x + 8, y + W + 8), lab, font=font(13, True), fill=(235, 235, 240))
gy = y + W + 44
d.text((PAD, gy), "COLOUR GATE (exact BVH assignment; shares include the glass object; glass excluded)",
       font=font(14, True), fill=(240, 240, 242))
gy += 24
rows5, rows7 = {}, {}
for path, dest in ((r"A:\Zombera\artifacts\prop-bake\_provenance\colour-gate-v5-bvh.log", rows5),
                   (r"A:\Zombera\artifacts\prop-bake\_provenance\colour-gate-v6-bvh2.log", rows7)):
    for line in open(path, encoding="utf-16"):
        if line.startswith("MAT ") and not line.startswith("MAT idx"):
            p = line.split()
            dest[p[1]] = (p[2], float(p[3]), float(p[7]), p[9])
d.text((PAD, gy), "idx material                       share  v5 dE  v5    v6/v7 dE v6/v7", font=font(11), fill=(172, 198, 224))
gy += 18
for i in range(19):
    a, b = rows5.get(str(i)), rows7.get(str(i))
    name = a[0] if a else ""
    d.text((PAD, gy), "%2d %-28s %.3f %6.2f %-4s %7.2f %-4s" % (
        i, name[:28], a[1] if a else 0, a[2] if a else 0, a[3] if a else "?",
        b[2] if b else 0, b[3] if b else "?"), font=font(10), fill=(210, 212, 218))
    gy += 15
sheet.save(os.path.join(OUT, "bakery-v5.png"))
json.dump(meas, open(os.path.join(OUT, "bakery-v4-measurements.json"), "w"), indent=2)
print("SHEET", os.path.join(OUT, "bakery-v5.png"), sheet.size)
print(json.dumps(meas, indent=2))

