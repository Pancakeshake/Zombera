"""Contact sheet + gate CSV for the pilot (original | converted, framed on the prop)."""
import argparse
import csv
import json
import os

from PIL import Image, ImageDraw, ImageFont

ROOT = r"A:\Zombera\artifacts\prop-bake\_pipeline-pilot"
DEFAULT_LIST = os.path.join(ROOT, "pilot-list-plus-bakery.csv")
if not os.path.isfile(DEFAULT_LIST):
    DEFAULT_LIST = os.path.join(ROOT, "pilot-list.csv")
TILE, LAB, COLS = 470, 96, 4
PAD, GAP = 18, 10
BG = (20, 21, 24)
TILEBG = (208, 210, 214)
BAR = (30, 31, 35)


def font(s, b=False):
    path = os.path.join(r"C:\Windows\Fonts", "arialbd.ttf" if b else "arial.ttf")
    return ImageFont.truetype(path, s)


def find_work(root, stem, v):
    work = v.get("work")
    if work and os.path.isdir(work):
        return work
    return os.path.join(root, "work", stem, v.get("strategy") or "decimate")


def alpha_box(im):
    if im.mode != "RGBA":
        return None
    return im.getchannel("A").getbbox()


def crop_pair(ref, bak):
    boxes = [b for b in (alpha_box(ref), alpha_box(bak)) if b]
    if not boxes:
        return ref, bak
    x0 = min(b[0] for b in boxes)
    y0 = min(b[1] for b in boxes)
    x1 = max(b[2] for b in boxes)
    y1 = max(b[3] for b in boxes)
    w, h = max(1, x1 - x0), max(1, y1 - y0)
    mx, my = int(0.06 * w), int(0.06 * h)
    box = (max(0, x0 - mx), max(0, y0 - my),
           min(ref.width, x1 + mx), min(ref.height, y1 + my))
    return ref.crop(box), bak.crop(box)


