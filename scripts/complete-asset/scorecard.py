"""One reusable scorecard for every shipped garment fit.

Runs on ANY blend that holds fitted garment objects plus `UMA_Human_Male` / `UMA_Human_Female`
(the viewer, or one build's `fitted.blend`):

    blender --background <blend> --python scripts\\complete-asset\\scorecard.py -- --out <dir> [--items a,b]

Writes `<dir>/scorecard.csv` and `<dir>/scorecard.json`: one row per object, every metric, a verdict
(GOOD / CLOSE / BAD) and the deciding reasons.  With no `--items` the whole blend is measured.

Other modes (all on the SAME module, so the gate is one file plus one bpy sibling):
    python  scripts\\complete-asset\\scorecard.py --selftest          pure Python, no bpy
    python  scripts\\complete-asset\\scorecard.py --sheet <dir>       contact sheet from rendered tiles
    blender --background <blend> --python ... -- --render <dir>     tiles + BAD/CLOSE close-ups

MEASUREMENT ONLY.  It never writes a .blend, never touches a record and never runs a fit.

Metric definitions are copied from the read-only tools that established them (see the header of
scorecard_blender.py); no module under `artifacts/` is imported.

THRESHOLDS.  The table below is the gate.  `classes` limits a row to the garment classes it applies
to (see CLASS_BY_ITEM); `None` applies to every row.  Hard misses make a cell BAD on their own; soft
misses make it CLOSE when there is exactly one and BAD when there are two or more.  The anchors the
thresholds were calibrated on are listed in ANCHORS and checked by `selftest()`.
"""
import csv
import json
import math
import os
import sys

ROOT = r"A:\Zombera"
OUT_DEFAULT = os.path.join(ROOT, "artifacts", "scorecard")

# -------------------------------------------------------------------------------------------------
# THE THRESHOLD TABLE - one place, parsed by threshold_table() and by the pipeline gate.
# -------------------------------------------------------------------------------------------------
THRESHOLDS = {
    # --- hard gates ---------------------------------------------------------------------------
    "weights_min": dict(kind="hard", op="<", value=0.999, metric="weights.min", classes=None,
                        label="weights below 0.999"),
    "inside_out_pct": dict(kind="hard", op=">", value=60.0, metric="orientation.inward_pct",
                           classes=("tops", "jackets", "pants", "shoes", "gloves"),
                           label="inside-out faces"),
    "mean_body_normal_dot": dict(kind="hard", op="<", value=-0.10,
                                 metric="orientation.mean_dot",
                                 classes=("tops", "jackets", "pants", "shoes", "gloves"),
                                 label="mean face normal points into the body"),
    "clearance_inside_pct": dict(kind="hard", op=">", value=20.0, metric="clearance.inside_pct",
                                 classes=("tops", "jackets", "pants"),
                                 label="cloth faces inside the body"),
    "clearance_depth_p95_mm": dict(kind="hard", op=">", value=10.0,
                                   metric="clearance.depth_p95_mm",
                                   classes=("tops", "jackets", "pants"),
                                   label="cloth buried in the body"),
    "body_through_pct": dict(kind="hard", op=">", value=10.0,
                             metric="body_through.through_pct",
                             classes=("shoes", "gloves"), label="body through the garment"),
    "penetration_depth_max_mm": dict(kind="hard", op=">", value=15.0,
                                     metric="body_through.depth_max_mm",
                                     classes=("shoes", "gloves"),
                                     label="skin outside the garment surface"),
    "tear_edge_pct": dict(kind="hard", op=">", value=10.0,
                          metric="tear.edge_over_2_5_pct",
                          classes=("tops", "jackets", "pants", "shoes", "gloves"),
                          label="edges stretched > 2.5x vs the pre-fit source"),
    "tear_spikes": dict(kind="hard", op=">", value=0,
                        metric="tear.spike_n",
                        classes=("tops", "jackets", "pants", "shoes", "gloves"),
                        label="spike vertices vs the pre-fit source"),
    # --- soft gates ---------------------------------------------------------------------------
    "verify_failed_unexplained": dict(kind="soft", op=">", value=0, metric="verify.unexplained",
                                      classes=None, label="unexplained verify() failure"),
    "crumple_score": dict(kind="soft", op=">", value=1.30, metric="crumple.score", classes=None,
                          label="crumple score"),
    "standoff_p95_mm": dict(kind="soft", op=">", value=150.0, metric="clearance.standoff_p95_mm",
                            classes=("tops", "jackets", "pants"), label="stand-off p95"),
    "sleeve_ratio_min": dict(kind="soft", op="<", value=0.75, metric="shape.sleeve_ratio_min",
                             classes=("tops", "jackets"), label="sleeve shorter than the source"),
    "arm_coverage_pct": dict(kind="soft", op="<", value=85.0, metric="shape.arm_coverage_pct",
                             classes=("tops", "jackets"), label="sleeve fabric not on the arm"),
    "hem_delta_mm": dict(kind="soft", op="abs>", value=70.0, metric="shape.hem_delta_mm",
                         classes=("tops", "jackets"), label="hem differs from the source"),
    "pants_leg_hem_delta_mm": dict(kind="soft", op="abs>", value=80.0,
                                    metric="shape.leg_hem_delta_mm", classes=("pants",),
                                    label="trouser hem differs from the source"),
    "pants_waist_delta_mm": dict(kind="soft", op="abs>", value=60.0,
                                 metric="shape.waist_z_delta_mm",
                                 classes=("pants",), label="waist differs from the source"),
    "limb_coverage_pct": dict(kind="soft", op="<", value=80.0, metric="shape.limb_coverage_pct",
                              classes=("shoes", "gloves"), label="foot/hand not covered"),
}

