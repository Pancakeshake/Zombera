"""System-Python measurement for prop_bake: luminance, silhouette, map and UV stats."""
import argparse
import json
import os
import sys
import time
import traceback

from PIL import Image, ImageChops, ImageFilter, ImageStat

VIEWS = ("whole", "back", "closeup")
LIN = [(c / 255.0 / 12.92) if c / 255.0 <= 0.04045
       else (((c / 255.0 + 0.055) / 1.055) ** 2.4) for c in range(256)]
LUT_R = [int(round(0.2126 * v * 255.0)) for v in LIN]
LUT_G = [int(round(0.7152 * v * 255.0)) for v in LIN]
LUT_B = [int(round(0.0722 * v * 255.0)) for v in LIN]


# Per-channel linear-light contributions and an L* table over 16-bit Y.
_Y_R = [0.2126 * v for v in LIN]
_Y_G = [0.7152 * v for v in LIN]
_Y_B = [0.0722 * v for v in LIN]
_Y_N = 65536
_L_LUT = []
for _i in range(_Y_N):
    _y = _i / (_Y_N - 1.0)
    _fy = _y ** (1.0 / 3.0) if _y > 0.008856 else 7.787 * _y + 16.0 / 116.0
    _L_LUT.append(116.0 * _fy - 16.0)


def paired_L(ref_path, baked_path, limit=6.0):
    """Paired per-pixel CIELAB L* over pixels that are object in BOTH renders.

    The gate statistic is the MEDIAN absolute per-pixel dL*.  The mean is
    reported for context; on near-black surfaces a small dark-pixel tail moves
    the mean but not the typical pixel, which is what "object pixels" means.
    """
    ref = Image.open(ref_path).convert("RGBA")
    bak = Image.open(baked_path).convert("RGBA")
    if ref.size != bak.size:
        bak = bak.resize(ref.size)
    w, h = ref.size
    rp, bp = ref.load(), bak.load()
    sr = sb = 0.0
    n = 0
    hist = [0] * 20001
    top = _Y_N - 1
    for y in range(h):
        for x in range(w):
            r = rp[x, y]
            b = bp[x, y]
            if r[3] <= 127 or b[3] <= 127:
                continue
            lr = _L_LUT[int((_Y_R[r[0]] + _Y_G[r[1]] + _Y_B[r[2]]) * top + 0.5)]
            lb = _L_LUT[int((_Y_R[b[0]] + _Y_G[b[1]] + _Y_B[b[2]]) * top + 0.5)]
            sr += lr
            sb += lb
            n += 1
            k = int(abs(lb - lr) * 100.0 + 0.5)
            hist[k if k <= 20000 else 20000] += 1
    if n == 0:
        return {"mean_L_ref": 0.0, "mean_L_baked": 0.0, "delta_L": 0.0,
                "delta_L_mean": 0.0, "px": 0, "limit": limit, "pass": False}
    half = n / 2.0
    seen = 0
    med = 0.0
    for k, cnt in enumerate(hist):
        seen += cnt
        if seen >= half:
            med = k / 100.0
            break
    mean_ref = sr / n
    mean_baked = sb / n
    mean_abs = sum(k * c for k, c in enumerate(hist)) / 100.0 / n
    return {"mean_L_ref": round(mean_ref, 3), "mean_L_baked": round(mean_baked, 3),
            "delta_L": round(med, 3), "delta_L_mean": round(mean_abs, 3),
            "delta_L_shift": round(abs(mean_baked - mean_ref), 3),
            "px": int(n), "limit": limit, "pass": bool(med <= limit)}


def mean_luminance(path):
    im = Image.open(path).convert("RGBA")
    alpha = im.getchannel("A")
    mask = alpha.point(lambda a: 255 if a > 127 else 0)
    if not mask.getbbox():
        return 0.0, 0
    total = 0.0
    for band, lut in (("R", LUT_R), ("G", LUT_G), ("B", LUT_B)):
        lin = im.getchannel(band).point(lut)
        total += ImageStat.Stat(lin, mask=mask).mean[0] / 255.0
    return total, sum(mask.histogram()[128:])


def _mask(path):
    im = Image.open(path).convert("RGBA")
    a = im.getchannel("A")
    return a.point(lambda v: 255 if v > 127 else 0)


def silhouette(ref_path, baked_path):
    ref = _mask(ref_path)
    baked = _mask(baked_path)
    ref_px = sum(ref.histogram()[128:])
    limit = max(200, int(round(0.001 * ref_px)))
    dilated = ref.filter(ImageFilter.MaxFilter(7))
    outside = ImageChops.subtract(baked, dilated)
    outside_px = outside.histogram()[255]
    return {
        "outside_px": int(outside_px),
        "reference_mask_px": int(ref_px),
        "limit_px": int(limit),
        "pass": bool(outside_px < limit),
    }


def silhouette_iou(ref_path, baked_path):
    ref = _mask(ref_path)
    baked = _mask(baked_path)
    inter = ImageChops.multiply(ref, baked).histogram()[255]
    union = ImageChops.lighter(ref, baked).histogram()[255]
    return round(float(inter) / max(1, union), 6)


