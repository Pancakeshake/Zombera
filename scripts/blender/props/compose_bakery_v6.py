import json
import os
from PIL import Image, ImageChops, ImageStat, ImageDraw, ImageFont

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
V5 = os.path.join(OUT, "bakery-v3-v5")
V9 = os.path.join(OUT, "bakery-v3-v9")
W, PAD, GAP, LAB, TITLE = 470, 20, 12, 54, 100
ROWS = [("whole", "WHOLE"), ("goods", "CLOSE-UP GOODS"), ("boxes", "CLOSE-UP BOXES")]
COLS = [("original", "ORIGINAL (fixed+textured)"), ("v5", "A v5"), ("v9", "A v9")]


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


sheet = Image.new("RGB", (PAD * 2 + W * 3 + GAP * 2, TITLE + 4 * (W + LAB + GAP) + 520), (22, 23, 26))
d = ImageDraw.Draw(sheet)
d.text((PAD, 14), "BAKERY v6 - ORIGINAL vs A v5 vs A v9", font=font(28, True), fill=(240, 240, 242))
d.text((PAD, 56), "Per-cluster cage (v9). Bottom: per-object ID, UV probe, visible-colour gate.",
       font=font(15), fill=(190, 192, 200))
meas = {}
y = TITLE
for view, label in ROWS:
    o = os.path.join(V9, "original-%s.png" % view)
    meas[view] = {}
    for c, (key, head) in enumerate(COLS):
        x = PAD + c * (W + GAP)
        folder = V9 if key in ("original", "v9") else V5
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
        (os.path.join(OUT, "..", "_provenance", "bakery-proxy-v7", "id-object.png"), "v8 per-object ID"),
        (os.path.join(OUT, "..", "_provenance", "bakery-proxy-v9", "id-object.png"), "v9 per-object ID"),
        (os.path.join(OUT, "..", "_provenance", "bakery-proxy-v9", "uv-probe.png"), "v9 UV probe"))):
    x = PAD + c * (W + GAP)
    sheet.paste(load(p), (x, y))
    d.text((x + 8, y + W + 8), lab, font=font(13, True), fill=(235, 235, 240))
gy = y + W + 44
d.text((PAD, gy), "VISIBLE-COLOUR GATE (same-material pixels in both ID passes; flat 8 / textured 12)",
       font=font(14, True), fill=(240, 240, 242))
gy += 24
d.text((PAD, gy), "material                       share   v5 worst dE  v5     v9 worst dE  v9", font=font(11), fill=(172, 198, 224))
gy += 18
g5 = json.load(open(os.path.join(OUT, "visible-gate", "v5faces", "gate.json")))
g9 = json.load(open(os.path.join(OUT, "visible-gate", "v9", "gate.json")))
for name in sorted(set(g5) | set(g9)):
    a = g5.get(name); b = g9.get(name)
    wa = max((v["delta_e"] for v in a["views"].values()), default=0) if a else 0
    wb = max((v["delta_e"] for v in b["views"].values()), default=0) if b else 0
    pa = "PASS" if a and all(v["pass"] for v in a["views"].values()) else "FAIL"
    pb = "PASS" if b and all(v["pass"] for v in b["views"].values()) else "FAIL"
    d.text((PAD, gy), "%-28s %5.3f   %7.2f %-5s  %7.2f %-5s" % (
        name[:28], (a or b)["share"], wa, pa, wb, pb), font=font(10), fill=(210, 212, 218))
    gy += 15
sheet.save(os.path.join(OUT, "bakery-v6.png"))
json.dump(meas, open(os.path.join(OUT, "bakery-v6-measurements.json"), "w"), indent=2)
print("SHEET", os.path.join(OUT, "bakery-v6.png"), sheet.size)
print(json.dumps(meas, indent=2))