def fit(im, w, h):
    im = im.convert("RGBA")
    im.thumbnail((w, h), Image.LANCZOS)
    tile = Image.new("RGB", (w, h), TILEBG)
    tile.paste(im, ((w - im.width) // 2, (h - im.height) // 2), im)
    return tile


def crop_alpha(im):
    box = im.getchannel("A").getbbox() if im.mode == "RGBA" else None
    return im.crop(box) if box else im


def gate_text(v):
    fails = v.get("fails") or []
    if v.get("pass"):
        return "PASS"
    return "FAIL: " + (", ".join(fails) if fails else "?")


def other_text(v, other):
    if not other:
        return "other strategy: not run"
    return "%s: %s" % (("dec" if other == "decimate" else "proxy"),
                       gate_text(v))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--list", default=DEFAULT_LIST)
    ap.add_argument("--progress", default=os.path.join(ROOT, "convert-progress.json"))
    ap.add_argument("--out", default=os.path.join(ROOT, "pilot-contact.png"))
    ap.add_argument("--csv", default=os.path.join(ROOT, "pilot-gates.csv"))
    args = ap.parse_args()
    rows = list(csv.DictReader(open(args.list, encoding="utf-8-sig")))
    prog = (json.load(open(args.progress, encoding="utf-8"))
            if os.path.isfile(args.progress) else {})
    root = os.path.dirname(os.path.abspath(args.progress))
    n = len(rows)
    rowsn = (n + COLS - 1) // COLS
    sheet = Image.new("RGB", (PAD * 2 + COLS * TILE + (COLS - 1) * GAP,
                              PAD * 2 + 46 + rowsn * (TILE + LAB + 6)), BG)
    d = ImageDraw.Draw(sheet)
    d.text((PAD, 10), "PILOT %d + BAKERY - ORIGINAL | CONVERTED" % (n - 1),
           font=font(24, True), fill=(240, 240, 242))
    d.text((PAD, 36), "each tile framed on the prop; reference (left) and %s (right)"
           % "chosen strategy", font=font(12), fill=(150, 154, 162))
    for i, r in enumerate(rows):
        stem = r["stem"]
        v = prog.get(stem, {})
        work = find_work(root, stem, v)
        x = PAD + (i % COLS) * (TILE + GAP)
        y = PAD + 46 + (i // COLS) * (TILE + LAB + 6)
        half = (TILE - 6) // 2
        ref_p = os.path.join(work, "reference-whole.png")
        bak_p = os.path.join(work, "baked-whole.png")
        if os.path.isfile(ref_p) and os.path.isfile(bak_p):
            ref = Image.open(ref_p).convert("RGBA")
            bak = Image.open(bak_p).convert("RGBA")
            ref, bak = crop_pair(ref, bak)
            sheet.paste(fit(ref, half, TILE - LAB), (x, y))
            sheet.paste(fit(bak, half, TILE - LAB), (x + half + 6, y))
        else:
            ImageDraw.Draw(sheet).rectangle(
                [x, y, x + TILE, y + TILE - LAB - 1], fill=BAR)
            d.text((x + 8, y + 8), "no renders", font=font(12), fill=(200, 120, 120))
        d.rectangle([x, y, x + TILE - 1, y + TILE - LAB - 1], outline=(70, 72, 78))
        d.rectangle([x, y + TILE - LAB, x + TILE, y + TILE], fill=BAR)
        runs = v.get("runs") or {}
        chosen = v.get("strategy")
        other = next((k for k in runs if k != chosen), None)
        bu = bool(v.get("budget_unreachable"))
        bt = "BUDGET_UNREACHABLE" if bu else ("PASS" if v.get("pass") else "FAIL")
        col = ((240, 190, 90) if bu else
               (120, 220, 140) if v.get("pass") else (240, 120, 120))
        d.text((x + 6, y + TILE - LAB + 2), "%s  %s" % (stem[:27], bt),
               font=font(13, True), fill=col)
        tris = v.get("tris")
        d.text((x + 6, y + TILE - LAB + 20),
               "%s | %s | %s / %s tris" % (
                   r.get("size_class", "?"), chosen or "?",
                   tris if tris is not None else "?", r.get("target_tris_max", "?")),
               font=font(10), fill=(172, 198, 224))
        d.text((x + 6, y + TILE - LAB + 35), other_text(v, other)[:66],
               font=font(10), fill=(190, 196, 204))
        gate_txt = gate_text(v)
        if bu:
            gate_txt = "budget_unreachable: " + gate_txt
        d.text((x + 6, y + TILE - LAB + 50), gate_txt[:62],
               font=font(10, True), fill=col)
        runs_txt = "  ".join("%s %ss" % ("D" if k == "decimate" else "P",
                                         vv.get("seconds")) for k, vv in runs.items())
        d.text((x + 6, y + TILE - LAB + 65), runs_txt[:62],
               font=font(9), fill=(150, 154, 162))
        # small thumbnail of the other strategy when both ran
        if other:
            other_p = os.path.join(os.path.dirname(work), other, "baked-whole.png")
            if os.path.isfile(other_p):
                thumb = fit(crop_alpha(Image.open(other_p).convert("RGBA")), 104, 62)
                tx, ty = x + TILE - 108, y + TILE - LAB + 4
                sheet.paste(thumb, (tx, ty))
                d.rectangle([tx, ty, tx + 103, ty + 61], outline=(110, 112, 120))
                d.text((tx, ty + 63), "other: %s" % other[:3],
                       font=font(8), fill=(190, 196, 204))
    sheet.save(args.out)
    print("SHEET", args.out, sheet.size)

    with open(args.csv, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["stem", "class", "category", "strategy", "seconds", "pass",
                    "fails", "tris", "budget_min", "budget_max", "delta_L",
                    "black_pct", "no_hit", "visible_median", "visible_material",
                    "other_strategy", "other_pass", "other_fails", "dest", "work",
                    "budget_unreachable", "over_budget_pct", "warn",
                    "quality_fails"])
        for r in rows:
            stem = r["stem"]
            v = prog.get(stem, {})
            runs = v.get("runs") or {}
            chosen = v.get("strategy")
            other = next((k for k in runs if k != chosen), None)
            ov = runs.get(other, {}) if other else {}
            g = (runs.get(chosen, {}) or {}).get("gates") or {}
            w.writerow([
                stem, r.get("size_class"), r.get("category"), chosen,
                v.get("seconds"), v.get("pass"), "; ".join(v.get("fails") or []),
                v.get("tris"), r.get("target_tris_min"), r.get("target_tris_max"),
                g.get("delta_L_max"), g.get("black"), g.get("no_hit"),
                g.get("visible_median"), g.get("visible_material"),
                other, ov.get("pass"), "; ".join(ov.get("fails") or []),
                v.get("dest"), v.get("work"),
                v.get("budget_unreachable"), v.get("over_budget_pct"),
                "; ".join(v.get("warn") or []),
                "; ".join(v.get("quality_fails") or [])])
    total = sum(float(prog.get(r["stem"], {}).get("seconds") or 0) for r in rows)
    print("TOTAL_SECONDS", round(total, 1), "MEAN", round(total / max(1, n), 1),
          "PROJECTED_HOURS_3W", round(total / max(1, n) * 2122 / (3 * 3600), 1))


if __name__ == "__main__":
    main()