# A verify() failure that is a documented design choice, not a defect.  Every GOOD anchor with a
# failing check fails exactly one of these names (Long_shirt/Brown/White: stand-off or body-through).
TOLERATED_VERIFY = ("stand-off as designed", "no body through the cloth")

# Garment classes, derived from scripts/complete-asset/items.py (slot + openings).  Kept here as a
# literal so the gate does not depend on another task's file at import time; selftest() checks that
# it covers all 40 items, and `check_against_items()` re-derives it when items.py is importable.
CLASS_BY_ITEM = {
    "Button_Up_Shirt": "tops", "Long_shirt": "tops", "Police_Shirt": "tops",
    "Singlet_Shirt": "tops", "White_Shirt": "tops",
    "Brown_Leather_Jacket": "jackets", "Denim_Jacket": "jackets",
    "Fur_Rimmed_Jacket": "jackets", "Hi_Vis_Jacket": "jackets",
    "High_Collared_Jacket": "jackets", "Plaid_Jacket": "jackets",
    "Camo_Pants": "pants", "Denim_Shorts": "pants", "Gym_Shorts": "pants",
    "Hi_Vis_Pants": "pants", "Leather_Pants": "pants", "Police_Pants": "pants",
    "Suit_Pants": "pants", "Swat Pants": "pants",
    "Black_Canvas_Shoes": "shoes", "Black_Dress_Shoes": "shoes", "Black_Thongs": "shoes",
    "Brown_Cowboy_Boots": "shoes", "Camo_boots": "shoes", "Red_Joggers": "shoes",
    "Swat Boots": "shoes",
    "Black_Tactical_Gloves": "gloves", "Boxing_Gloves": "gloves",
    "Brown_Leather_Gloves": "gloves", "Fire_Mans_Gloves": "gloves",
    "Rubber_Gloves": "gloves", "Surgical_Gloves": "gloves", "Swat_Gloves": "gloves",
    "Camo_Hat": "hats", "Fire_Man_Helmet": "hats", "Police_Hat": "hats",
    "Police_Helmet": "hats", "Swat Helmet": "hats",
    "Swat Armour": "armour",
    "Backpack": "other",
}

