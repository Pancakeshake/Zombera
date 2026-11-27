"""Build the per-asset 3x3 comparison sheet: reference / baked / notes."""
import argparse
import json
import os

from PIL import Image, ImageDraw, ImageFont

BG = (140, 145, 153)
DARK = (22, 23, 26)
PANEL = (30, 31, 35)
W, H = 900, 675
PAD, GAP, LABEL, HEADER, TITLE = 24, 14, 74, 42, 100
VIEWS = ("whole", "back", "closeup")
NOTES = (("basecolor", "BASECOLOR"), ("roughness", "ROUGHNESS"), ("normal", "NORMAL"))


def fonts():
    try:
        return (
            ImageFont.truetype(r"C:\Windows\Fonts\arialbd.ttf", 32),
            ImageFont.truetype(r"C:\Windows\Fonts\arialbd.ttf", 22),
            ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 18),
            ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 16),
        )
    except OSError:
        f = ImageFont.load_default()
        return f, f, f, f


def composite(path):
    im = Image.open(path).convert("RGBA")
    if im.size != (W, H):
        im = im.resize((W, H), Image.LANCZOS)
    bg = Image.new("RGBA", (W, H), BG + (255,))
    return Image.alpha_composite(bg, im).convert("RGB")


def placeholder(text="MISSING"):
    im = Image.new("RGB", (W, H), PANEL)
    d = ImageDraw.Draw(im)
    f = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 26) if os.path.exists(
        r"C:\Windows\Fonts\arial.ttf") else ImageFont.load_default()
    d.text((W // 2 - 60, H // 2 - 12), text, font=f, fill=(220, 110, 110))
    return im


def fit(path, box_w, box_h, bg=PANEL):
    if not os.path.isfile(path):
        return placeholder(os.path.basename(path))
    im = Image.open(path).convert("RGB")
    im.thumbnail((box_w, box_h), Image.LANCZOS)
    box = Image.new("RGB", (box_w, box_h), bg)
    box.paste(im, ((box_w - im.width) // 2, (box_h - im.height) // 2))
    return box


def failed_text(report, dec=None):
    if dec:
        failed = dec.get("quality_fails") or dec.get("fails") or []
        return ", ".join(str(x) for x in failed) if failed else "none"
    failed = report.get("failed_gates")
    if failed is None:
        failed = [k for k, v in report.get("gates", {}).items()
                  if isinstance(v, dict) and not v.get("pass")]
    return ", ".join(failed) if failed else "none"


def note_for(report, key):
    maps = report.get("maps", {})
    if key == "basecolor":
        v = maps.get("basecolor", {})
        return "black inside %.3f%% (gate <2%%)" % v.get("black_inside_pct", 0.0)
    if key == "roughness":
        v = maps.get("roughness", {})
        return "min %.3f  p01 %.3f  mean %.3f" % (
            v.get("min", 0.0), v.get("p01", 0.0), v.get("mean", 0.0))
    v = maps.get("normal", {})
    return "black inside %.3f%%" % v.get("black_inside_pct", 0.0)


def build(out_dir):
    report_path = os.path.join(out_dir, "report.json")
    report = json.load(open(report_path, encoding="utf-8"))
    stem = report.get("stem", os.path.basename(out_dir))
    bold, font, small, tiny = fonts()
    cols, rows = 3, 3
    sheet_w = PAD * 2 + W * cols + GAP * (cols - 1)
    sheet_h = TITLE + PAD + HEADER + rows * (H + LABEL) + GAP * (rows - 1) + PAD
    sheet = Image.new("RGB", (sheet_w, sheet_h), DARK)
    draw = ImageDraw.Draw(sheet)
    # The driver's 09_decision is the verdict; the raw report's gate list is the
    # bake's provisional view and disagreed with it.  Read the 09 when present.
    dec = {}
    dp = os.path.join(out_dir, "stages", "09_decision.json")
    if os.path.isfile(dp):
        try:
            dec = json.load(open(dp, encoding="utf-8"))
        except Exception:
            dec = {}
    status = dec.get("status") or report.get("status", "?")
    status_col = {"PASS": (120, 220, 150), "PASS_stretch": (110, 215, 225),
                  "PASS_accepted": (120, 220, 150), "REVIEW": (240, 195, 90),
                  "budget_unreachable": (215, 120, 215),
                  "BUDGET_UNREACHABLE": (215, 120, 215),
                  "FAIL": (240, 120, 120), "ERROR": (255, 90, 90)}
    colour = status_col.get(status, (240, 120, 120))
    tris = report.get("tris", {})
    final_tris = dec.get("tris") if dec.get("tris") is not None else tris.get("final", 0)
    draw.text((PAD, 18), "%s - PROP BAKE" % stem.upper(), font=bold, fill=(240, 240, 242))
    draw.text((PAD, 56), "STATUS %s  |  failed: %s" % (status, failed_text(report, dec)),
              font=small, fill=colour)
    draw.text((PAD, 80),
              "%s tris (low %s + glass %s)  |  %s materials  |  UV %.1f%%  |  %s" % (
                  format(final_tris, ","), format(tris.get("low", 0), ","),
                  format(tris.get("glass", 0), ","),
                  report.get("materials", {}).get("shipped_count", 0),
                  100.0 * report.get("uv", {}).get("coverage", 0.0),
                  report.get("source", "")),
              font=tiny, fill=(180, 180, 186))

    headers = ["REFERENCE (original, corrected)", "BAKED", "NOTES"]
    hy = TITLE + PAD
    for c, text in enumerate(headers):
        x = PAD + c * (W + GAP)
        draw.rectangle([x, hy, x + W, hy + HEADER], fill=(36, 38, 44))
        draw.text((x + 14, hy + 9), text, font=font, fill=(225, 225, 230))

    for r, view in enumerate(VIEWS):
        y = TITLE + PAD + HEADER + r * (H + LABEL + GAP)
        ref_path = os.path.join(out_dir, "reference-%s.png" % view)
        baked_path = os.path.join(out_dir, "baked-%s.png" % view)
        cells = [composite(ref_path) if os.path.isfile(ref_path) else placeholder(
            "reference-%s.png" % view)]
        cells.append(composite(baked_path) if os.path.isfile(baked_path) else placeholder(
            "baked-%s.png" % view))
        key, label = NOTES[r]
        map_path = os.path.join(out_dir, "%s_%s.png" % (stem, key))
        cells.append(fit(map_path, W, H))
        for c, im in enumerate(cells):
            x = PAD + c * (W + GAP)
            sheet.paste(im, (x, y))
            draw.rectangle([x, y, x + W - 1, y + H - 1], outline=(70, 72, 78), width=2)
        lum = report.get("gates", {}).get("luminance", {}).get("views", {}).get(view, {})
        vis = (report.get("gates", {}).get("visible", {}).get("materials", {})
               or {})
        worst = max((m.get("views", {}).get(view, {}).get("median")
                     for m in vis.values()
                     if m.get("views", {}).get(view, {}).get("median") is not None),
                    default=None)
        ltxt = "dL* %.2f (limit 6)  |  visible dE %s" % (
            lum.get("delta_L", 0.0),
            ("%.2f" % worst) if worst is not None else "n/a")
        label_cell(draw, small, small, PAD, y, "%s - %s" % ("REFERENCE", view), ltxt)
        label_cell(draw, small, small, PAD + (W + GAP), y, "%s - %s" % ("BAKED", view), ltxt)
        note_title = "%s atlas - %s" % (label, view)
        label_cell(draw, small, small, PAD + 2 * (W + GAP), y, note_title, note_for(report, key))

    out = os.path.join(out_dir, "sheet.png")
    sheet.save(out)
    print("SHEET %s %s" % (out, sheet.size), flush=True)
    return out


def label_cell(draw, title_font, sub_font, x, y, title, sub):
    draw.rectangle([x, y + H, x + W, y + H + LABEL], fill=PANEL)
    draw.text((x + 14, y + H + 9), title, font=title_font, fill=(238, 238, 240))
    draw.text((x + 14, y + H + 38), sub, font=sub_font, fill=(172, 198, 224))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", required=True)
    args = ap.parse_args()
    build(args.dir)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
