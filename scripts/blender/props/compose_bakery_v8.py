import json
import os
from PIL import Image, ImageChops, ImageStat, ImageDraw, ImageFont

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
V5 = os.path.join(OUT, "bakery-v3-v5")
V13 = os.path.join(OUT, "bakery-v3-V13")
W, PAD, GAP, LAB, TITLE = 470, 20, 12, 54, 100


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


rows = [("whole", "WHOLE"), ("goods", "CLOSE-UP GOODS"), ("boxes", "CLOSE-UP BOXES")]
cols = [("original", "ORIGINAL (fixed+textured)"), ("v5", "A v5"), ("V13", "A v13")]
sheet = Image.new("RGB", (PAD * 2 + W * 3 + GAP * 2, TITLE + 4 * (W + LAB + GAP) + 520), (22, 23, 26))
d = ImageDraw.Draw(sheet)
d.text((PAD, 14), "BAKERY v8 - ORIGINAL vs A v5 vs A v13", font=font(28, True), fill=(240, 240, 242))
d.text((PAD, 56), "V13: sharp-edge split + cage max(old, P99+3). Pixelwise visible gate below.",
       font=font(15), fill=(190, 192, 200))
meas = {}
y = TITLE
for view, label in rows:
    o = os.path.join(V13, "original-%s.png" % view)
    meas[view] = {}
    for c, (key, head) in enumerate(cols):
        x = PAD + c * (W + GAP)
        folder = V13 if key in ("original", "V13") else V5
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
for c, (p, lab) in enumerate((
        (os.path.join(OUT, "..", "_provenance", "bakery-proxy-v9", "uv-probe.png"), "v9 UV probe"),
        (os.path.join(OUT, "..", "_provenance", "bakery-proxy-V13", "uv-probe.png"), "V13 UV probe"),
        (os.path.join(OUT, "..", "_provenance", "bakery-proxy-V13", "id-object.png"), "V13 per-object ID"))):
    x = PAD + c * (W + GAP)
    sheet.paste(load(p), (x, y))
    d.text((x + 8, y + W + 8), lab, font=font(13, True), fill=(235, 235, 240))
gy = y + W + 44
d.text((PAD, gy), "PIXELWISE VISIBLE GATE (median dE over same-material pixels; flat 8 / textured 12)",
       font=font(14, True), fill=(240, 240, 242))
gy += 24
d.text((PAD, gy), "material                       share   v5 med  v9 med  V13 med  cabinet/box", font=font(11), fill=(172, 198, 224))
gy += 18
g5 = json.load(open(os.path.join(OUT, "visible-gate", "v5pix", "gate.json")))
g9 = json.load(open(os.path.join(OUT, "visible-gate", "v9pix", "gate.json")))
g12 = json.load(open(os.path.join(OUT, "visible-gate", "V13", "gate.json")))
for name in sorted(set(g5) | set(g9) | set(g12)):
    def med(g):
        v = g.get(name)
        return max((x["median"] for x in v["views"].values()), default=0), all(
            x["pass"] for x in v["views"].values()) if v else False
    m5, p5 = med(g5); m9, p9 = med(g9); m12, p12 = med(g12)
    share = (g12.get(name) or g9.get(name) or g5[name])["share"]
    d.text((PAD, gy), "%-28s %5.3f  %6.2f%s %6.2f%s %6.2f%s" % (
        name[:28], share, m5, "P" if p5 else "F", m9, "P" if p9 else "F",
        m12, "P" if p12 else "F"), font=font(10), fill=(210, 212, 218))
    gy += 15
sheet.save(os.path.join(OUT, "bakery-v8.png"))
json.dump(meas, open(os.path.join(OUT, "bakery-v7-measurements.json"), "w"), indent=2)
print("SHEET", os.path.join(OUT, "bakery-v8.png"), sheet.size)
print(json.dumps(meas, indent=2))

