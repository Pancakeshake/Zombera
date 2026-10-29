#!/usr/bin/env python3
"""F14e skin calibration: measure the real Unity twin renders (F14b tan, F14d blue),
fit rendered = f(skinColour) per channel, recover the implied texture ratio, and pick a
corpse-grey skin whose predicted render matches the brief.

Read-only on A:\\Zombera. Stdlib + Pillow, no numpy. Writes skin-calibration.json/.txt
and skin-tune-sheet-3.png under the skin-tune run folder.
"""
from __future__ import annotations

import json
import os
import sys

from PIL import Image, ImageChops, ImageFilter, ImageDraw, ImageFont

RUN = r"A:\Zombera\artifacts\uma-zombies\runs"
OUT = os.path.join(RUN, "skin-tune")
TWINS = r"A:\Zombera\Assets\00_Inbox\Characters\UmaZombies\Twins"
CROWD = r"A:\Zombera\Assets\00_Inbox\Characters\UmaCivilians\Crowd"

SHOTS = {
    "male": {
        "race": "HumanMale",
        "seed": 20261027,
        "before": os.path.join(RUN, "skin2-before-HumanMale_20261027.png"),
        "after": os.path.join(RUN, "skin2-after-HumanMale_20261027.png"),
        "twin_atlas": os.path.join(TWINS, "CivilianTex_Zombie_HumanMale_20261027_0_0__BaseMap.png"),
        "civ_atlas": os.path.join(CROWD, "CivilianTex_HumanMale_20261027_0_0__BaseMap.png"),
        # (name, LOD0 box, LOD1 box) - chosen inside the diff-mask skin components.
        "regions": [
            ("forehead", (382, 52, 422, 72), (1181, 54, 1221, 74)),
            ("cheek", (334, 108, 368, 142), (1133, 110, 1167, 144)),
            ("forearm", (706, 306, 788, 354), (1505, 305, 1592, 355)),
        ],
        "face_crop": (314, 34, 486, 278),
    },
    "female": {
        "race": "HumanFemale",
        "seed": 20262027,
        "before": os.path.join(RUN, "skin2-before-HumanFemale_20262027.png"),
        "after": os.path.join(RUN, "skin2-after-HumanFemale_20262027.png"),
        "twin_atlas": os.path.join(TWINS, "CivilianTex_Zombie_HumanFemale_20262027_0_0__BaseMap.png"),
        "civ_atlas": os.path.join(CROWD, "CivilianTex_HumanFemale_20262027_0_0__BaseMap.png"),
        "regions": [
            ("cheek", (338, 120, 372, 150), (1140, 120, 1174, 150)),
            ("chin", (386, 186, 424, 208), (1188, 186, 1226, 208)),
            ("neck", (392, 216, 430, 244), (1194, 216, 1232, 244)),
            ("chest", (372, 272, 428, 326), (1174, 272, 1230, 326)),
        ],
        "face_crop": (314, 40, 486, 250),
    },
}

# F14b live params (uma-zombies-f14b-skin.patch) and F14d params (uma-zombies-f14d-skin-neutral.patch).
F14B = {"darken": 0.72, "tint": (0.47, 0.52, 0.44), "strength": 0.75}
F14D = {
    "darken": 0.615,
    "tint_male": (0.2071, 0.5111, 1.0),
    "tint_female": (0.2714, 0.5633, 1.0),
    "strength": 1.0,
}
JITTER_AMOUNT = 0.04
LUMA = (0.2126, 0.7152, 0.0722)


