"""Phase B contact: reference | baked | heat (dE2000) | triage action map.

Reads the driver progress + each work's 09_decision.json.  Status and
tris/budget are printed under every row; the heat is computed from the saved
reference/baked whole renders with pb_diagnostic's dE2000 + heat palette.
"""
import argparse
import csv
import json
import os

import numpy as np
from PIL import Image, ImageDraw, ImageFont

import pb_diagnostic as D

TILE_W, TILE_H = 460, 330
LAB = 92
PAD, GAP = 20, 12
BG = (18, 19, 22)
TILEBG = (205, 207, 211)
BAR = (32, 33, 38)
COLS = 4
STATUS_COL = {
    "PASS": (90, 205, 130), "PASS_stretch": (70, 195, 205),
    "REVIEW": (235, 185, 75), "FAIL": (235, 100, 100),
    "budget_unreachable": (205, 105, 205), "ERROR": (255, 70, 70),
    "PASS_accepted": (90, 205, 130), "BUDGET_UNREACHABLE": (205, 105, 205),
}


def font(s, b=False):
    p = os.path.join(r"C:\Windows\Fonts", "arialbd.ttf" if b else "arial.ttf")
    return ImageFont.truetype(p, s)


def load_rgba(path):
    im = Image.open(path).convert("RGBA")
    return im


def union_box(ims):
    boxes = [im.getchannel("A").getbbox() for im in ims]
    boxes = [b for b in boxes if b]
    if not boxes:
        return None
    return (min(b[0] for b in boxes), min(b[1] for b in boxes),
            max(b[2] for b in boxes), max(b[3] for b in boxes))


def fit(im, w, h):
    im = im.convert("RGBA")
    im.thumbnail((w, h), Image.LANCZOS)
    tile = Image.new("RGB", (w, h), TILEBG)
    tile.paste(im, ((w - im.width) // 2, (h - im.height) // 2), im)
    return tile


def heat_from(ref, bak):
    a = np.asarray(ref.convert("RGBA"), np.float32) / 255.0
    b = np.asarray(bak.convert("RGBA"), np.float32) / 255.0
    h = min(a.shape[0], b.shape[0])
    w = min(a.shape[1], b.shape[1])
    a, b = a[:h, :w], b[:h, :w]
    de = D.de2000(D.lab(a[..., :3]), D.lab(b[..., :3]))
    mask = (a[..., 3] > 0.05) & (b[..., 3] > 0.05)
    heat = D.heat_colour(de)
    heat[~mask] = 0.0
    img = Image.fromarray((np.clip(heat * 1.6, 0, 1) * 255).astype(np.uint8), "RGB")
    return img, float(de[mask].mean()) if mask.any() else 0.0


def status_of(dec):
    return dec.get("status") or "?"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--list", required=True)
    ap.add_argument("--progress", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--title", default="Phase B - triage reduce")
    args = ap.parse_args()
    rows = list(csv.DictReader(open(args.list, encoding="utf-8-sig")))
    prog = json.load(open(args.progress, encoding="utf-8"))
    n = len(rows)
    rowsn = (n + COLS - 1) // COLS
    W = PAD * 2 + COLS * TILE_W + (COLS - 1) * GAP
    H = PAD * 2 + 52 + rowsn * (TILE_H + LAB + 8)
    sheet = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(sheet)
    d.text((PAD, 12), args.title, font=font(26, True), fill=(242, 242, 244))
    d.text((PAD, 40), "reference | baked | heat (mean dE2000) | triage action map   "
                       "status + tris/budget under each row",
           font=font(13), fill=(150, 154, 162))
    for i, r in enumerate(rows):
        stem = r["stem"]
        v = prog.get(stem, {})
        work = v.get("work") or os.path.join(os.path.dirname(args.progress),
                                             "work", stem, v.get("strategy") or "triage")
        dec = {}
        dp = os.path.join(work, "stages", "09_decision.json")
        if os.path.isfile(dp):
            dec = json.load(open(dp, encoding="utf-8"))
        status = status_of(dec) if dec else "NOT RUN"
        tris = dec.get("tris") or v.get("tris")
        budget = dec.get("budget_max") or r.get("target_tris_max")
        tri = dec.get("triage") or v.get("triage") or {}
        reduce = dec.get("strategy") or v.get("strategy") or "?"
        if reduce == "proxy":
            reduce = "triage->proxy"
        qf = dec.get("quality_fails") or v.get("quality_fails") or []
        x = PAD + (i % COLS) * (TILE_W + GAP)
        y = PAD + 52 + (i // COLS) * (TILE_H + LAB + 8)
        ref_p = os.path.join(work, "reference-whole.png")
        bak_p = os.path.join(work, "baked-whole.png")
        act_p = os.path.join(work, "_triage_out", stem, "renders",
                             "inspect-xray-front3q.png")
        if not os.path.isfile(act_p):
            sib = os.path.join(os.path.dirname(work), "triage", "_triage_out", stem,
                               "renders", "inspect-xray-front3q.png")
            if os.path.isfile(sib):
                act_p = sib
        mean_de = 0.0
        ims = []
        if os.path.isfile(ref_p) and os.path.isfile(bak_p):
            ref = load_rgba(ref_p)
            bak = load_rgba(bak_p)
            hb = union_box([ref, bak])
            if hb:
                m = int(0.06 * max(hb[2] - hb[0], hb[3] - hb[1]))
                hb = (max(0, hb[0] - m), max(0, hb[1] - m),
                      min(ref.width, hb[2] + m), min(ref.height, hb[3] + m))
                ref = ref.crop(hb)
                bak = bak.crop(hb)
            ims = [ref, bak]
            heat, mean_de = heat_from(ref, bak)
            ims.append(heat)
        else:
            ph = Image.new("RGB", (TILE_W, TILE_H), BAR)
            ims = [ph, ph, ph]
        if os.path.isfile(act_p):
            ims.append(load_rgba(act_p))
        else:
            ims.append(Image.new("RGB", (TILE_W, TILE_H), BAR))
        tw = (TILE_W - 3 * 4) // 4
        for k, im in enumerate(ims[:4]):
            sheet.paste(fit(im, tw, TILE_H), (x + k * (tw + 4), y))
        d.rectangle([x, y, x + TILE_W - 1, y + TILE_H - 1], outline=(70, 72, 78))
        d.rectangle([x, y + TILE_H, x + TILE_W, y + TILE_H + LAB], fill=BAR)
        col = STATUS_COL.get(status, (230, 230, 230))
        d.text((x + 6, y + TILE_H + 4), "%s  %s" % (status, reduce),
               font=font(15, True), fill=col)
        ttxt = "%s / %s" % (tris if tris is not None else "?",
                            budget if budget is not None else "?")
        if tri:
            ttxt += "   triage %s/%s" % (tri.get("final_tris", "?"), tri.get("target", "?"))
        d.text((x + 6, y + TILE_H + 24), ttxt, font=font(13), fill=(225, 226, 230))
        d.text((x + 6, y + TILE_H + 42), stem, font=font(13), fill=(190, 193, 200))
        qtxt = ", ".join(str(q) for q in qf)[:64]
        d.text((x + 6, y + TILE_H + 60), ("quality: " + qtxt) if qtxt else "quality: pass",
               font=font(12), fill=(230, 140, 140) if qtxt else (140, 200, 150))
        d.text((x + 6, y + TILE_H + 76), "heat mean dE %.1f" % mean_de,
               font=font(11), fill=(150, 154, 162))
    sheet.save(args.out)
    print("WROTE", args.out, sheet.size)


if __name__ == "__main__":
    main()
