"""Build one diagnostic.png explaining every gate for a baked prop.

Run with a Python that has numpy + PIL (the bundled Blender Python is fine):
  <blender>/5.1/python/bin/python.exe pb_diagnostic.py --dir <work>
"""
import argparse
import colorsys
import json
import math
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont, ImageOps

W, H = 450, 338
IDW, IDH = 225, 169
PAD = 14
BG = (22, 23, 26)
PANEL = (34, 36, 42)
FG = (232, 234, 238)
DIM = (160, 166, 174)
GREEN = (110, 220, 140)
RED = (240, 110, 110)
AMBER = (240, 190, 90)


def font(sz, bold=False):
    name = "arialbd.ttf" if bold else "arial.ttf"
    return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", name), sz)


def mono(sz):
    try:
        return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", "consola.ttf"), sz)
    except OSError:
        return font(sz)


# ---------------------------------------------------------------- colour maths
def srgb_to_lin(a):
    return np.where(a <= 0.04045, a / 12.92, ((a + 0.055) / 1.055) ** 2.4)


def lab(rgb):
    c = srgb_to_lin(np.clip(rgb, 0.0, 1.0))
    r, g, b = c[..., 0], c[..., 1], c[..., 2]
    x = (r * .4124 + g * .3576 + b * .1805) / .95047
    y = r * .2126 + g * .7152 + b * .0722
    z = (r * .0193 + g * .1192 + b * .9505) / 1.08883
    fx = np.where(x > .008856, np.cbrt(np.maximum(x, 0)), 7.787 * x + 16 / 116)
    fy = np.where(y > .008856, np.cbrt(np.maximum(y, 0)), 7.787 * y + 16 / 116)
    fz = np.where(z > .008856, np.cbrt(np.maximum(z, 0)), 7.787 * z + 16 / 116)
    return np.stack([116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)], axis=-1)


def de2000(lab1, lab2):
    L1, a1, b1 = lab1[..., 0], lab1[..., 1], lab1[..., 2]
    L2, a2, b2 = lab2[..., 0], lab2[..., 1], lab2[..., 2]
    C1, C2 = np.hypot(a1, b1), np.hypot(a2, b2)
    Cb = (C1 + C2) / 2
    Cb7 = Cb ** 7
    G = .5 * (1 - np.sqrt(Cb7 / (Cb7 + 25 ** 7)))
    A1, A2 = a1 * (1 + G), a2 * (1 + G)
    C1p, C2p = np.hypot(A1, b1), np.hypot(A2, b2)
    h1 = np.degrees(np.arctan2(b1, A1)) % 360
    h2 = np.degrees(np.arctan2(b2, A2)) % 360
    dL, dC = L2 - L1, C2p - C1p
    dh = h2 - h1
    dh = np.where(dh > 180, dh - 360, dh)
    dh = np.where(dh < -180, dh + 360, dh)
    dh = np.where(C1p * C2p == 0, 0, dh)
    dH = 2 * np.sqrt(C1p * C2p) * np.sin(np.radians(dh / 2))
    Lp, Cp = (L1 + L2) / 2, (C1p + C2p) / 2
    hp = (h1 + h2) / 2
    wrap = (C1p * C2p != 0) & (np.abs(h1 - h2) > 180)
    hp = np.where(wrap & (h1 + h2 < 360), (h1 + h2 + 360) / 2, hp)
    hp = np.where(wrap & (h1 + h2 >= 360), (h1 + h2 - 360) / 2, hp)
    T = (1 - .17 * np.cos(np.radians(hp - 30)) + .24 * np.cos(np.radians(2 * hp))
         + .32 * np.cos(np.radians(3 * hp + 6)) - .20 * np.cos(np.radians(4 * hp - 63)))
    th = 30 * np.exp(-(((hp - 275) / 25) ** 2))
    Cp7 = Cp ** 7
    Rc = 2 * np.sqrt(Cp7 / (Cp7 + 25 ** 7))
    Sl = 1 + .015 * (Lp - 50) ** 2 / np.sqrt(20 + (Lp - 50) ** 2)
    Sc, Sh = 1 + .045 * Cp, 1 + .015 * Cp * T
    t1, t2, t3 = dL / Sl, dC / Sc, dH / Sh
    return np.sqrt(np.maximum(t1 * t1 + t2 * t2 + t3 * t3
                              - np.sin(np.radians(2 * th)) * Rc * t2 * t3, 0))