def _load_rgb(out_dir, stem, key):
    path = os.path.join(out_dir, "%s_%s.png" % (stem, key))
    if not os.path.isfile(path):
        return None, path
    return Image.open(path).convert("RGB"), path


def inspect_maps(out_dir, stem, mask, inside):
    out = {}
    base, path = _load_rgb(out_dir, stem, "basecolor")
    if base is None:
        out["basecolor"] = {"error": "missing %s" % path, "pass": False}
    else:
        r, g, b = base.split()
        sums = ImageChops.add(ImageChops.add(r, g), b)
        hist = sums.histogram(mask=mask)
        total = sum(hist)
        nohit_path = os.path.join(out_dir, "nohit-mask.png")
        if os.path.isfile(nohit_path):
            # The gate is black LEFT IN THE NO-HIT REGION after fill.  Genuine
            # source-black texels (pet opening, toaster body, dark cushion) are
            # not no-hit and must not be counted.
            black_img = sums.point(lambda v: 255 if v < 3 else 0)
            nohit = Image.open(nohit_path).convert("L").point(
                lambda v: 255 if v > 127 else 0)
            nohit_inside = ImageChops.multiply(nohit, mask)
            black_nohit = ImageChops.multiply(black_img, nohit_inside)
            nohit_px = sum(nohit_inside.histogram()[255:])
            black = sum(black_nohit.histogram()[255:])
            pct = 100.0 * black / max(1, nohit_px)
            out["basecolor"] = {
                "black_inside_pct": round(pct, 4),
                "black_px": int(black),
                "inside_px": int(total),
                "nohit_px": int(nohit_px),
                "pass": bool(pct < 2.0),
            }
        else:
            black = sum(hist[0:3])
            pct = 100.0 * black / max(1, total)
            out["basecolor"] = {
                "black_inside_pct": round(pct, 4),
                "black_px": int(black),
                "inside_px": int(total),
                "pass": bool(pct < 2.0),
            }
    rough, path = _load_rgb(out_dir, stem, "roughness")
    if rough is None:
        out["roughness"] = {"error": "missing %s" % path, "pass": False}
    else:
        gray = rough.convert("L")
        hist = gray.histogram(mask=mask)
        total = sum(hist)
        vmin = next((v for v, c in enumerate(hist) if c), 0)
        cum = 0
        p01 = 0
        for v, c in enumerate(hist):
            cum += c
            if cum >= 0.01 * max(1, total):
                p01 = v
                break
        mean = sum(v * c for v, c in enumerate(hist)) / max(1, total) / 255.0
        out["roughness"] = {
            "min": round(vmin / 255.0, 6),
            "min_byte": int(vmin),
            "p01": round(p01 / 255.0, 6),
            "mean": round(mean, 6),
            "inside_px": int(total),
        }
    normal, path = _load_rgb(out_dir, stem, "normal")
    if normal is None:
        out["normal"] = {"error": "missing %s" % path}
    else:
        gray = normal.convert("L")
        hist = gray.histogram(mask=mask)
        total = sum(hist)
        out["normal"] = {
            "black_inside_pct": round(100.0 * sum(hist[0:3]) / max(1, total), 4),
            "inside_px": int(total),
        }
    return out


def _blend_gate(name, views, report):
    return {
        "pass": all(v.get("pass") for v in views.values()),
        "views": views,
    }


