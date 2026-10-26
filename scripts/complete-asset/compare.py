"""Compare one garment's fit between two builds: table, fingerprints, spec diff, sheet.

    python scripts\\complete-asset\\compare.py <item> <buildA> <buildB> [--out DIR] [--no-render]

Either build may be `good`, which resolves to the item's recorded good build in
`garment_records.json` (written by garment_record.py).

Output (default `artifacts/garment-record/compare/<item>-<A>-vs-<B>/`):
  compare.md   per-body check table with values and OK/FAIL for both builds, totals,
               fitted-vs-inherited evidence, vertex fingerprints and a spec diff
  sheet.png    rows Male/Female, columns A front|3q|back then B front|3q|back

Pure Python: Blender is launched headless for fingerprints and for the six views of
each build; the sheet is composed with PIL. The fitted .blend files are only read.

Prints ONE summary line on stdout:
  COMPARE|<item>|A=<n> <passed>/<exp>|B=<n> <passed>/<exp>|sha_M=<same|diff>|sha_F=<same|diff>|spec_diff=<k keys>
"""
import argparse
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import garment_record as gr  # noqa: E402

from PIL import Image, ImageDraw, ImageFont  # noqa: E402

RENDER = os.path.join(gr.REPO, "scripts", "blender", "render_fit_views.py")
VIEWS = ("front", "three_quarter", "back")
BODY_TAG = {"Male": "M", "Female": "F"}
CELL = 420
LABEL_H = 24


def log(message):
    print(message, file=sys.stderr, flush=True)


def load_record(item):
    try:
        with open(gr.OUT_JSON, encoding="utf-8") as handle:
            data = json.load(handle)
    except (OSError, ValueError):
        raise SystemExit("no garment_records.json; run garment_record.py first")
    for rec in data.get("items", []):
        if rec["item"] == item:
            return rec
    raise SystemExit("item %r is not in garment_records.json" % item)


def resolve_build(value, item):
    if str(value).lower() == "good":
        rec = load_record(item)
        if rec.get("good_build") is None:
            raise SystemExit("%r has no good build (status=%s): %s"
                             % (item, rec.get("status"), rec.get("reason")))
        return int(rec["good_build"])
    try:
        return int(value)
    except ValueError:
        raise SystemExit("build must be an integer or 'good', not %r" % value)


def build_info(number):
    build_dir = os.path.join(gr.ROOT, "build%d" % number)
    if not os.path.isdir(os.path.join(build_dir, "steps", "04-fit")):
        raise SystemExit("build%d has no steps/04-fit" % number)
    return gr.BuildInfo(number, build_dir)


def evidence(build, item, record=None):
    # Pass the current expected set so a shipped build whose report was overwritten can show
    # its run.log verdict as counts (e.g. build218's Police rows) instead of a bare 0/0.
    cand = gr.candidate(build, item, gr.expected_per_body(item))
    shipped = bool(record and record.get("status") == "shipped"
                   and record.get("good_build") == build.number)
    if shipped:
        # The record proves this build by the clothes-base SHA1, not by a report row. Say so
        # here, or the sheet labels the shipped build "inherited" and contradicts the record.
        checks = {}
        for body in ("Male", "Female"):
            stored = (record.get("checks") or {}).get(body) or {}
            failing = list(stored.get("failing") or [])
            checks[body] = {
                "passed": stored.get("passed", 0),
                "expected": stored.get("expected", 0),
                "failing": failing,
                "rows": [{"check": name.rsplit(": ", 1)[-1], "status": "FAIL",
                          "value": "recorded failing check"} for name in failing],
            }
        label = "shipped by SHA1 match against clothes-base"
        if cand is not None:
            label += " (%s)" % cand["evidence"]
        return {"fitted": True, "label": label, "checks": checks,
                "total": build.report_total, "cand": cand}
    if cand is None:
        return {"fitted": False, "label": "inherited (not named in report/spec/run log)",
                "checks": {}, "total": build.report_total, "cand": None}
    return {"fitted": True, "label": "fitted (%s)" % cand["evidence"],
            "checks": cand["checks"], "total": build.report_total, "cand": cand}


def item_totals(checks):
    passed = sum(checks.get(b, {}).get("passed", 0) for b in ("Male", "Female"))
    expected = sum(checks.get(b, {}).get("expected", 0) for b in ("Male", "Female"))
    return passed, expected