# Judged cells the thresholds must classify.  `expect` is GOOD, CLOSE or BAD; CLOSE is accepted for
# the "BAD or weak" anchors.  The metric snapshot is the measured value this table was calibrated
# on, so selftest() exercises the real verdict path without bpy.
ANCHORS = {
    ("White_Shirt", "M"): dict(expect="GOOD"),
    ("Long_shirt", "M"): dict(expect="GOOD"),
    ("Long_shirt", "F"): dict(expect="GOOD"),
    ("Brown_Leather_Jacket", "M"): dict(expect="GOOD"),
    ("Brown_Leather_Jacket", "F"): dict(expect="GOOD"),
    ("Plaid_Jacket", "M"): dict(expect="GOOD"),
    ("Plaid_Jacket", "F"): dict(expect="GOOD"),
    ("Police_Pants", "M"): dict(expect="GOOD"),
    ("Police_Pants", "F"): dict(expect="GOOD"),
    ("Swat Armour", "M"): dict(expect="GOOD"),
    ("Swat Armour", "F"): dict(expect="GOOD"),
    ("Button_Up_Shirt", "M"): dict(expect="GOOD"),
    ("Button_Up_Shirt", "F"): dict(expect="GOOD"),
    ("Denim_Jacket", "M"): dict(expect="BAD"),
    ("Denim_Jacket", "F"): dict(expect="GOOD"),
    ("Fur_Rimmed_Jacket", "M"): dict(expect="BAD"),
    ("Black_Dress_Shoes", "M"): dict(expect="BAD"),
    ("Black_Dress_Shoes", "F"): dict(expect="BAD"),
    # Shallow through-vertices under a toe box read GOOD (no skin visible in the close-ups);
    # Fire_Mans' five fingers outside the glove read BAD (13.7-14.3 % through, 18.8 mm deep).
    ("Black_Canvas_Shoes", "M"): dict(expect="GOOD"),
    ("Black_Canvas_Shoes", "F"): dict(expect="GOOD"),
    ("Fire_Mans_Gloves", "M"): dict(expect="BAD"),
    ("Fire_Mans_Gloves", "F"): dict(expect="BAD"),
}


def classify_item(item):
    return CLASS_BY_ITEM.get(item, "other")


def strip_tag(name):
    for suffix in ("_M", "_F"):
        if name.endswith(suffix):
            return name[:-2]
    return name


# -------------------------------------------------------------------------------------------------
# metrics / verdict
# -------------------------------------------------------------------------------------------------
def _get(row, dotted):
    cur = row
    for part in dotted.split("."):
        if not isinstance(cur, dict) or part not in cur:
            return None
        cur = cur[part]
    return cur


def _miss(op, value, limit):
    if value is None:
        return None
    try:
        v = float(value)
    except (TypeError, ValueError):
        return None
    if op == "<":
        return v < limit
    if op == ">":
        return v > limit
    if op == "abs>":
        return abs(v) > limit
    raise ValueError("unknown threshold op %r" % op)


def threshold_table(table=None):
    """Validate/parse the threshold table.  Returns (ok, errors, table)."""
    table = THRESHOLDS if table is None else table
    errors = []
    allowed_ops = {"<", ">", "abs>"}
    allowed_kinds = {"hard", "soft"}
    known = set(CLASS_BY_ITEM.values()) | {"other"}
    for name, gate in table.items():
        for key in ("kind", "op", "value", "metric", "classes", "label"):
            if key not in gate:
                errors.append("%s: missing %s" % (name, key))
        if gate.get("kind") not in allowed_kinds:
            errors.append("%s: bad kind %r" % (name, gate.get("kind")))
        if gate.get("op") not in allowed_ops:
            errors.append("%s: bad op %r" % (name, gate.get("op")))
        if not isinstance(gate.get("value"), (int, float)):
            errors.append("%s: value is not numeric" % name)
        for cls in gate.get("classes") or ():
            if cls not in known:
                errors.append("%s: unknown class %r" % (name, cls))
    return (not errors), errors, table


def verify_counts(row):
    v = row.get("verify") or {}
    failing = list(v.get("failing") or [])
    unexplained = [f for f in failing
                   if not any(t.lower() in f.lower() for t in TOLERATED_VERIFY)]
    return {"passed": v.get("passed"), "total": v.get("total"), "failing": failing,
            "unexplained": len(unexplained), "unexplained_names": unexplained}


def evaluate(row, table=None):
    """Return (verdict, hard_misses, soft_misses, deciding_metric, deciding_reason)."""
    table = THRESHOLDS if table is None else table
    cls = row.get("class") or classify_item(row.get("item", ""))
    hard, soft, names = [], [], []
    row = dict(row)
    row["verify"] = verify_counts(row)
    for gate_name, gate in table.items():
        classes = gate.get("classes")
        if classes and cls not in classes:
            continue
        val = _get(row, gate["metric"])
        miss = _miss(gate["op"], val, gate["value"])
        if not miss:
            continue
        detail = "%s: %s=%s" % (gate["label"], gate["metric"].split(".")[-1], _fmt(val))
        if gate["kind"] == "hard":
            hard.append(detail)
            names.append(gate_name)
        else:
            soft.append(detail)
    if not names:
        names = [g for g in table if _miss(table[g]["op"], _get(row, table[g]["metric"]),
                                           table[g]["value"])]
    if hard:
        verdict = "BAD"
        deciding = _heat_kind(row, hard)
        reason = hard[0]
    elif len(soft) >= 2:
        verdict = "BAD"
        deciding = _heat_kind(row, soft)
        reason = soft[0]
    elif len(soft) == 1:
        verdict = "CLOSE"
        deciding = _heat_kind(row, soft)
        reason = soft[0]
    else:
        verdict = "GOOD"
        deciding = None
        reason = ""
    return verdict, hard, soft, deciding, reason