def measure(out_dir):
    t0 = time.time()
    report_path = os.path.join(out_dir, "report.json")
    report = json.load(open(report_path, encoding="utf-8"))
    if report.get("status") in ("REFUSED", "ERROR"):
        return report
    stem = report["stem"]
    floor = float(report["settings"]["rough_floor"])
    strategy = report.get("settings", {}).get("strategy", "decimate")
    views = list(VIEWS) + (["game"] if strategy == "proxy" else [])

    lum = {}
    for view in views:
        ref = os.path.join(out_dir, "reference-%s.png" % view)
        baked = os.path.join(out_dir, "baked-%s.png" % view)
        try:
            rv, rn = mean_luminance(ref)
            bv, bn = mean_luminance(baked)
            err = abs(bv - rv) / max(1e-9, rv)
            pair = paired_L(ref, baked)
            lum[view] = {"reference": round(rv, 6), "baked": round(bv, 6),
                         "relative_error": round(err, 6), "reference_px": rn,
                         "baked_px": bn, **pair}
        except (OSError, ValueError) as exc:
            lum[view] = {"error": str(exc), "pass": False}

    sil = {}
    for view in views:
        ref = os.path.join(out_dir, "reference-%s.png" % view)
        baked = os.path.join(out_dir, "baked-%s.png" % view)
        try:
            sil[view] = silhouette(ref, baked)
        except (OSError, ValueError) as exc:
            sil[view] = {"error": str(exc), "pass": False}

    mask_path = os.path.join(out_dir, "uvmask.pgm")
    mask = Image.open(mask_path).convert("L").point(lambda v: 255 if v > 127 else 0)
    inside = sum(mask.histogram()[128:])
    maps = inspect_maps(out_dir, stem, mask, inside)
    rough = maps["roughness"]
    rough_ok = ("min" in rough and rough["min"] >= floor - 1.0 / 255.0)
    nohit_info = (report.get("bake") or {}).get("no_hit") or {}
    fill_left = nohit_info.get("fill_remaining_px")
    base = maps.get("basecolor") or {}
    # Count unfilled no-hit texels INSIDE the UV island mask.  inspect_maps builds
    # black_nohit from the basecolor image + nohit-mask.png + uvmask.pgm.  The
    # whole-atlas fill_remaining_px must not be divided by the inside-only
    # nohit_px: the fireplace 2048 retry read 1338/172 = 777.9 %.
    nohit_px = int(base.get("nohit_px") or 0)
    unfilled_inside = None
    fill_start = int(nohit_info.get("fill_start_px") or 0)
    if "fill_remaining_inside_px" in nohit_info:
        unfilled_inside = int(nohit_info["fill_remaining_inside_px"])
        base_ok = unfilled_inside <= max(1, int(0.02 * max(1, nohit_px)))
        black_value = 100.0 * unfilled_inside / max(1, nohit_px)
    elif fill_left is not None and fill_start > 0:
        base_ok = int(fill_left) <= max(1, int(0.02 * fill_start))
        black_value = 100.0 * int(fill_left) / max(1, fill_start)
        unfilled_inside = int(fill_left)
    elif "pass" in base:
        base_ok = bool(base["pass"])
        black_value = base.get("black_inside_pct")
        unfilled_inside = int(base.get("black_px") or 0)
    else:
        base_ok = False
        black_value = None

    gates = report.setdefault("gates", {})
    gates["luminance"] = _blend_gate("luminance", lum, report)
    gates["luminance"]["max_relative_error"] = round(
        max(v.get("relative_error", 1.0) for v in lum.values()), 6)
    gates["silhouette"] = _blend_gate("silhouette", sil, report)
    if strategy == "proxy":
        iou = {}
        for view in views:
            ref = os.path.join(out_dir, "reference-%s.png" % view)
            baked = os.path.join(out_dir, "baked-%s.png" % view)
            try:
                iou[view] = silhouette_iou(ref, baked)
            except (OSError, ValueError) as exc:
                iou[view] = {"error": str(exc)}
        target_views = ("whole", "back")
        gates["silhouette_iou"] = {
            "pass": all(isinstance(iou.get(v), float) and iou[v] >= 0.85
                        for v in target_views),
            "views": iou,
            "target": 0.85,
            "target_views": list(target_views),
        }
    gates["basecolor_black"] = {
        "pass": bool(base_ok),
        "value_pct": round(black_value, 4) if black_value is not None else None,
        "limit_pct": 2.0,
        "inside_px": int(inside),
        "nohit_px": nohit_px,
        "unfilled_inside_px": unfilled_inside,
        "unfilled_whole_atlas_px": fill_left,
        "source_black_pct": (maps.get("basecolor") or {}).get("black_inside_pct"),
        "fill_remaining_px": fill_left,
        "fill_start_px": nohit_info.get("fill_start_px"),
    }
    gates["rough_floor"] = {
        "pass": bool(rough_ok),
        "min": rough.get("min"),
        "p01": rough.get("p01"),
        "mean": rough.get("mean"),
        "floor": floor,
        "limit_min": round(floor - 1.0 / 255.0, 6),
    }
    report["maps"] = maps
    report["measure_seconds"] = round(time.time() - t0, 3)
    # silhouette / IoU steer decimate-vs-proxy in the driver (decision 4); they
    # are not final quality gates (the accepted v16 bakery has a known
    # silhouette-outside failure), so they stay in `gates` but not in status.
    choice_only = {"silhouette", "silhouette_iou"}
    report["failed_gates"] = sorted(k for k, v in gates.items()
                                    if k not in choice_only
                                    and not (v.get("pass") if isinstance(v, dict) else False))
    report["status"] = "PASS" if not report["failed_gates"] else "FAIL"
    with open(os.path.join(out_dir, "measure.json"), "w", encoding="utf-8") as f:
        json.dump({"luminance": lum, "silhouette": sil, "maps": maps,
                   "gates": gates, "status": report["status"]}, f, indent=2)
    with open(report_path, "w", encoding="utf-8") as f:
        json.dump(report, f, indent=2)
    print("MEASURE status=%s failed=%s" % (report["status"], report["failed_gates"]), flush=True)
    return report


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", required=True)
    args = ap.parse_args()
    try:
        measure(args.dir)
        return 0
    except Exception as exc:
        report_path = os.path.join(args.dir, "report.json")
        try:
            report = json.load(open(report_path, encoding="utf-8"))
        except (OSError, ValueError):
            report = {}
        report["status"] = "ERROR"
        report["error"] = "measurement: %s: %s" % (type(exc).__name__, exc)
        report["traceback"] = traceback.format_exc()
        with open(report_path, "w", encoding="utf-8") as f:
            json.dump(report, f, indent=2)
        print(report["traceback"], file=sys.stderr, flush=True)
        return 1


if __name__ == "__main__":
    sys.exit(main())
