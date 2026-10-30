"""Measure shared-render luminance and colour difference."""
import json
import os

from PIL import Image, ImageChops, ImageStat

OUT = r"A:\Zombera\artifacts\prop-bake\_sharedmat"
PROPS = ["TwinHeadStreetLamp", "AngledHeadTrafficLight", "FrontFacingTrafficLight",
         "BusStopShelter", "CurvedSlatReceptionDesk", "WoodSlatReceptionDesk",
         "RoundReceptionCounter", "WoodDoorSideboard", "TieredMetalShelf", "AtmMachine"]
LIN = [(c / 255.0 / 12.92) if c / 255.0 <= 0.04045
       else (((c / 255.0 + 0.055) / 1.055) ** 2.4) for c in range(256)]
LUT = [int(round(v * 255)) for v in LIN]


def stats(path):
    im = Image.open(path).convert("RGBA")
    a = im.getchannel("A").point(lambda v: 255 if v > 127 else 0)
    lum = im.convert("L").point(LUT)
    hist = lum.histogram(mask=a)
    total = sum(hist)
    mean = sum(v * c for v, c in enumerate(hist)) / max(1, total) / 255.0
    cum = 0
    p05 = p95 = 0
    for v, c in enumerate(hist):
        cum += c
        if cum >= 0.05 * total and not p05:
            p05 = v
        if cum >= 0.95 * total and not p95:
            p95 = v
            break
    return im, {"mean": round(mean, 5), "p05": round(p05 / 255.0, 5),
                "p95": round(p95 / 255.0, 5), "mask_px": total}


def diff(a, b):
    aa = Image.open(a).convert("RGB")
    bb = Image.open(b).convert("RGB").resize(aa.size)
    m = ImageStat.Stat(ImageChops.difference(aa, bb)).mean
    return round(sum(m) / 3 / 255.0 * 100.0, 3)


def main():
    out = {"props": {}, "bakery": {}}
    for p in PROPS:
        o = os.path.join(OUT, p, "original.png")
        s = os.path.join(OUT, p, "shared.png")
        if not os.path.isfile(o) or not os.path.isfile(s):
            continue
        _, so = stats(o)
        _, ss = stats(s)
        out["props"][p] = {"original": so, "shared": ss,
                           "colour_diff_pct": diff(o, s)}
    d = os.path.join(OUT, "bakery")
    for view in ("whole", "game", "closeup"):
        o = os.path.join(d, "original-%s.png" % view)
        if not os.path.isfile(o):
            continue
        _, so = stats(o)
        out["bakery"][view] = {"original": so}
        for v in ("a", "b", "c"):
            path = os.path.join(d, "%s-%s.png" % (v, view))
            if os.path.isfile(path):
                _, sv = stats(path)
                out["bakery"][view][v] = {"stats": sv, "colour_diff_pct": diff(o, path)}
    json.dump(out, open(os.path.join(OUT, "measurements.json"), "w", encoding="utf-8"),
              indent=2)
    for p, r in out["props"].items():
        print("%-28s lum %.4f->%.4f diff %.2f%% p05 %.3f/%.3f p95 %.3f/%.3f" % (
            p, r["original"]["mean"], r["shared"]["mean"], r["colour_diff_pct"],
            r["original"]["p05"], r["shared"]["p05"],
            r["original"]["p95"], r["shared"]["p95"]))


main()
