import json
import os

from PIL import Image, ImageChops, ImageStat, ImageDraw, ImageFont

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
D = os.path.join(OUT, "bakery-v2")
ROWS = [("whole", "WHOLE"), ("game", "GAME (pass-2 framing)"),
        ("goods", "CLOSE-UP GOODS"), ("boxes", "CLOSE-UP BOXES")]
COLS = [("original", "ORIGINAL (fixed)"), ("a", "A BAKED"), ("c", "C HYBRID")]
W = H = 470
PAD, GAP, LABEL, TITLE = 20, 12, 58, 96
LIN = [(c / 255.0 / 12.92) if c / 255.0 <= 0.04045
       else (((c / 255.0 + 0.055) / 1.055) ** 2.4) for c in range(256)]
LUT = [int(round(v * 255)) for v in LIN]


def font(s, b=False):
    return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts",
                                          "arialbd.ttf" if b else "arial.ttf"), s)


def load(path, cell=W):
    im = Image.open(path).convert("RGBA")
    im.thumbnail((cell, cell), Image.LANCZOS)
    bg = Image.new("RGBA", (cell, cell), (140, 145, 153, 255))
    bg.alpha_composite(im, ((cell - im.width) // 2, (cell - im.height) // 2))
    return bg.convert("RGB")


def stats(path):
    im = Image.open(path).convert("RGBA")
    a = im.getchannel("A")
    lum = im.convert("L").point(LUT)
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
    return sum(m) / 3 / 255.0 * 100.0


sheet = Image.new("RGB", (PAD * 2 + W * 3 + GAP * 2,
                           TITLE + PAD + len(ROWS) * (H + LABEL + GAP)), (22, 23, 26))
d = ImageDraw.Draw(sheet)
d.text((PAD, 14), "BAKERY v2 - ORIGINAL (fixed) vs A BAKED vs C HYBRID", font=font(28, True),
       fill=(240, 240, 242))
d.text((PAD, 52), "Same fixed camera per row. Original uses Metallic 0 / roughness floor 0.2.",
       font=font(15), fill=(190, 192, 200))
meas = {}
y = TITLE
for view, label in ROWS:
    meas[view] = {}
    o = os.path.join(D, "original-%s.png" % view)
    mo = stats(o)
    for c, (key, head) in enumerate(COLS):
        x = PAD + c * (W + GAP)
        path = os.path.join(D, "%s-%s.png" % (key, view))
        sheet.paste(load(path), (x, y))
        d.rectangle([x, y, x + W - 1, y + H - 1], outline=(70, 72, 78), width=2)
        d.rectangle([x, y + H, x + W, y + H + LABEL], fill=(30, 31, 35))
        d.text((x + 8, y + H + 4), "%s - %s" % (head, label), font=font(13, True),
               fill=(235, 235, 240))
        if key == "original":
            d.text((x + 8, y + H + 28), "lum %.3f  p05 %.3f  p95 %.3f" % mo,
                   font=font(11), fill=(172, 198, 224))
        else:
            mb, p05, p95 = stats(path)
            cd = cdiff(o, path)
            meas[view][key] = {"mean": round(mb, 4), "p05": round(p05, 4),
                               "p95": round(p95, 4), "colour_diff_pct": round(cd, 3)}
            d.text((x + 8, y + H + 28),
                   "lum %.3f  p05 %.3f  p95 %.3f  dCol %.1f%%" % (mb, p05, p95, cd),
                   font=font(10), fill=(172, 198, 224))
    y += H + LABEL + GAP
sheet.save(os.path.join(OUT, "bakery-v2.png"))
json.dump(meas, open(os.path.join(OUT, "bakery-v2-measurements.json"), "w"), indent=2)
print("SHEET", os.path.join(OUT, "bakery-v2.png"), sheet.size)
print(json.dumps(meas, indent=2))
