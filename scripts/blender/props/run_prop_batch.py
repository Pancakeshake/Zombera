"""Batch driver for prop_bake. Runs at most two Blender processes at once."""
import argparse
import csv
import json
import os
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor, as_completed
from datetime import datetime

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
MODELS = r"D:\Condran_Game_Assets\Models"
FINAL = {"PASS", "FAIL", "REFUSED", "ERROR"}
TIMEOUT = 40 * 60
PRINT_LOCK = threading.Lock()


def say(msg):
    with PRINT_LOCK:
        print(msg, flush=True)


def read_manifest(path):
    rows = []
    with open(path, "r", encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            rel = (row.get("relpath") or "").strip()
            if not rel:
                continue
            cat = (row.get("category") or "").strip() or rel.replace("/", "\\").split("\\")[0]
            target = (row.get("target") or "").strip()
            rows.append({"relpath": rel, "category": cat,
                         "target": int(target) if target else None})
    if not rows:
        raise RuntimeError("manifest has no rows: %s" % path)
    return rows


def paths_for(root, row):
    stem = os.path.splitext(os.path.basename(row["relpath"]))[0]
    return os.path.join(root, row["category"], stem), stem


def load_report(outdir):
    try:
        with open(os.path.join(outdir, "report.json"), "r", encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return None


def final_status(report):
    return report is not None and report.get("status") in FINAL


def rename_incomplete(outdir, stem):
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    base = os.path.join(os.path.dirname(outdir), "%s.incomplete-%s" % (stem, stamp))
    target = base
    n = 1
    while os.path.exists(target):
        target = "%s-%d" % (base, n)
        n += 1
    os.rename(outdir, target)
    say("RENAME incomplete %s -> %s" % (outdir, target))


def write_error(outdir, message, log_tail=""):
    report = {
        "status": "ERROR",
        "error": message,
        "gates": {},
        "total_seconds": 0.0,
        "driver": True,
    }
    if log_tail:
        report["log_tail"] = log_tail[-4000:]
    with open(os.path.join(outdir, "report.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)


def tail(path, limit=4000):
    try:
        with open(path, "r", encoding="utf-8", errors="replace") as f:
            return f.read()[-limit:]
    except OSError:
        return ""


def run_one(root, row):
    outdir, stem = paths_for(root, row)
    report = load_report(outdir)
    if final_status(report):
        say("SKIP %s status=%s" % (row["relpath"], report["status"]))
        return {"row": row, "outdir": outdir, "stem": stem, "skipped": True,
                "report": report}
    if os.path.isdir(outdir):
        rename_incomplete(outdir, stem)
    os.makedirs(outdir, exist_ok=True)
    log_path = os.path.join(outdir, "blender.log")
    src = os.path.join(MODELS, row["relpath"].replace("/", "\\"))
    cmd = [BLENDER, "--background", "--factory-startup", "--python",
           os.path.join(HERE, "prop_bake.py"), "--",
           "--fbx", src, "--out", outdir,
           "--target", str(row["target"] or 25000), "--size", "2048",
           "--samples", "16", "--device", "cpu", "--scale", "1.0",
           "--category", row["category"]]
    t0 = time.time()
    with open(log_path, "w", encoding="utf-8") as log:
        log.write("START %s\n" % time.strftime("%Y-%m-%d %H:%M:%S"))
        log.write("CMD %s\n" % " ".join(cmd))
        log.flush()
        proc = subprocess.Popen(cmd, stdout=log, stderr=subprocess.STDOUT)
        try:
            proc.wait(timeout=TIMEOUT)
            timed_out = False
        except subprocess.TimeoutExpired:
            timed_out = True
            proc.kill()
            proc.wait()
        log.write("\nEND %s exit=%s timeout=%s\n" % (
            time.strftime("%Y-%m-%d %H:%M:%S"), proc.returncode, timed_out))
    wall = time.time() - t0
    report = load_report(outdir)
    if timed_out:
        write_error(outdir, "timeout after %d s; killed Blender pid %s" % (TIMEOUT, proc.pid),
                    tail(log_path))
        report = load_report(outdir)
    if not final_status(report):
        write_error(outdir, "Blender finished without a final report (exit %s)" % proc.returncode,
                    tail(log_path))
        report = load_report(outdir)
    say("DONE %s status=%s wall=%.1fs" % (row["relpath"], report["status"], wall))
    return {"row": row, "outdir": outdir, "stem": stem, "skipped": False,
            "report": report, "wall_seconds": wall}


def _font(size, bold=False):
    name = "arialbd.ttf" if bold else "arial.ttf"
    try:
        return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", name), size)
    except OSError:
        return ImageFont.load_default()


def _composite(path, w, h):
    if not os.path.isfile(path):
        im = Image.new("RGB", (w, h), (35, 36, 40))
        d = ImageDraw.Draw(im)
        d.text((12, h // 2), "missing", font=_font(18), fill=(230, 120, 120))
        return im
    im = Image.open(path).convert("RGBA")
    im.thumbnail((w, h), Image.LANCZOS)
    bg = Image.new("RGBA", (w, h), (140, 145, 153, 255))
    bg.alpha_composite(im, ((w - im.width) // 2, (h - im.height) // 2))
    return bg.convert("RGB")


def make_contact(root, results):
    tw, th = 420, 315
    pad, gap, label_h, title_h = 22, 10, 58, 86
    width = pad * 2 + tw * 3 + gap * 2
    height = title_h + pad + len(results) * (label_h + th + gap) + pad
    sheet = Image.new("RGB", (width, height), (22, 23, 26))
    d = ImageDraw.Draw(sheet)
    bold, font, tiny = _font(28, True), _font(18, True), _font(14)
    d.text((pad, 16), "PROP BAKE BATCH - reference vs baked", font=bold,
           fill=(240, 240, 242))
    d.text((pad, 52), "%d files  |  every row: reference whole | baked whole | baked closeup" %
           len(results), font=tiny, fill=(180, 180, 186))
    heads = ("REFERENCE WHOLE", "BAKED WHOLE", "BAKED CLOSEUP")
    for c, text in enumerate(heads):
        d.text((pad + c * (tw + gap) + 4, title_h - 20), text, font=font,
               fill=(172, 198, 224))
    y = title_h + pad
    for res in results:
        rep = res["report"] or {}
        tris = rep.get("tris", {}).get("final", 0)
        failed = rep.get("failed_gates", [])
        status = rep.get("status", "ERROR")
        colour = (120, 220, 150) if status == "PASS" else (240, 120, 120)
        d.rectangle([pad, y, width - pad, y + label_h - 6], fill=(30, 31, 35))
        d.text((pad + 8, y + 5), res["stem"], font=font, fill=(238, 238, 240))
        d.text((pad + 8, y + 29), "%s  |  %s tris  |  failed: %s" % (
            status, format(tris, ","), ", ".join(failed) if failed else "none"),
            font=tiny, fill=colour)
        imgs = (
            os.path.join(res["outdir"], "reference-whole.png"),
            os.path.join(res["outdir"], "baked-whole.png"),
            os.path.join(res["outdir"], "baked-closeup.png"),
        )
        for c, path in enumerate(imgs):
            x = pad + c * (tw + gap)
            sheet.paste(_composite(path, tw, th), (x, y + label_h))
        y += label_h + th + gap
    out = os.path.join(root, "batch-contact.png")
    sheet.save(out)
    print("CONTACT %s %s" % (out, sheet.size), flush=True)


def write_summary(root, results):
    csv_path = os.path.join(root, "batch-summary.csv")
    fields = ["relpath", "category", "stem", "status", "failed_gates", "source_tris",
              "low_tris", "glass_tris", "final_tris", "uv_coverage_pct",
              "lum_whole_pct", "lum_back_pct", "lum_closeup_pct", "seconds",
              "skipped", "output"]
    with open(csv_path, "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=fields)
        w.writeheader()
        for res in results:
            rep = res["report"] or {}
            tris = rep.get("tris", {})
            lum = rep.get("gates", {}).get("luminance", {}).get("views", {})
            w.writerow({
                "relpath": res["row"]["relpath"],
                "category": res["row"]["category"],
                "stem": res["stem"],
                "status": rep.get("status", "ERROR"),
                "failed_gates": ";".join(rep.get("failed_gates", [])),
                "source_tris": tris.get("source", ""),
                "low_tris": tris.get("low", ""),
                "glass_tris": tris.get("glass", ""),
                "final_tris": tris.get("final", ""),
                "uv_coverage_pct": round(100.0 * rep.get("uv", {}).get("coverage", 0.0), 3),
                "lum_whole_pct": round(100.0 * lum.get("whole", {}).get("relative_error", 0.0), 2),
                "lum_back_pct": round(100.0 * lum.get("back", {}).get("relative_error", 0.0), 2),
                "lum_closeup_pct": round(100.0 * lum.get("closeup", {}).get("relative_error", 0.0), 2),
                "seconds": rep.get("total_seconds", ""),
                "skipped": res.get("skipped", False),
                "output": res["outdir"],
            })
    md = os.path.join(root, "batch-summary.md")
    with open(md, "w", encoding="utf-8") as f:
        f.write("# Prop bake batch\n\n")
        f.write("| file | status | failed gates | tris | UV % | lum whole | lum back | lum closeup | s |\n")
        f.write("|---|---|---|---:|---:|---:|---:|---:|---:|\n")
        for res in results:
            rep = res["report"] or {}
            tris = rep.get("tris", {})
            lum = rep.get("gates", {}).get("luminance", {}).get("views", {})
            f.write("| %s | %s | %s | %s | %.1f | %s | %s | %s | %s |\n" % (
                res["stem"], rep.get("status", "ERROR"),
                ", ".join(rep.get("failed_gates", [])) or "none",
                format(tris.get("final", 0), ","),
                100.0 * rep.get("uv", {}).get("coverage", 0.0),
                ("%.1f%%" % (100 * lum["whole"]["relative_error"])) if "whole" in lum else "",
                ("%.1f%%" % (100 * lum["back"]["relative_error"])) if "back" in lum else "",
                ("%.1f%%" % (100 * lum["closeup"]["relative_error"])) if "closeup" in lum else "",
                rep.get("total_seconds", "")))
    print("SUMMARY %s" % csv_path, flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--manifest", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--jobs", type=int, default=2)
    args = ap.parse_args()
    root = os.path.abspath(args.out)
    os.makedirs(root, exist_ok=True)
    rows = read_manifest(args.manifest)
    jobs = max(1, min(2, args.jobs))
    if jobs != args.jobs:
        say("JOBS clamped to %d (maximum 2 Blenders)" % jobs)
    say("BATCH files=%d jobs=%d out=%s" % (len(rows), jobs, root))
    results = []
    with ThreadPoolExecutor(max_workers=jobs) as pool:
        futures = {pool.submit(run_one, root, row): row for row in rows}
        for fut in as_completed(futures):
            row = futures[fut]
            try:
                results.append(fut.result())
            except Exception as exc:
                outdir, stem = paths_for(root, row)
                os.makedirs(outdir, exist_ok=True)
                write_error(outdir, "driver exception: %s: %s" % (type(exc).__name__, exc),
                            tail(os.path.join(outdir, "blender.log")))
                results.append({"row": row, "outdir": outdir, "stem": stem,
                                "skipped": False, "report": load_report(outdir)})
                say("ERROR %s %s" % (row["relpath"], exc))
    order = {row["relpath"]: i for i, row in enumerate(rows)}
    results.sort(key=lambda r: order.get(r["row"]["relpath"], 9999))
    write_summary(root, results)
    make_contact(root, results)
    say("BATCH done")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