def fingerprint(blend, item):
    cmd = [gr.BLENDER, "--background", blend, "--python", gr.FINGERPRINT,
           "--", "--item", item]
    log("fingerprint: %s" % blend)
    try:
        proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=300)
        text = proc.stdout.decode("utf-8", errors="replace")
    except (OSError, subprocess.SubprocessError) as exc:
        return {"M": {"error": str(exc)}, "F": {"error": str(exc)}}
    for line in reversed(text.splitlines()):
        if line.startswith("{") and '"objects"' in line:
            try:
                return json.loads(line)["objects"]
            except ValueError:
                break
    return {"M": {"error": "no JSON"}, "F": {"error": "no JSON"}}


def render(blend, item, number, out_dir, side, frame_json):
    cmd = [gr.BLENDER, "--background", blend, "--python", RENDER,
           "--", "--item", item, "--out", out_dir, "--side", side,
           "--build", str(number), "--frame-json", frame_json,
           "--views", ",".join(VIEWS)]
    log_path = os.path.join(out_dir, "render_%s.log" % side)
    log("render %s: %s" % (side, blend))
    with open(log_path, "wb") as handle:
        subprocess.run(cmd, stdout=handle, stderr=subprocess.STDOUT, timeout=900)


def measure(blend, item, number, out_dir, side, frame_json):
    cmd = [gr.BLENDER, "--background", blend, "--python", RENDER,
           "--", "--item", item, "--out", out_dir, "--side", side,
           "--build", str(number), "--frame-json", frame_json,
           "--measure-only", "--views", ",".join(VIEWS)]
    log_path = os.path.join(out_dir, "measure_%s.log" % side)
    log("measure %s: %s" % (side, blend))
    with open(log_path, "wb") as handle:
        subprocess.run(cmd, stdout=handle, stderr=subprocess.STDOUT, timeout=300)
    try:
        with open(frame_json, encoding="utf-8") as handle:
            return json.load(handle)
    except (OSError, ValueError):
        return None


def union_frames(a_frames, b_frames, item):
    """Shared orthographic box: the union of both builds' garment boxes.

    A build whose garment is one glove (build242's pre-fused pair) and a build
    with the pair span very different boxes; the union keeps both fully in shot
    and gives both the SAME camera, which is the point of the sheet.
    """
    out = {"item": item, "views": list(VIEWS), "bodies": {}}
    for tag in ("M", "F"):
        a_body = (a_frames or {}).get("bodies", {}).get(tag, {})
        b_body = (b_frames or {}).get("bodies", {}).get(tag, {})
        out["bodies"][tag] = {}
        for view in VIEWS:
            fa = a_body.get(view) or b_body.get(view)
            fb = b_body.get(view) or a_body.get(view)
            if not fa or not fb:
                continue
            lo, hi = [], []
            for i in range(3):
                ca = fa["centre"][i] - fa["ortho_scale"] / 2.0
                cb = fb["centre"][i] - fb["ortho_scale"] / 2.0
                da = fa["centre"][i] + fa["ortho_scale"] / 2.0
                db = fb["centre"][i] + fb["ortho_scale"] / 2.0
                lo.append(min(ca, cb))
                hi.append(max(da, db))
            out["bodies"][tag][view] = {
                "centre": [round((lo[i] + hi[i]) / 2.0, 6) for i in range(3)],
                "ortho_scale": round(max(hi[i] - lo[i] for i in range(3)) * 1.03, 6),
            }
    return out


def spec_diff(a_entry, b_entry):
    if not a_entry and not b_entry:
        return [], True
    keys = sorted(set(a_entry or {}) | set(b_entry or {}))
    missing = object()
    rows = []
    for key in keys:
        av = (a_entry or {}).get(key, missing)
        bv = (b_entry or {}).get(key, missing)
        if av is missing or bv is missing or av != bv:
            rows.append((key, "<missing>" if av is missing else av,
                         "<missing>" if bv is missing else bv))
    return rows, False