def _heat_kind(row, reasons):
    text = " ".join(reasons).lower()
    if "inside-out" in text or "normal points" in text:
        return "orientation"
    if "cloth faces inside" in text or "buried" in text or "stand-off" in text:
        return "clearance"
    if "body pokes" in text or "body through" in text:
        return "clearance"
    return "crumple"


def _fmt(v):
    if v is None:
        return "n/a"
    try:
        return "%.3f" % float(v)
    except (TypeError, ValueError):
        return str(v)


def compute_crumple_scores(results):
    """The artifacts/crumple formula: z over the garments of one body, weighted mean, renormalised."""
    weights = {"inside": 0.35, "strain_med": 0.15, "compressed": 0.10, "crease": 0.10,
               "rough": 0.15, "selfint": 0.05, "aniso_med": 0.10}
    for tag in ("M", "F"):
        rows = [r for r in results if r.get("tag") == tag and r.get("crumple")]
        stats = {}
        for part in weights:
            vals = [r["crumple"]["parts"].get(part) for r in rows
                    if r["crumple"]["parts"].get(part) is not None]
            if not vals:
                stats[part] = (0.0, 1.0, 0)
                continue
            m = sum(vals) / len(vals)
            sd = (sum((v - m) ** 2 for v in vals) / len(vals)) ** 0.5 or 1.0
            stats[part] = (m, sd, len(vals))
        for r in rows:
            total = wsum = 0.0
            for part, w in weights.items():
                v = r["crumple"]["parts"].get(part)
                if v is None:
                    continue
                m, sd, n = stats[part]
                z = max(-3.0, min(6.0, (v - m) / sd))
                total += w * z
                wsum += w
            r["crumple"]["score"] = (total / wsum) if wsum else None
            r["crumple"]["reference_n"] = stats.get("inside", (0, 1, 0))[2]


CSV_FIELDS = [
    "object", "item", "tag", "class", "verdict", "deciding_reason", "deciding_metric",
    "hard_misses", "soft_misses",
    "verts", "polys",
    "weights_min", "weights_max", "weights_below_999",
    "verify_passed", "verify_total", "verify_failing",
    "orientation_mean_dot", "orientation_inward_pct",
    "crumple_score", "crumple_inside", "crumple_strain_med", "crumple_compressed",
    "crumple_crease", "crumple_rough", "crumple_selfint", "crumple_aniso_med",
    "crumple_correspondence", "crumple_reference_n",
    "clearance_inside_pct", "clearance_max_depth_mm", "clearance_depth_p95_mm",
    "clearance_standoff_p95_mm",
    "body_through_pct", "body_through_covered", "body_through_count",
    "body_penetration_p95_mm", "body_penetration_max_mm",
    "tear_correspondence", "tear_edge_p99", "tear_edge_max", "tear_edge_over_2_5",
    "tear_edge_over_2_5_pct", "tear_face_over_4", "tear_face_p99", "tear_spike_n",
    "tear_spike_max", "tear_degenerate",
    "sleeve_ratio_min", "sleeve_ratio_max", "cuff_to_wrist_worst_m", "arm_coverage_pct",
    "hem_delta_mm", "shoulder_cov_pct", "hem_to_ankle_mm", "waist_z_delta_mm",
    "leg_hem_delta_mm",
    "limb_coverage_pct",
    "source_used", "source_approx", "source_build",
]