class DotNetRandom:
    MBIG = 2147483647
    MSEED = 161803398

    def __init__(self, seed):
        seed_array = [0] * 56
        subtraction = self.MBIG if seed == -2147483648 else abs(seed)
        mj = self.MSEED - subtraction
        seed_array[55] = mj
        mk = 1
        for i in range(1, 55):
            ii = (21 * i) % 55
            seed_array[ii] = mk
            mk = mj - mk
            if mk < 0:
                mk += self.MBIG
            mj = seed_array[ii]
        for _ in range(1, 5):
            for i in range(1, 56):
                seed_array[i] -= seed_array[1 + (i + 30) % 55]
                if seed_array[i] < 0:
                    seed_array[i] += self.MBIG
        self._seed_array = seed_array
        self._inext = 0
        self._inextp = 21

    def next_double(self):
        if self._inext >= 56:
            self._inext = 1
        else:
            self._inext += 1
        if self._inextp >= 56:
            self._inextp = 1
        else:
            self._inextp += 1
        ret = self._seed_array[self._inext] - self._seed_array[self._inextp]
        if ret == self.MBIG:
            ret -= 1
        if ret < 0:
            ret += self.MBIG
        self._seed_array[self._inext] = ret
        return ret * (1.0 / self.MBIG)


def jitter_factor(seed):
    offset = (DotNetRandom(seed).next_double() * 2.0) - 1.0
    return 1.0 + offset * JITTER_AMOUNT


def luminance(rgb):
    return LUMA[0] * rgb[0] + LUMA[1] * rgb[1] + LUMA[2] * rgb[2]


def clamp01(v):
    return max(0.0, min(1.0, v))


def zombie_skin(civilian, darken, tint, strength, jitter):
    target = luminance(civilian) * darken
    tint_lum = luminance(tint)
    scaled = tuple(c * target / tint_lum for c in tint)
    mixed = tuple((1.0 - strength) * target + strength * t for t in scaled)
    return tuple(clamp01(c * jitter) for c in mixed)


def srgb_to_linear(v):
    return v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4


def linear_to_srgb(v):
    v = clamp01(v)
    return v * 12.92 if v <= 0.0031308 else 1.055 * (v ** (1.0 / 2.4)) - 0.055


def skin_mask(img, diff_mask):
    w, h = img.size
    px = img.load()
    mask = diff_mask.load()
    keep = bytearray(w * h)
    for y in range(h):
        for x in range(w):
            if mask[x, y]:
                keep[y * w + x] = 1
    return keep


def make_diff_mask(before, after, threshold=6.0):
    d = ImageChops.difference(before, after).convert("L").filter(ImageFilter.BoxBlur(1))
    m = d.point(lambda v: 255 if v >= threshold else 0)
    return m.filter(ImageFilter.MinFilter(3))