def check_table(lines, body, a_ev, b_ev):
    a_rows = a_ev["checks"].get(body, {}).get("rows", [])
    b_rows = b_ev["checks"].get(body, {}).get("rows", [])
    a_map = {row["check"]: row for row in a_rows}
    b_map = {row["check"]: row for row in b_rows}
    names = list(a_map) + [n for n in b_map if n not in a_map]
    lines.append("### %s" % body)
    lines.append("")
    if not names:
        lines.append("_No checks: the item was not fitted in either build._" if
                     not a_ev["fitted"] and not b_ev["fitted"] else "_No recorded checks._")
        lines.append("")
        return
    lines.append("| check | A value | A | B value | B |")
    lines.append("|---|---|---|---|---|")
    for name in names:
        a = a_map.get(name)
        b = b_map.get(name)
        av = (a or {}).get("value", "-")
        bv = (b or {}).get("value", "-")
        lines.append("| %s | %s | %s | %s | %s |" % (
            name, av.replace("|", "/"), (a or {}).get("status", "-"),
            bv.replace("|", "/"), (b or {}).get("status", "-")))
    ap = a_ev["checks"].get(body, {}).get("passed", 0)
    ae = a_ev["checks"].get(body, {}).get("expected", 0)
    bp = b_ev["checks"].get(body, {}).get("passed", 0)
    be = b_ev["checks"].get(body, {}).get("expected", 0)
    lines.append("| **totals** | **%d/%d** | | **%d/%d** | |" % (ap, ae, bp, be))
    lines.append("")