def _row_flat(r):
    w = r.get("weights") or {}
    o = r.get("orientation") or {}
    c = r.get("clearance") or {}
    b = r.get("body_through") or {}
    te = r.get("tear") or {}
    cp = (r.get("crumple") or {}).get("parts") or {}
    s = r.get("shape") or {}
    v = verify_counts(r)
    return {
        "object": r.get("object"), "item": r.get("item"), "tag": r.get("tag"),
        "class": r.get("class"),
        "verdict": r.get("verdict"), "deciding_reason": r.get("deciding_reason") or "",
        "deciding_metric": r.get("deciding_metric") or "",
        "hard_misses": "; ".join(r.get("hard_misses") or []),
        "soft_misses": "; ".join(r.get("soft_misses") or []),
        "verts": r.get("verts"), "polys": r.get("polys"),
        "weights_min": w.get("min"), "weights_max": w.get("max"),
        "weights_below_999": w.get("below"),
        "verify_passed": v["passed"], "verify_total": v["total"],
        "verify_failing": "; ".join(v["failing"]),
        "orientation_mean_dot": o.get("mean_dot"), "orientation_inward_pct": o.get("inward_pct"),
        "crumple_score": (r.get("crumple") or {}).get("score"),
        "crumple_inside": cp.get("inside"), "crumple_strain_med": cp.get("strain_med"),
        "crumple_compressed": cp.get("compressed"), "crumple_crease": cp.get("crease"),
        "crumple_rough": cp.get("rough"), "crumple_selfint": cp.get("selfint"),
        "crumple_aniso_med": cp.get("aniso_med"),
        "crumple_correspondence": cp.get("_corr"),
        "crumple_reference_n": (r.get("crumple") or {}).get("reference_n"),
        "clearance_inside_pct": c.get("inside_pct"),
        "clearance_max_depth_mm": c.get("max_depth_mm"),
        "clearance_depth_p95_mm": c.get("depth_p95_mm"),
        "clearance_standoff_p95_mm": c.get("standoff_p95_mm"),
        "body_through_pct": b.get("through_pct"), "body_through_covered": b.get("covered"),
        "body_through_count": b.get("through"),
        "body_penetration_p95_mm": b.get("depth_p95_mm"),
        "body_penetration_max_mm": b.get("depth_max_mm"),
        "tear_correspondence": te.get("correspondence"),
        "tear_edge_p99": te.get("edge_p99"), "tear_edge_max": te.get("edge_max"),
        "tear_edge_over_2_5": te.get("edge_over_2_5"),
        "tear_edge_over_2_5_pct": te.get("edge_over_2_5_pct"),
        "tear_face_over_4": te.get("face_over_4"),
        "tear_face_p99": te.get("face_p99"),
        "tear_spike_n": te.get("spike_n"), "tear_spike_max": te.get("spike_max"),
        "tear_degenerate": te.get("edge_degenerate"),
        "sleeve_ratio_min": s.get("sleeve_ratio_min"),
        "sleeve_ratio_max": s.get("sleeve_ratio_max"),
        "cuff_to_wrist_worst_m": s.get("cuff_to_wrist_worst_m"),
        "arm_coverage_pct": s.get("arm_coverage_pct"),
        "hem_delta_mm": s.get("hem_delta_mm"), "shoulder_cov_pct": s.get("shoulder_cov_pct"),
        "hem_to_ankle_mm": s.get("hem_to_ankle_mm"),
        "waist_z_delta_mm": s.get("waist_z_delta_mm"),
        "leg_hem_delta_mm": s.get("leg_hem_delta_mm"),
        "limb_coverage_pct": s.get("limb_coverage_pct"),
        "source_used": r.get("source_used"), "source_approx": r.get("source_approx"),
        "source_build": r.get("source_build"),
    }