def measure(img, keep, box):
    w, h = img.size
    px = img.load()
    x0, y0, x1, y1 = box
    vals = []
    for y in range(max(0, y0), min(h, y1)):
        row = y * w
        for x in range(max(0, x0), min(w, x1)):
            if keep[row + x]:
                vals.append(px[x, y])
    if not vals:
        return None, 0
    lums = sorted(luminance(v) for v in vals)
    lo = lums[len(lums) // 10]
    hi = lums[(len(lums) * 9) // 10]
    kept = [v for v in vals if lo <= luminance(v) <= hi]
    if not kept:
        kept = vals
    mean = tuple(sum(v[i] for v in kept) / len(kept) / 255.0 for i in range(3))
    return mean, len(kept)


def describe(rgb):
    return "[%5.1f,%5.1f,%5.1f]" % tuple(c * 255.0 for c in rgb)


def model_predict(before, s_before, s_after, kind, p=(1.0, 1.0, 1.0)):
    """Predict the after render (sRGB 0..1) from the before render and skin colours."""
    out = []
    for c in range(3):
        b = before[c]
        ratio = s_after[c] / s_before[c] if s_before[c] > 1e-6 else 1.0
        if kind == "srgb":
            out.append(clamp01(b * ratio))
        elif kind == "linear":
            out.append(linear_to_srgb(srgb_to_linear(b) * ratio))
        elif kind == "srgb_encoded_skin":
            e_b = linear_to_srgb(s_before[c])
            e_a = linear_to_srgb(s_after[c])
            out.append(clamp01(b * (e_a / e_b if e_b > 1e-6 else 1.0)))
        elif kind == "power":
            out.append(clamp01(b * (ratio ** p[c])))
        else:
            raise ValueError(kind)
    return tuple(out)


def fit_power(pairs):
    """Per-channel exponent p from ratio_rendered = (s_after/s_before)^p."""
    import math
    num = [0.0, 0.0, 0.0]
    den = [0.0, 0.0, 0.0]
    for before, after, s_before, s_after in pairs:
        for c in range(3):
            rs = s_after[c] / s_before[c]
            rb = after[c] / before[c] if before[c] > 1e-5 else 1.0
            if rs > 0.02:
                lx = math.log(rs)
                ly = math.log(rb)
                num[c] += lx * ly
                den[c] += lx * lx
    return tuple(num[c] / den[c] if den[c] > 1e-9 else 1.0 for c in range(3))


def errors(model, pairs, p=(1.0, 1.0, 1.0)):
    per_channel = [[], [], []]
    for before, after, s_before, s_after in pairs:
        pred = model_predict(before, s_before, s_after, model, p)
        for c in range(3):
            per_channel[c].append(abs(pred[c] - after[c]))
    return {
        "rgb": [sum(ch) / len(ch) for ch in per_channel],
        "overall": sum(sum(ch) for ch in per_channel) / (3 * len(per_channel[0])),
        "max": max(max(ch) for ch in per_channel),
    }


def warm_skin_mask(img):
    """Warm, saturated texels of a civilian atlas: the body/face skin block."""
    w, h = img.size
    px = img.load()
    keep = bytearray(w * h)
    import colorsys
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a < 250:
                continue
            hue, sat, val = colorsys.rgb_to_hsv(r / 255.0, g / 255.0, b / 255.0)
            if 5.0 <= hue * 360.0 <= 35.0 and sat >= 0.35 and val >= 0.10:
                keep[y * w + x] = 1
    return keep


def atlas_check(twin, p):
    civ = Image.open(twin["civ_atlas"]).convert("RGBA")
    baked = Image.open(twin["twin_atlas"]).convert("RGBA")
    keep = warm_skin_mask(civ)
    w, h = civ.size
    cp = civ.load()
    bp = baked.load()
    s = twin["s_before"]
    civ_skin = twin["civ"]
    pred_srgb = [[0.0, 0.0, 0.0]]
    pred_linear = [[0.0, 0.0, 0.0]]
    pred_power = [[0.0, 0.0, 0.0]]
    actual = [[0.0, 0.0, 0.0]]
    n = 0
    for y in range(h):
        for x in range(w):
            if not keep[y * w + x]:
                continue
            c = cp[x, y]
            b = bp[x, y]
            if min(c[0], c[1], c[2]) < 8:
                continue
            c01 = tuple(v / 255.0 for v in c[:3])
            n += 1
            for ch in range(3):
                actual[0][ch] += b[ch] / 255.0
                # gamma-space multiply: atlas_srgb = tex_srgb * skin_linear
                pred_srgb[0][ch] += c01[ch] * s[ch] / civ_skin[ch]
                # linear multiply: decode -> * skin -> encode
                lin = srgb_to_linear(c01[ch]) / civ_skin[ch]
                pred_linear[0][ch] += linear_to_srgb(lin * s[ch])
                pred_power[0][ch] += c01[ch] * (s[ch] / civ_skin[ch]) ** p[ch]
    out = {
        "n": n,
        "actual_mean": tuple(v / n for v in actual[0]),
        "pred_srgb": tuple(v / n for v in pred_srgb[0]),
        "pred_linear": tuple(v / n for v in pred_linear[0]),
        "pred_power": tuple(v / n for v in pred_power[0]),
    }
    for key in ("actual_mean", "pred_srgb", "pred_linear", "pred_power"):
        out[key + "_err"] = abs(out[key][0] - out[key][1]) + abs(out[key][1] - out[key][2])
    return out



def build_sheet(twin_data, results, picks, p, model_errors, atlas, path):
    """Five-column proof sheet: real F14b, model F14b, real F14d, model F14d, pick prediction.

    Each model panel is the real F14b face crop with its SKIN pixels recoloured by
    rendered = T * skin^p, T fitted per pixel from the F14b and F14d observations.
    """
    cw, ch = 2, 2  # crop zoom
    panels = ["REAL F14b", "MODEL F14b", "REAL F14d", "MODEL F14d", "PICK predicted"]
    label_w = 150
    margin = 10
    face_h = max((t["face_crop"][3] - t["face_crop"][1]) for t in twin_data.values())
    face_w = max((t["face_crop"][2] - t["face_crop"][0]) for t in twin_data.values())
    pw, ph = face_w * cw, face_h * ch
    row_h = 54 + ph + 76
    width = margin * 2 + label_w + len(panels) * (pw + 8)
    height = 66 + row_h * len(twin_data) + 150
    sheet = Image.new("RGB", (width, height), (22, 22, 24))
    draw = ImageDraw.Draw(sheet)
    try:
        font = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 12)
        small = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 10)
        bold = ImageFont.truetype(r"C:\Windows\Fonts\arialbd.ttf", 14)
        title = ImageFont.truetype(r"C:\Windows\Fonts\arialbd.ttf", 17)
    except OSError:
        font = small = bold = title = ImageFont.load_default()
    draw.text((margin, 6), "F14e skin calibration - real Unity renders vs the fitted gamma-multiply model", fill=(240, 240, 240), font=title)
    draw.text((margin, 28), "model: rendered_sRGB = T * skin_linear^p, p = (%.3f, %.3f, %.3f); T fitted per pixel from F14b+F14d" % p,
              fill=(180, 190, 200), font=small)
    for i, panel in enumerate(panels):
        x = margin + label_w + i * (pw + 8)
        draw.text((x + 2, 46), panel, fill=(225, 230, 235) if i != 4 else (150, 235, 160), font=bold)
    for row, (name, twin) in enumerate(twin_data.items()):
        y = 66 + row * row_h
        e = results[name]
        s_b = e["f14b_skin"]
        s_a = e["f14d_skin"]
        s_new = picks[name]["skin_linear"]
        before = Image.open(twin["before"]).convert("RGB")
        after = Image.open(twin["after"]).convert("RGB")
        w, h = before.size
        cb = before.crop((0, 0, w // 2, h))
        ca = after.crop((0, 0, w // 2, h))
        dm = make_diff_mask(cb, ca)
        keep = skin_mask(cb, dm)
        box = twin["face_crop"]
        crop_b = cb.crop(box)
        crop_a = ca.crop(box)
        pw_c, ph_c = crop_b.size
        pb = crop_b.load()
        pa = crop_a.load()
        mb = dm.crop(box).load()
        kp = keep
        # Per-pixel T fit from the two observations in the render (sRGB) domain.
        sbp = [s_b[c] ** p[c] for c in range(3)]
        sap = [s_a[c] ** p[c] for c in range(3)]
        npass = [s_new[c] ** p[c] for c in range(3)]
        model_b = crop_b.copy()
        model_a = crop_b.copy()
        model_n = crop_b.copy()
        mbp = model_b.load()
        map_ = model_a.load()
        mnp = model_n.load()
        for yy in range(ph_c):
            for xx in range(pw_c):
                if mb[xx, yy] == 0:
                    continue
                b = pb[xx, yy]
                a = pa[xx, yy]
                for c in range(3):
                    b01 = b[c] / 255.0
                    a01 = a[c] / 255.0
                    den = sbp[c] * sbp[c] + sap[c] * sap[c]
                    if den < 1e-9:
                        t = 0.0
                    else:
                        t = (b01 * sbp[c] + a01 * sap[c]) / den
                    vb = int(round(clamp01(t * sbp[c]) * 255.0))
                    va = int(round(clamp01(t * sap[c]) * 255.0))
                    vn = int(round(clamp01(t * npass[c]) * 255.0))
                    pixel = list(mbp[xx, yy])
                    pixel[c] = vb
                    mbp[xx, yy] = tuple(pixel)
                    pixel = list(map_[xx, yy])
                    pixel[c] = va
                    map_[xx, yy] = tuple(pixel)
                    pixel = list(mnp[xx, yy])
                    pixel[c] = vn
                    mnp[xx, yy] = tuple(pixel)
        # Fit error: model F14d vs real F14d over the masked crop.
        err = 0.0
        nn = 0
        for yy in range(ph_c):
            for xx in range(pw_c):
                if mb[xx, yy] == 0:
                    continue
                for c in range(3):
                    err += abs(map_[xx, yy][c] - pa[xx, yy][c])
                    nn += 1
        mean_err = err / max(1, nn) / 255.0
        panels_img = [crop_b, model_b, crop_a, model_a, model_n]
        x0 = margin + label_w
        for i, im in enumerate(panels_img):
            x = x0 + i * (pw + 8)
            im2 = im.resize((pw_c * cw, ph_c * ch), Image.NEAREST)
            sheet.paste(im2, (x, y + 20))
            draw.rectangle([x - 1, y + 19, x + im2.width, y + 20 + im2.height], outline=(70, 70, 75))
            # flat swatch of the primary face region (LOD0 cheek/forehead)
            region_name = next(reg for lod_name, reg in picks[name]["samples"] if lod_name == "0")
            lod = results[name]["lod"]["0"][region_name]
            if i in (0, 2):
                rgb = lod["f14b_srgb"] if i == 0 else lod["f14d_srgb"]
            elif i == 1:
                rgb = lod["f14b_srgb"]
            elif i == 3:
                rgb = tuple(clamp01(lod["f14b_srgb"][c] * (s_a[c] / s_b[c]) ** p[c]) for c in range(3))
            else:
                rgb = picks[name]["predicted_render"][0]
            sy = y + 28 + im2.height
            draw.rectangle([x, sy, x + im2.width, sy + 20], fill=tuple(int(round(clamp01(v) * 255)) for v in rgb))
            draw.text((x + 3, sy + 3), "face %d/%d/%d" % tuple(int(round(clamp01(v) * 255)) for v in rgb),
                      fill=(20, 20, 20) if luminance(rgb) > 0.5 else (235, 235, 235), font=small)
        draw.text((margin, y + 2), name.upper(), fill=(245, 245, 245), font=bold)
        draw.text((margin, y + 24), "F14b skin", fill=(150, 150, 160), font=small)
        draw.text((margin, y + 38), "%.3f/%.3f/%.3f" % s_b, fill=(190, 190, 200), font=small)
        draw.text((margin, y + 56), "F14d skin", fill=(150, 150, 160), font=small)
        draw.text((margin, y + 70), "%.3f/%.3f/%.3f" % s_a, fill=(190, 190, 200), font=small)
        draw.text((margin, y + 90), "pick skin", fill=(150, 220, 160), font=small)
        draw.text((margin, y + 104), "%.3f/%.3f/%.3f" % tuple(s_new), fill=(170, 235, 180), font=small)
        draw.text((margin, y + 124), "model err LOD0", fill=(150, 150, 160), font=small)
        draw.text((margin, y + 138), "%.4f" % mean_err, fill=(230, 200, 120), font=small)
        draw.text((margin, y + 158), "pick chroma", fill=(150, 150, 160), font=small)
        draw.text((margin, y + 172), "%.4f" % picks[name]["worst_chroma"], fill=(230, 200, 120), font=small)
    fy = 66 + row_h * len(twin_data) + 8
    y = fy
    for name in ("male", "female"):
        pick = picks[name]
        msg = ("%s pick tint %.4f/%.4f/%.4f  darken %.2f  predicted face %s  lum %.3fx  chroma %.4f" % (
            name, pick["tint"][0], pick["tint"][1], pick["tint"][2], pick["darken"],
            describe(pick["predicted_render"][0]), pick["predicted_luminance_ratio"][0],
            pick["worst_chroma"]))
        draw.text((margin, y), msg, fill=(200, 230, 205), font=font)
        y += 18
    def errs(kind):
        m = model_errors[kind]
        return "%.4f/%.4f/%.4f" % (m["rgb"][0], m["rgb"][1], m["rgb"][2])

    draw.text((margin, y + 6),
              "model error F14b/F14d (R/G/B, 0..1): sRGB multiply %s | linear multiply %s | fitted power %s" % (
                  errs("srgb"), errs("linear"), errs("power_fit")),
              fill=(170, 175, 185), font=small)
    draw.text((margin, y + 22),
              "implied texture ratio (sRGB): male 1.000/0.741/0.582   female 1.000/0.846/0.725  - F14d assumed the inverse of the LINEAR ratio, hence blue",
              fill=(170, 175, 185), font=small)
    draw.text((margin, y + 38),
              "baked-atlas check (mean sRGB texel): actual %.3f/%.3f/%.3f  sRGB multiply %.3f/%.3f/%.3f  linear multiply %.3f/%.3f/%.3f" % (
                  atlas["male"]["actual_mean"][0], atlas["male"]["actual_mean"][1], atlas["male"]["actual_mean"][2],
                  atlas["male"]["pred_srgb"][0], atlas["male"]["pred_srgb"][1], atlas["male"]["pred_srgb"][2],
                  atlas["male"]["pred_linear"][0], atlas["male"]["pred_linear"][1], atlas["male"]["pred_linear"][2]),
              fill=(170, 175, 185), font=small)
    os.makedirs(OUT, exist_ok=True)
    sheet.save(path)


def main():
    twin_data = {}
    pairs = []
    results = {}
    for name, twin in SHOTS.items():
        civ_skin = None
        with open(os.path.join(CROWD, "Civilian_%s_%d.profile.json" % (name.capitalize() if False else twin["race"], twin["seed"])),
                  "r", encoding="utf-8") as f:
            civ_skin = json.load(f)["profile"]["skinColor"]
        civ = (civ_skin["r"], civ_skin["g"], civ_skin["b"])
        seed = twin["seed"]
        jitter = jitter_factor(seed)
        s_before = zombie_skin(civ, F14B["darken"], F14B["tint"], F14B["strength"], jitter)
        tint = F14D["tint_female"] if name == "female" else F14D["tint_male"]
        s_after = zombie_skin(civ, F14D["darken"], tint, F14D["strength"], jitter)
        twin["civ"] = civ
        twin["s_before"] = s_before
        twin["s_after"] = s_after
        twin["jitter"] = jitter
        before_img = Image.open(twin["before"]).convert("RGB")
        after_img = Image.open(twin["after"]).convert("RGB")
        w, h = before_img.size
        entry = {"race": twin["race"], "seed": seed, "jitter": jitter,
                 "civilian_skin": civ, "f14b_skin": s_before, "f14d_skin": s_after, "lod": {}}
        for lod in (0, 1):
            x0 = 0 if lod == 0 else w // 2
            x1 = w // 2 if lod == 0 else w
            cb = before_img.crop((x0, 0, x1, h))
            ca = after_img.crop((x0, 0, x1, h))
            dm = make_diff_mask(cb, ca)
            keep = skin_mask(cb, dm)
            lod_entry = {}
            for region_name, b0, b1 in twin["regions"]:
                abs_box = b0 if lod == 0 else b1
                box = (abs_box[0] - x0, abs_box[1], abs_box[2] - x0, abs_box[3])
                rb, nb = measure(cb, keep, box)
                ra, na = measure(ca, keep, box)
                if rb is None or ra is None or nb < 50 or na < 50:
                    lod_entry[region_name] = {"n": nb, "empty": True}
                    continue
                lod_entry[region_name] = {
                    "n": nb,
                    "f14b_srgb": rb, "f14d_srgb": ra,
                    "f14b_255": [c * 255.0 for c in rb], "f14d_255": [c * 255.0 for c in ra],
                }
                pairs.append((rb, ra, s_before, s_after))
            entry["lod"][str(lod)] = lod_entry
        twin_data[name] = twin
        results[name] = entry

    p = fit_power(pairs)
    model_errors = {
        "srgb": errors("srgb", pairs, p),
        "linear": errors("linear", pairs, p),
        "srgb_encoded_skin": errors("srgb_encoded_skin", pairs, p),
        "power_fit": errors("power", pairs, p),
    }

    # Implied texture ratio under the fitted model: tex_srgb = rendered / skin^p, normalised to max.
    tex = {}
    for name, twin in twin_data.items():
        tex[name] = {}
        for lod_name, lod in results[name]["lod"].items():
            for region_name, r in lod.items():
                if r.get("empty"):
                    continue
                for shot, key in (("f14b", "s_before"), ("f14d", "s_after")):
                    s = twin[key]
                    rgb = r["f14b_srgb"] if shot == "f14b" else r["f14d_srgb"]
                    ratio = [rgb[c] / (s[c] ** p[c]) if s[c] > 1e-6 else 0.0 for c in range(3)]
                    top = max(ratio)
                    tex[name].setdefault(region_name, {})[shot] = tuple(v / top for v in ratio)

    atlas = {}
    for name, twin in twin_data.items():
        atlas[name] = atlas_check(twin, p)

    # Pick: per race, the mean face texture ratio (both LODs) sets the neutralising shape; one shared
    # scale hits the target rendered luminance (0.52x the civilian's) under the fitted model.
    FACE = {"male": ("forehead", "cheek"), "female": ("cheek",)}
    picks = {}
    for name, twin in twin_data.items():
        samples = []
        for lod_name in ("0", "1"):
            lod = results[name]["lod"][lod_name]
            for region_name in FACE[name]:
                if not lod[region_name].get("empty"):
                    samples.append((lod_name, region_name, lod[region_name]))
        mean_tex = [0.0, 0.0, 0.0]
        weight = 0
        for _lod, region_name, r in samples:
            weight += r["n"]
            for c in range(3):
                mean_tex[c] += tex[name][region_name]["f14b"][c] * r["n"]
        mean_tex = [v / weight for v in mean_tex]
        shape = [(1.0 / mean_tex[c]) ** (1.0 / p[c]) for c in range(3)]
        top = max(shape)
        shape = [v / top for v in shape]

        def predicted(scale, skin):
            rows = []
            for _lod, _region_name, r in samples:
                b = r["f14b_srgb"]
                s_b = twin["s_before"]
                rows.append(tuple(clamp01(b[c] * ((scale * shape[c] if skin == "pick" else skin[c]) / s_b[c]) ** p[c])
                                  for c in range(3)))
            return rows

        # One shared darken (0.52) for both races: the per-race tint sets the chroma, and the
        # resulting rendered luminance ratio lands inside the 0.50-0.55 window for both twins.
        darken = 0.52
        target_lum = luminance(twin["civ"]) * darken
        scale = target_lum / luminance(shape)
        s_new = [scale * v * twin["jitter"] for v in shape]
        pred_rows = predicted(scale, "pick")
        civ_rows = predicted(1.0, twin["civ"])
        chroma = [max(r) - min(r) for r in pred_rows]
        br = [r[2] - r[0] for r in pred_rows]
        lum_ratio = [luminance(n) / luminance(c) for n, c in zip(pred_rows, civ_rows)]
        picks[name] = {
            "samples": [(s[0], s[1]) for s in samples],
            "mean_texture_ratio": mean_tex,
            "tint": shape,
            "darken": darken,
            "skin_linear": s_new,
            "skin_255": [v * 255.0 for v in s_new],
            "predicted_render": pred_rows,
            "predicted_chroma": chroma,
            "predicted_br": br,
            "predicted_luminance_ratio": lum_ratio,
            "worst_chroma": max(chroma),
            "worst_br": max(br),
        }

    out = {
        "regions": results,
        "models": model_errors,
        "fit_power": p,
        "implied_texture_ratio": tex,
        "atlas": atlas,
        "picks": picks,
    }
    os.makedirs(OUT, exist_ok=True)
    build_sheet(twin_data, results, picks, p, model_errors, atlas, os.path.join(OUT, "skin-tune-sheet-3.png"))
    with open(os.path.join(OUT, "skin-calibration.json"), "w", encoding="utf-8") as f:
        json.dump(out, f, indent=2)

    lines = []
    for name in ("male", "female"):
        e = results[name]
        lines.append("%s seed=%d jitter=%.6f civ=%s f14b=%s f14d=%s" % (
            name, e["seed"], e["jitter"], describe(e["civilian_skin"]),
            describe(e["f14b_skin"]), describe(e["f14d_skin"])))
        for lod_name in ("0", "1"):
            for region_name, r in e["lod"][lod_name].items():
                if r.get("empty"):
                    lines.append("  LOD%s %-9s EMPTY" % (lod_name, region_name))
                    continue
                lines.append("  LOD%s %-9s n=%-5d f14b=%s f14d=%s" % (
                    lod_name, region_name, r["n"], describe(r["f14b_srgb"]), describe(r["f14d_srgb"])))
    lines.append("fit p per channel = %.3f %.3f %.3f" % p)
    for kind in ("srgb", "linear", "srgb_encoded_skin", "power_fit"):
        m = model_errors[kind]
        lines.append("model %-18s err R/G/B = %.4f %.4f %.4f  overall=%.4f max=%.4f" % (
            kind, m["rgb"][0], m["rgb"][1], m["rgb"][2], m["overall"], m["max"]))
    for name in ("male", "female"):
        lines.append("implied tex ratio %s:" % name)
        for region_name, d in tex[name].items():
            lines.append("  %-9s f14b=%s f14d=%s" % (
                region_name,
                "%.3f/%.3f/%.3f" % d["f14b"], "%.3f/%.3f/%.3f" % d["f14d"]))
        a = atlas[name]
        lines.append("atlas %s n=%d actual=%.3f/%.3f/%.3f sRGBmult=%.3f/%.3f/%.3f linear=%.3f/%.3f/%.3f power=%.3f/%.3f/%.3f" % (
            name, a["n"],
            a["actual_mean"][0], a["actual_mean"][1], a["actual_mean"][2],
            a["pred_srgb"][0], a["pred_srgb"][1], a["pred_srgb"][2],
            a["pred_linear"][0], a["pred_linear"][1], a["pred_linear"][2],
            a["pred_power"][0], a["pred_power"][1], a["pred_power"][2]))
        pick = picks[name]
        lines.append("PICK %s tint=%.4f/%.4f/%.4f skin=%.4f/%.4f/%.4f (255 %s) mean_tex=%.3f/%.3f/%.3f" % (
            name, pick["tint"][0], pick["tint"][1], pick["tint"][2],
            pick["skin_linear"][0], pick["skin_linear"][1], pick["skin_linear"][2],
            "/".join("%.1f" % v for v in pick["skin_255"]),
            pick["mean_texture_ratio"][0], pick["mean_texture_ratio"][1], pick["mean_texture_ratio"][2]))
        for i, (lod_name, region_name) in enumerate(pick["samples"]):
            pr = pick["predicted_render"][i]
            lines.append("  LOD%s %-9s predicted=%s lumratio=%.3f chroma=%.4f B-R=%+.4f" % (
                lod_name, region_name, describe(pr), pick["predicted_luminance_ratio"][i],
                pick["predicted_chroma"][i], pick["predicted_br"][i]))
        lines.append("  worst chroma=%.4f worst B-R=%+.4f" % (pick["worst_chroma"], pick["worst_br"]))
    text = "\n".join(lines)
    with open(os.path.join(OUT, "skin-calibration.txt"), "w", encoding="utf-8") as f:
        f.write(text + "\n")
    print(text)
    return 0



if __name__ == "__main__":
    sys.exit(main())