def compose_sheet(out_dir, item, a_num, b_num):
    font = None
    for path in (r"C:\Windows\Fonts\segoeui.ttf", r"C:\Windows\Fonts\arial.ttf"):
        if os.path.isfile(path):
            font = ImageFont.truetype(path, 14)
            break
    if font is None:
        font = ImageFont.load_default()
    sheet = Image.new("RGB", (CELL * 6, (CELL + LABEL_H) * 2), (26, 27, 30))
    draw = ImageDraw.Draw(sheet)
    for r, body in enumerate(("Male", "Female")):
        tag = BODY_TAG[body]
        for c, (side, number) in enumerate((("A", a_num), ("B", b_num))):
            for k, view in enumerate(VIEWS):
                col = c * 3 + k
                x = col * CELL
                y = r * (CELL + LABEL_H)
                label = "%s %s build%s %s" % (item, body, number, view)
                draw.rectangle([x, y, x + CELL, y + LABEL_H], fill=(40, 42, 46))
                draw.text((x + 6, y + 4), label, fill=(235, 235, 235), font=font)
                path = os.path.join(out_dir, "%s_%s_%s.png" % (side, tag, view))
                if os.path.isfile(path):
                    with Image.open(path) as img:
                        img = img.convert("RGB").resize((CELL, CELL), Image.LANCZOS)
                        sheet.paste(img, (x, y + LABEL_H))
                else:
                    draw.rectangle([x, y + LABEL_H, x + CELL, y + LABEL_H + CELL],
                                   fill=(70, 40, 40))
                    draw.text((x + 12, y + LABEL_H + 12), "missing render",
                              fill=(255, 220, 220), font=font)
    sheet_path = os.path.join(out_dir, "sheet.png")
    sheet.save(sheet_path)
    return sheet_path


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("item")
    ap.add_argument("build_a")
    ap.add_argument("build_b")
    ap.add_argument("--out", default="")
    ap.add_argument("--no-render", action="store_true")
    opts = ap.parse_args()

    item = opts.item
    a_num = resolve_build(opts.build_a, item)
    b_num = resolve_build(opts.build_b, item)
    a = build_info(a_num)
    b = build_info(b_num)
    record = load_record(item)
    a_ev = evidence(a, item, record)
    b_ev = evidence(b, item, record)
    out_dir = opts.out or os.path.join(gr.REPO, "artifacts", "garment-record", "compare",
                                       "%s-%d-vs-%d" % (item, a_num, b_num))
    os.makedirs(out_dir, exist_ok=True)

    a_blend = a.fitted_blend
    b_blend = b.fitted_blend
    fp_a = fingerprint(a_blend, item)
    fp_b = fingerprint(b_blend, item)

    a_entry = a.spec_by_item.get(item)
    b_entry = b.spec_by_item.get(item)
    diff_rows, both_missing = spec_diff(a_entry, b_entry)

    ap_, ae_ = item_totals(a_ev["checks"])
    bp_, be_ = item_totals(b_ev["checks"])
    sha = {}
    for tag in ("M", "F"):
        av = (fp_a.get(tag) or {}).get("sha1")
        bv = (fp_b.get(tag) or {}).get("sha1")
        sha[tag] = "same" if av and av == bv else "diff"

    if not opts.no_render:
        frame_json = os.path.join(out_dir, "frame.json")
        if os.path.isfile(frame_json):
            os.remove(frame_json)
        a_frame = measure(a_blend, item, a_num, out_dir, "A",
                          os.path.join(out_dir, "frame_A.json"))
        b_frame = measure(b_blend, item, b_num, out_dir, "B",
                          os.path.join(out_dir, "frame_B.json"))
        with open(frame_json, "w", encoding="utf-8") as handle:
            json.dump(union_frames(a_frame, b_frame, item), handle, indent=1, sort_keys=True)
        render(a_blend, item, a_num, out_dir, "A", frame_json)
        render(b_blend, item, b_num, out_dir, "B", frame_json)
        compose_sheet(out_dir, item, a_num, b_num)

    lines = ["# %s: build %d vs build %d" % (item, a_num, b_num), "",
             "Generated by `scripts/complete-asset/compare.py`. Build A is the left three",
             "columns of `sheet.png`, build B the right three.", "",
             "| | A | B |", "|---|---|---|",
             "| build | %d | %d |" % (a_num, b_num),
             "| evidence | %s | %s |" % (a_ev["label"], b_ev["label"]),
             "| item checks | %d/%d | %d/%d |" % (ap_, ae_, bp_, be_),
             "| whole-run checks | %s | %s |" % (
                 "%d/%d" % a.report_total if a.report_total else "-",
                 "%d/%d" % b.report_total if b.report_total else "-"),
             "| fitted.blend | `%s` | `%s` |" % (a_blend, b_blend), ""]

    lines.append("## Checks")
    lines.append("")
    for body in ("Male", "Female"):
        check_table(lines, body, a_ev, b_ev)

    lines += ["## Vertex fingerprints", "",
              "SHA1 contract: `sha1(for v in vertices: \"%.9f %.9f %.9f\\n\" % local co)`"
              " (the `artifacts/long-female/sha_verts.py` contract).", "",
              "| body | A object | A verts | A polys | A SHA1 | B object | B verts | B polys | B SHA1 | verdict |",
              "|---|---|---|---|---|---|---|---|---|---|"]
    for tag in ("M", "F"):
        a_obj = fp_a.get(tag) or {}
        b_obj = fp_b.get(tag) or {}
        lines.append("| %s | %s | %s | %s | `%s` | %s | %s | %s | `%s` | %s |" % (
            tag, a_obj.get("object", "-"), a_obj.get("verts", "-"), a_obj.get("polys", "-"),
            a_obj.get("sha1", a_obj.get("error", "-")),
            b_obj.get("object", "-"), b_obj.get("verts", "-"), b_obj.get("polys", "-"),
            b_obj.get("sha1", b_obj.get("error", "-")),
            "IDENTICAL" if sha[tag] == "same" else "DIFFERENT"))
    lines += ["", "## Spec diff", ""]
    if both_missing:
        lines += ["_Neither build has a spec entry for %s (not refitted in either)._"
                  % item, ""]
    elif not diff_rows:
        lines += ["_No differing keys: the two spec entries are identical._", ""]
    else:
        lines += ["Every key whose value differs between A's and B's `spec.json` entry.",
                  "A missing row means that build did not refit the item.", "",
                  "| key | A | B |", "|---|---|---|"]
        for key, av, bv in diff_rows:
            lines.append("| %s | %s | %s |" % (
                key, json.dumps(av, sort_keys=True), json.dumps(bv, sort_keys=True)))
        lines.append("")
    if not opts.no_render:
        lines += ["## Sheet", "", "`sheet.png` - rows Male/Female, columns A front|3q|back then "
                  "B front|3q|back.", ""]
    with open(os.path.join(out_dir, "compare.md"), "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))

    print("COMPARE|%s|A=%d %d/%d|B=%d %d/%d|sha_M=%s|sha_F=%s|spec_diff=%d keys"
          % (item, a_num, ap_, ae_, b_num, bp_, be_, sha["M"], sha["F"], len(diff_rows)))


if __name__ == "__main__":
    main()