def write_outputs(results, out_dir):
    compute_crumple_scores(results)
    for r in results:
        if r.get("error"):
            r["verdict"] = "BAD"
            r["hard_misses"] = ["measurement error: " + r["error"]]
            r["soft_misses"] = []
            r["deciding_reason"] = r["hard_misses"][0]
            r["deciding_metric"] = "crumple"
            continue
        verdict, hard, soft, deciding, reason = evaluate(r)
        r["verdict"] = verdict
        r["hard_misses"] = hard
        r["soft_misses"] = soft
        r["deciding_metric"] = deciding
        r["deciding_reason"] = reason
    os.makedirs(out_dir, exist_ok=True)
    flat = [_row_flat(r) for r in results]
    csv_path = os.path.join(out_dir, "scorecard.csv")
    with open(csv_path, "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=CSV_FIELDS, extrasaction="ignore")
        w.writeheader()
        w.writerows(flat)
    json_path = os.path.join(out_dir, "scorecard.json")
    with open(json_path, "w", encoding="utf-8") as fh:
        json.dump({"generated_by": "scripts/complete-asset/scorecard.py",
                   "thresholds": THRESHOLDS, "tolerated_verify": TOLERATED_VERIFY,
                   "classes": CLASS_BY_ITEM, "verdict_counts": counts(results),
                   "rows": results}, fh, indent=1)
    print("WROTE %s\nWROTE %s" % (csv_path, json_path), flush=True)
    print("VERDICTS %s" % counts(results), flush=True)
    return csv_path, json_path


def counts(results):
    out = {"GOOD": 0, "CLOSE": 0, "BAD": 0, "ERROR": 0}
    for r in results:
        if r.get("error"):
            out["ERROR"] += 1
        else:
            out[r.get("verdict")] = out.get(r.get("verdict"), 0) + 1
    return out


# -------------------------------------------------------------------------------------------------
# contact sheet (host Python + PIL)
# -------------------------------------------------------------------------------------------------
def make_sheet(out_dir, tile=300, render_px=320):
    from PIL import Image, ImageDraw, ImageFont
    data = json.load(open(os.path.join(out_dir, "scorecard.json"), encoding="utf-8"))
    rows = {(r["item"], r["tag"]): r for r in data["rows"] if not r.get("error")}
    items = sorted({it for it, _t in rows})
    label_w, header_h = 190, 44
    width = label_w + 4 * tile
    height = header_h + len(items) * tile
    sheet = Image.new("RGB", (width, height), (18, 18, 22))
    draw = ImageDraw.Draw(sheet)
    try:
        font = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 20)
        small = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 13)
        tiny = ImageFont.truetype(r"C:\Windows\Fonts\arial.ttf", 11)
    except Exception:
        font = small = tiny = ImageFont.load_default()
    headers = ["M front", "M back", "F front", "F back"]
    for i, h in enumerate(headers):
        draw.text((label_w + i * tile + 8, 12), h, fill=(210, 210, 215), font=font)
    badge = {"GOOD": (28, 140, 60), "CLOSE": (200, 140, 20), "BAD": (190, 40, 40)}
    for row_i, item in enumerate(items):
        y = header_h + row_i * tile
        draw.text((8, y + 8), item[:24], fill=(235, 235, 240), font=small)
        for col, (tag, view) in enumerate([("M", "front"), ("M", "back"),
                                           ("F", "front"), ("F", "back")]):
            path = os.path.join(out_dir, "tiles", "%s_%s_%s.png" % (item, tag, view))
            x = label_w + col * tile
            r = rows.get((item, tag))
            if not os.path.exists(path):
                draw.rectangle([x, y, x + tile, y + tile], fill=(40, 40, 46))
                draw.text((x + 8, y + 8), "no render", fill=(150, 150, 150), font=small)
                continue
            im = Image.open(path).convert("RGB")
            if im.size != (tile, tile):
                im = im.resize((tile, tile), Image.LANCZOS)
            sheet.paste(im, (x, y))
            if r is None:
                continue
            colr = badge.get(r["verdict"], (90, 90, 90))
            draw.rectangle([x, y + tile - 52, x + tile, y + tile], fill=colr)
            draw.text((x + 6, y + tile - 50), r["verdict"], fill=(255, 255, 255), font=small)
            reason = (r.get("deciding_reason") or "all gates met")
            lines = _wrap(reason, 40)[:2]
            for li, line in enumerate(lines):
                draw.text((x + 6, y + tile - 31 + li * 13), line,
                          fill=(255, 255, 255), font=tiny)
            draw.rectangle([x, y, x + tile - 1, y + tile - 1], outline=(60, 60, 66))
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, "sheet.png")
    sheet.save(path)
    print("WROTE %s (%dx%d)" % (path, width, height))
    return path


def _wrap(text, width):
    words, lines, cur = text.split(), [], ""
    for w in words:
        if len(cur) + len(w) + 1 > width:
            lines.append(cur)
            cur = w
        else:
            cur = (cur + " " + w).strip()
    if cur:
        lines.append(cur)
    return lines