def heat_colour(d):
    """blue -> cyan -> green -> yellow -> red for 0..30 dE."""
    t = np.clip(d / 30.0, 0, 1)
    r = np.clip(1.5 * t - 0.25, 0, 1)
    g = np.clip(1.5 - abs(3 * t - 1.5), 0, 1)
    b = np.clip(1.25 - 3.0 * t, 0, 1)
    return np.stack([r, g, b], axis=-1)


def palette(n):
    out = []
    for i in range(n):
        hue = (i * 0.61803398875) % 1.0
        sat = 0.95 if i % 2 == 0 else 0.72
        val = 0.95 if (i // 2) % 2 == 0 else 0.68
        out.append(colorsys.hsv_to_rgb(hue, sat, val))
    return np.array(out, dtype=np.float32)


def load_rgba(path):
    if not os.path.isfile(path):
        return None
    return np.asarray(Image.open(path).convert("RGBA"), dtype=np.float32) / 255.0


def fit(im, w, h, bg=(200, 202, 206)):
    im = im.convert("RGBA")
    im.thumbnail((w, h), Image.LANCZOS)
    tile = Image.new("RGB", (w, h), bg)
    tile.paste(im, ((w - im.width) // 2, (h - im.height) // 2), im)
    return tile


def placeholder(w, h, text):
    im = Image.new("RGB", (w, h), PANEL)
    ImageDraw.Draw(im).text((8, 8), text, font=font(12), fill=RED)
    return im


def decode_id(path, pal):
    a = load_rgba(path)
    if a is None:
        return None
    rgb = a[:, :, :3]
    h, w = rgb.shape[:2]
    idx = np.zeros((h, w), np.int16)
    best = np.full((h, w), 255.0, np.float32)
    for i, c in enumerate(pal):
        d = ((rgb - c[None, None, :]) ** 2).sum(axis=2)
        better = d < best
        best[better] = d[better]
        idx[better] = i
    valid = (a[:, :, 3] > 0.9) & (np.sqrt(best) < 0.08)
    return idx, valid


def _mask_edge(mask, size):
    im = Image.fromarray((mask.astype(np.uint8) * 255)).resize(size, Image.NEAREST)
    return im.filter(ImageFilter.FIND_EDGES).filter(ImageFilter.MaxFilter(3))


def material_crops(report, vis, out_dir, pal, tile=(300, 225)):
    """Tight reference/baked/dE crops around the failing/worst material's ID."""
    mats = vis.get("materials") or {}
    if not mats:
        return []
    missing = set(vis.get("material_missing") or [])
    scored = []
    for name, m in mats.items():
        views = m.get("views") or {}
        med = max([float(v.get("median") or -1) for v in views.values()] or [-1])
        failing = name in missing or (not vis.get("pass") and name == vis.get("worst_material"))
        scored.append((failing, med, name, m))
    scored.sort(key=lambda x: (not x[0], -x[1]))
    out = []
    for failing, med, name, m in scored[:2]:
        idx = m.get("index")
        view = "closeup" if "closeup" in (m.get("views") or {}) else "detail"
        ref = load_rgba(os.path.join(out_dir, "vgate-reference-%s.png" % view))
        bak = load_rgba(os.path.join(out_dir, "vgate-baked-%s.png" % view))
        if ref is None or bak is None or idx is None:
            continue
        h, w = ref.shape[:2]
        src = None
        for kind in ("low", "high"):
            dec = decode_id(os.path.join(out_dir, "vgate-%s-id-%s.png" % (kind, view)), pal)
            if dec is None:
                continue
            ids, valid = dec
            mm = (ids == int(idx)) & valid
            if mm.any():
                src = mm
                break
        if src is None:
            continue
        ih, iw = src.shape
        ys, xs = np.where(src)
        x0, x1 = int(xs.min()), int(xs.max())
        y0, y1 = int(ys.min()), int(ys.max())
        sx, sy = w / float(iw), h / float(ih)
        pad = max(8, int(0.15 * max(x1 - x0, y1 - y0)))
        cx0 = max(0, int((x0 - pad) * sx))
        cx1 = min(w, int((x1 + 1 + pad) * sx))
        cy0 = max(0, int((y0 - pad) * sy))
        cy1 = min(h, int((y1 + 1 + pad) * sy))
        if cx1 <= cx0 or cy1 <= cy0:
            continue
        edge = _mask_edge(src, (w, h))
        ref_c = Image.fromarray((np.clip(ref[:, :, :3], 0, 1) * 255).astype(np.uint8))
        bak_c = Image.fromarray((np.clip(bak[:, :, :3], 0, 1) * 255).astype(np.uint8))
        red = Image.new("RGB", (w, h), (255, 30, 30))
        ref_c.paste(red, (0, 0), edge)
        bak_c.paste(red, (0, 0), edge)
        box = (cx0, cy0, cx1, cy1)
        ref_t = ImageOps.fit(ref_c.crop(box), tile)
        bak_t = ImageOps.fit(bak_c.crop(box), tile)
        rr = np.asarray(ref_c.crop(box), dtype=np.float32) / 255.0
        bb = np.asarray(bak_c.crop(box), dtype=np.float32) / 255.0
        de = de2000(lab(rr), lab(bb))
        hc = heat_colour(de)
        heat_t = ImageOps.fit(Image.fromarray((np.clip(hc * 1.6, 0, 1) * 255).astype(np.uint8)),
                              tile)
        ent = (m.get("views") or {}).get(view) or {}
        txy = ent.get("tile_xy")
        if txy:
            tx, ty, tw, th = txy
            bw = max(1, cx1 - cx0)
            bh = max(1, cy1 - cy0)
            rx0 = int((tx - cx0) * tile[0] / bw)
            ry0 = int((ty - cy0) * tile[1] / bh)
            rx1 = int((tx + tw - cx0) * tile[0] / bw)
            ry1 = int((ty + th - cy0) * tile[1] / bh)
            ax0, ax1 = sorted((rx0, rx1))
            ay0, ay1 = sorted((ry0, ry1))
            ax0, ay0 = max(0, ax0), max(0, ay0)
            ax1, ay1 = min(tile[0] - 1, ax1), min(tile[1] - 1, ay1)
            if ax1 > ax0 and ay1 > ay0:
                for img_t in (bak_t, heat_t):
                    dd = ImageDraw.Draw(img_t)
                    dd.rectangle([ax0, ay0, ax1, ay1],
                                 outline=(255, 225, 0), width=2)
        views_txt = " ".join("%s med=%.1f p90=%.1f tile=%.1f" % (
            k[:1], v.get("median") or 0, v.get("p90") or 0,
            v.get("tile_dL") or 0)
            for k, v in (m.get("views") or {}).items())
        label = "%s %s | %s%s" % (
            name, "FAIL" if failing else "worst", views_txt,
            " | MISSING" if name in missing else "")
        out.append((label, ref_t, bak_t, heat_t, failing))
    return out


def gate_lines(report):
    g = report.get("gates", {}) or {}
    lines = []
    for name in ("max_distance", "budget_tris", "budget_spike", "proxy_distance",
                 "luminance", "basecolor_black", "roundtrip", "coincident",
                 "missing_images", "silhouette", "silhouette_iou", "no_cutout",
                 "visible"):
        v = g.get(name)
        if not isinstance(v, dict):
            continue
        ok = v.get("pass")
        if name == "luminance":
            views = v.get("views") or {}
            val = " ".join("%s=%.2f" % (k[:1], x.get("delta_L", 0))
                           for k, x in views.items())
            lim = "<=6"
        elif name == "basecolor_black":
            val = "%.2f%%" % (v.get("value_pct") or 0)
            lim = "<=2%"
        elif name == "visible":
            val = "worst=%s %s p90=%s tile=%s" % (
                v.get("worst_material"), v.get("worst_median"),
                v.get("worst_tile_dL"), v.get("tile_limit"))
            lim = "flat8/tex12 p90x1.5 tile18"
        elif name in ("max_distance", "proxy_distance", "budget_spike"):
            val = "%.2fmm" % (v.get("value_mm") or 0)
            lim = "%.2fmm" % (v.get("limit_mm") or 0)
        elif name == "budget_tris":
            val = "%s tris" % v.get("final")
            lim = "<=%s" % v.get("max")
        else:
            val = ""
            lim = ""
        lines.append((name, val, lim, ok))
    return lines


def build(out_dir, report_path=None):
    report_path = report_path or os.path.join(out_dir, "report.json")
    report = json.load(open(report_path, encoding="utf-8"))
    stem = report.get("stem", os.path.basename(out_dir))
    strategy = report.get("strategy") or "decimate"
    status = report.get("status", "?")
    tris = report.get("tris", {}) or {}
    no_hit = (report.get("bake") or {}).get("no_hit") or {}
    vis = (report.get("gates") or {}).get("visible") or {}
    nmat = len(report.get("source_materials") or [])
    pal = palette(max(1, nmat))
    index_by_name = {m["original_name"]: int(m["index"])
                     for m in report.get("source_materials") or []}
    fail_names = list(vis.get("material_missing") or [])
    if vis.get("worst_material") and not vis.get("pass"):
        fail_names.append(vis.get("worst_material"))
    fail_idx = {index_by_name[n] for n in fail_names if n in index_by_name}

    views = ("whole", "back", "closeup", "detail")
    rows = 4
    table_lines = gate_lines(report)
    table_h = 30 + 18 * (len(table_lines) + 6)
    crops = material_crops(report, vis, out_dir, pal)
    crop_h = (30 + len(crops) * (225 + 28)) if crops else 0
    sheet_w = PAD * 2 + W * 3 + IDW * 2 + PAD * 4
    sheet_h = (PAD + 68 + rows * (H + 26) + crop_h + PAD + 330 + PAD
               + table_h + PAD)
    sheet = Image.new("RGB", (sheet_w, sheet_h), BG)
    d = ImageDraw.Draw(sheet)
    d.text((PAD, 10), "%s  |  %s  |  %s" % (stem.upper(), strategy, status),
           font=font(22, True), fill=FG)
    d.text((PAD, 40), "tris %s/%s  no-hit %s  black %s%%  stages %s" % (
        tris.get("final"), report.get("settings", {}).get("max_tris"),
        no_hit.get("share"), ((report.get("gates") or {}).get("basecolor_black") or {}).get("value_pct"),
        ", ".join("%s:%s" % (s.get("stage"), s.get("status"))
                  for s in (report.get("stages") or []))),
        font=font(12), fill=DIM)
    y = PAD + 68
    for view in views:
        ref_p = os.path.join(out_dir, "reference-%s.png" % view)
        bak_p = os.path.join(out_dir, "baked-%s.png" % view)
        if not os.path.isfile(ref_p):
            ref_p = os.path.join(out_dir, "vgate-reference-%s.png" % view)
            bak_p = os.path.join(out_dir, "vgate-baked-%s.png" % view)
        ref = Image.open(ref_p).convert("RGBA") if os.path.isfile(ref_p) else None
        bak = Image.open(bak_p).convert("RGBA") if os.path.isfile(bak_p) else None
        x = PAD
        sheet.paste(fit(ref, W, H) if ref else placeholder(W, H, "no ref"), (x, y))
        d.text((x + 4, y + H + 2), "REFERENCE  %s" % view, font=font(11), fill=FG)
        x += W + PAD
        sheet.paste(fit(bak, W, H) if bak else placeholder(W, H, "no baked"), (x, y))
        d.text((x + 4, y + H + 2), "BAKED", font=font(11), fill=FG)
        x += W + PAD
        # heat map + failing outline
        heat = np.zeros((H, W, 3), np.float32)
        if ref is not None and bak is not None:
            ra = np.asarray(ref.resize((W, H), Image.LANCZOS), dtype=np.float32) / 255.0
            ba = np.asarray(bak.resize((W, H), Image.LANCZOS), dtype=np.float32) / 255.0
            m = (ra[:, :, 3] > 0.1) | (ba[:, :, 3] > 0.1)
            de = de2000(lab(ra[:, :, :3]), lab(ba[:, :, :3]))
            heat = heat_colour(de)
            heat[~m] = 0.0
            hv = heat[..., 0] * 0.2126 + heat[..., 1] * 0.7152 + heat[..., 2] * 0.0722
            heat = np.clip(heat * 1.6, 0, 1)
            heat_img = Image.fromarray((heat * 255).astype(np.uint8))
            # outline every failing material from the low ID pass
            dlo = decode_id(os.path.join(out_dir, "vgate-low-id-%s.png" % view), pal)
            low_id, low_valid = dlo if dlo is not None else (None, None)
            dhi = decode_id(os.path.join(out_dir, "vgate-high-id-%s.png" % view), pal)
            high_id, high_valid = dhi if dhi is not None else (None, None)
            hmask = Image.new("L", (W, H), 0)
            for idx in fail_idx:
                src = None
                if low_id is not None and low_valid is not None:
                    src = (low_id == idx) & low_valid
                if (src is None or not src.any()) and high_id is not None:
                    src = (high_id == idx) & high_valid
                if src is None or not src.any():
                    continue
                mi = Image.fromarray((src * 255).astype(np.uint8)).resize(
                    (W, H), Image.NEAREST)
                edge = mi.filter(ImageFilter.FIND_EDGES).filter(ImageFilter.MaxFilter(3))
                hmask = ImageChops_lighter(hmask, edge)
            heat_img = heat_img.convert("RGB")
            if hmask.getbbox():
                red = Image.new("RGB", (W, H), (255, 30, 30))
                heat_img.paste(red, (0, 0), hmask)
            sheet.paste(heat_img, (x, y))
        else:
            sheet.paste(placeholder(W, H, "no pair for heat map"), (x, y))
        d.text((x + 4, y + H + 2), "dE2000 heat + failing material outline",
               font=font(10), fill=FG)
        x += W + PAD
        hi = os.path.join(out_dir, "vgate-high-id-%s.png" % view)
        lo = os.path.join(out_dir, "vgate-low-id-%s.png" % view)
        sheet.paste(fit(Image.open(hi), IDW, IDH) if os.path.isfile(hi)
                    else placeholder(IDW, IDH, "no ref ID"), (x, y))
        d.text((x + 2, y + IDH + 2), "reference IDs", font=font(9), fill=DIM)
        x += IDW + PAD
        sheet.paste(fit(Image.open(lo), IDW, IDH) if os.path.isfile(lo)
                    else placeholder(IDW, IDH, "no baked ID"), (x, y))
        d.text((x + 2, y + IDH + 2), "baked IDs", font=font(9), fill=DIM)
        y += H + 26

    if crops:
        d.text((PAD, y + 2), "MATERIAL CROPS - failing / worst material over its ID mask "
               "(red outline = baked low-ID region)", font=font(11, True), fill=FG)
        y += 28
        for label, ref_t, bak_t, heat_t, failing in crops:
            x = PAD
            for tile, cap in ((ref_t, "REFERENCE"), (bak_t, "BAKED"),
                              (heat_t, "dE2000")):
                sheet.paste(tile, (x, y))
                d.text((x + 2, y + 226), cap, font=font(9), fill=DIM)
                x += 300 + PAD
            d.text((PAD, y + 226), label, font=font(10, True),
                   fill=RED if failing else FG)
            y += 225 + 28
            x = PAD
        y += 4

    # no-hit / UV / wire strip
    x = PAD
    nm = os.path.join(out_dir, "nohit-mask.png")
    sheet.paste(fit(Image.open(nm), 300, 300) if os.path.isfile(nm)
                else placeholder(300, 300, "no no-hit mask"), (x, y))
    d.text((x + 2, y + 302), "no-hit atlas (white = bake missed)", font=font(10), fill=FG)
    x += 300 + PAD
    nmod = os.path.join(out_dir, "nohit-model.png")
    sheet.paste(fit(Image.open(nmod), W, H) if os.path.isfile(nmod)
                else placeholder(W, H, "no no-hit model"), (x, y))
    d.text((x + 2, y + H + 2), "no-hit on the model", font=font(10), fill=FG)
    x += W + PAD
    uvm = os.path.join(out_dir, "uv-materials.png")
    sheet.paste(fit(Image.open(uvm), 300, 300) if os.path.isfile(uvm)
                else placeholder(300, 300, "no UV layout"), (x, y))
    d.text((x + 2, y + 302), "UV islands by source material", font=font(10), fill=FG)
    x += 300 + PAD
    wire = os.path.join(out_dir, "wire-whole.png")
    sheet.paste(fit(Image.open(wire), W, H) if os.path.isfile(wire)
                else placeholder(W, H, "no wire"), (x, y))
    d.text((x + 2, y + H + 2), "low-poly wireframe", font=font(10), fill=FG)
    y += 330 + PAD

    # gate table
    d.rectangle([PAD, y, sheet_w - PAD, y + table_h - 6], fill=PANEL)
    d.text((PAD + 8, y + 4), "GATES", font=font(13, True), fill=FG)
    yy = y + 24
    for name, val, lim, ok in table_lines:
        col = GREEN if ok else RED
        d.text((PAD + 8, yy), "%-16s %-42s %-14s %s" % (
            name, val, lim, "PASS" if ok else "FAIL"),
            font=mono(11), fill=col)
        yy += 18
    yy += 6
    for name in fail_names:
        m = (vis.get("materials") or {}).get(name) or {}
        views_txt = " ".join(
            "%s med=%s cov=%s" % (v, e.get("median"), e.get("coverage"))
            for v, e in (m.get("views") or {}).items())
        d.text((PAD + 8, yy), "FAIL material %-24s %s" % (name, views_txt),
               font=mono(10), fill=RED)
        yy += 16
    for s in (report.get("stages") or []):
        d.text((PAD + 8, yy), "stage %-16s %-5s %6.2fs  %s" % (
            s.get("stage"), s.get("status"), s.get("seconds") or 0,
            "; ".join(s.get("warnings") or [])[:90]), font=mono(10), fill=DIM)
        yy += 15
    out = os.path.join(out_dir, "diagnostic.png")
    sheet.save(out)
    print("DIAGNOSTIC", out, sheet.size)
    return out


def ImageChops_lighter(a, b):
    from PIL import ImageChops
    return ImageChops.lighter(a, b)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", required=True)
    ap.add_argument("--report", default=None)
    args = ap.parse_args()
    build(args.dir, args.report)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