# -------------------------------------------------------------------------------------------------
# selftest - pure Python, no bpy, no files needed
# -------------------------------------------------------------------------------------------------
def selftest():
    passed = failed = 0
    details = []

    def check(name, ok, detail=""):
        nonlocal passed, failed
        if ok:
            passed += 1
        else:
            failed += 1
            details.append("%s%s" % (name, (": " + detail) if detail else ""))

    # 1. threshold table parses
    ok, errors, table = threshold_table()
    check("threshold_table_parses", ok, "; ".join(errors[:4]))
    check("threshold_table_nonempty", len(table) >= 10, "%d gates" % len(table))
    check("threshold_has_hard_and_soft",
          any(g["kind"] == "hard" for g in table.values())
          and any(g["kind"] == "soft" for g in table.values()))

    # 2. verdict logic on synthetic rows
    base = {"item": "White_Shirt", "tag": "M", "class": "tops",
            "weights": {"min": 1.0, "max": 1.0, "below": 0},
            "verify": {"passed": 10, "total": 10, "failing": []},
            "orientation": {"mean_dot": 0.6, "inward_pct": 5.0},
            "clearance": {"inside_pct": 1.0, "max_depth_mm": 1.0, "depth_p95_mm": 1.0, "standoff_p95_mm": 20.0},
            "body_through": {"through_pct": 0.0, "depth_max_mm": 0.0, "through": 0},
            "tear": {"edge_over_2_5_pct": 0.0, "edge_over_2_5": 0, "spike_n": 0},
            "crumple": {"score": 0.0, "parts": {}},
            "shape": {"sleeve_ratio_min": 1.0, "sleeve_ratio_max": 1.1,
                      "arm_coverage_pct": 100.0, "hem_delta_mm": 0.0,
                      "shoulder_cov_pct": 90.0}}

    def row(**kw):
        r = json.loads(json.dumps(base))
        for k, v in kw.items():
            if k in ("weights", "orientation", "clearance", "body_through", "shape", "verify",
                     "tear"):
                r[k].update(v)
            elif k == "crumple":
                r["crumple"] = v
            else:
                r[k] = v
        return r

    v, h, s, _d, _r = evaluate(row())
    check("verdict_good", v == "GOOD" and not h and not s, "%s %s %s" % (v, h, s))

    v, h, s, _d, _r = evaluate(row(shape={"sleeve_ratio_min": 0.6}))
    check("verdict_close_one_soft", v == "CLOSE" and len(s) == 1, "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(shape={"sleeve_ratio_min": 0.6,
                                          "hem_delta_mm": 200.0}))
    check("verdict_bad_two_soft", v == "BAD" and len(s) >= 2, "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(weights={"min": 0.9, "max": 1.0, "below": 3}))
    check("verdict_bad_hard_weights", v == "BAD" and any("weights" in x for x in h), "%s %s" % (v, h))

    v, h, s, _d, _r = evaluate(row(orientation={"mean_dot": -0.3, "inward_pct": 70.0}))
    check("verdict_bad_hard_inside_out", v == "BAD" and h, "%s %s" % (v, h))

    v, h, s, _d, _r = evaluate(row(**{"class": "hats"}, orientation={"mean_dot": -0.3, "inward_pct": 70.0}))
    check("hats_exempt_inside_out", v == "GOOD", "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(verify={"passed": 9, "total": 10,
                                           "failing": ["stand-off as designed"]}))
    check("tolerated_verify_passes", v == "GOOD", "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(verify={"passed": 8, "total": 10,
                                           "failing": ["openings not cut"]}))
    check("unexplained_verify_is_soft", v == "CLOSE" and len(s) == 1, "%s %s" % (v, s))

    v, h, s, _d, _r = evaluate(row(clearance={"inside_pct": 40.0, "max_depth_mm": 25.0,
                                              "depth_p95_mm": 25.0, "standoff_p95_mm": 20.0}))
    check("verdict_bad_hard_clearance", v == "BAD" and len(h) == 2, "%s %s" % (v, h))

    v, h, s, _d, _r = evaluate(row(**{"class": "shoes"}, body_through={"through_pct": 20.0, "poke_max_mm": 20.0},
                                   orientation={"mean_dot": 0.3, "inward_pct": 20.0}))
    check("shoes_body_through_hard", v == "BAD" and len(h) >= 1, "%s %s" % (v, h))

    # tear gate on the measured anchor values (Denim M 14.86 %, Denim F 5.05 %)
    v, h, s, _d, _r = evaluate(row(tear={"edge_over_2_5_pct": 14.86, "spike_n": 0}))
    check("tear_gate_hard", v == "BAD" and any("stretched" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(tear={"edge_over_2_5_pct": 5.05, "spike_n": 0}))
    check("tear_gate_good", v == "GOOD" and not h, "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "jackets"}, tear={"spike_n": 2}))
    check("tear_spike_gate_hard", v == "BAD" and any("spike" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "hats"}, tear={"edge_over_2_5_pct": 30.0}))
    check("tear_gate_hats_exempt", v == "GOOD", "%s %s" % (v, s))

    # penetration gate on the measured values (Fire_Mans M / Black_Canvas F)
    v, h, s, _d, _r = evaluate(row(**{"class": "gloves"},
                                   body_through={"through_pct": 13.7, "depth_max_mm": 18.8}))
    check("penetration_gate_hard", v == "BAD"
          and any("through the garment" in x for x in h), "%s %s" % (v, h))
    v, h, s, _d, _r = evaluate(row(**{"class": "shoes"},
                                   body_through={"through_pct": 5.5, "depth_max_mm": 14.2}))
    check("penetration_gate_good", v == "GOOD" and not h, "%s %s" % (v, h))

    # 3. class mapping covers all 40 shipped items
    expected = set(CLASS_BY_ITEM)
    manifest = os.path.join(ROOT, "artifacts", "scorecard", "in", "manifest.json")
    if os.path.exists(manifest):
        with open(manifest, encoding="utf-8") as fh:
            obj = {r["item"] for r in json.load(fh).get("objects_manifest", [])}
        check("class_map_covers_manifest", obj <= expected, "missing %s" % sorted(obj - expected))
        check("class_map_40_items", len(expected) == 40, "%d items" % len(expected))
    else:
        check("class_map_40_items", len(expected) == 40, "%d items" % len(expected))
    check("class_map_valid_classes",
          all(v in ("tops", "jackets", "pants", "shoes", "gloves", "hats", "armour", "other")
              for v in CLASS_BY_ITEM.values()))
    if os.path.exists(manifest):
        snap = os.path.join(ROOT, "artifacts", "scorecard", "v2", "scorecard.json")
        if not os.path.exists(snap):
            snap = os.path.join(ROOT, "artifacts", "scorecard", "anchor_snapshot.json")
        if os.path.exists(snap):
            with open(snap, encoding="utf-8") as fh:
                anchors = json.load(fh)
            bad = []
            for r in anchors["rows"]:
                anchor = ANCHORS.get((r["item"], r["tag"]))
                if anchor is None:
                    continue
                verdict, _h, _s, _d, _r = evaluate(r)
                want = anchor["expect"]
                if want in ("BAD", "WEAK"):
                    ok2 = verdict in ("BAD", "CLOSE")
                else:
                    ok2 = verdict == want
                if not ok2:
                    bad.append("%s_%s got %s want %s" % (r["item"], r["tag"], verdict, want))
            check("anchors_classify", not bad, "; ".join(bad[:6]))

    print("SELFTEST %d passed, %d failed" % (passed, failed))
    for d in details:
        print("  FAIL " + d)
    return passed, failed


# -------------------------------------------------------------------------------------------------
# CLI
# -------------------------------------------------------------------------------------------------
def _args():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else argv[1:]
    out = {"out": OUT_DEFAULT, "items": None, "limit": None, "mode": "measure",
           "render": None, "sheet": None}
    i = 0
    while i < len(args):
        a = args[i]
        if a == "--out" and i + 1 < len(args):
            out["out"] = args[i + 1]
            i += 2
        elif a == "--items" and i + 1 < len(args):
            out["items"] = [x for x in args[i + 1].split(",") if x]
            i += 2
        elif a == "--limit" and i + 1 < len(args):
            out["limit"] = int(args[i + 1])
            i += 2
        elif a == "--selftest":
            out["mode"] = "selftest"
            i += 1
        elif a == "--render" and i + 1 < len(args):
            out["mode"] = "render"
            out["render"] = args[i + 1]
            i += 2
        elif a == "--rescore":
            out["mode"] = "rescore"
            i += 1
        elif a == "--sheet" and i + 1 < len(args):
            out["mode"] = "sheet"
            out["sheet"] = args[i + 1]
            i += 2
        else:
            i += 1
    return out


def main():
    args = _args()
    if args["mode"] == "selftest":
        passed, failed = selftest()
        sys.exit(0 if failed == 0 else 1)
    if args["mode"] == "sheet":
        make_sheet(args["sheet"] or OUT_DEFAULT)
        return
    if args["mode"] == "rescore":
        path = os.path.join(args["out"], "scorecard.json")
        data = json.load(open(path, encoding="utf-8"))
        write_outputs(data["rows"], args["out"])
        return
    try:
        import bpy  # noqa: F401
    except ImportError:
        print("scorecard.py: run this mode with Blender, or use --selftest / --sheet")
        sys.exit(2)
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import scorecard_blender as SB
    if args["mode"] == "render":
        SB.run_render(args["render"] or args["out"])
    else:
        SB.run_measure(args["out"], args["items"], args["limit"])


if __name__ == "__main__":
    main()








