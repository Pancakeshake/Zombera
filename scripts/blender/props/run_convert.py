"""Repeatable convert driver: one Blender job per prop, probe -> bake -> gates -> stage."""
import argparse
import csv
import json
import os
import shutil
import subprocess
import sys
import threading
import time
import traceback

ROOT = r"A:\Zombera"
PILOT = os.path.join(ROOT, r"artifacts\prop-bake\_pipeline-pilot")
CAT = os.path.join(ROOT, r"artifacts\asset-library\discovery\catalogue.csv")
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
BAKE = os.path.join(ROOT, r"scripts\blender\props\prop_bake.py")
MODELS = r"D:\Condran_Game_Assets\Models"
LOCK = threading.Lock()


def machine_blenders():
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq blender.exe"],
                         capture_output=True, text=True)
    return sum(1 for line in out.stdout.splitlines() if "blender.exe" in line.lower())


def _pid_alive(pid):
    if pid <= 0:
        return False
    import ctypes
    from ctypes import wintypes
    k = ctypes.windll.kernel32
    h = k.OpenProcess(0x1000, False, int(pid))  # PROCESS_QUERY_LIMITED_INFORMATION
    if not h:
        return False
    try:
        code = wintypes.DWORD()
        if k.GetExitCodeProcess(h, ctypes.byref(code)):
            return code.value == 259  # STILL_ACTIVE
        return False
    finally:
        k.CloseHandle(h)


def acquire_driver_lock(work_root):
    """One driver per work root: a live lock refuses, a dead one is renamed.

    Two concurrent drivers on one work root used to rename each other's
    `decimate` folders (PermissionError) and lose the run.
    """
    os.makedirs(work_root, exist_ok=True)
    path = os.path.join(work_root, ".driver.lock")
    for _ in range(2):
        try:
            fd = os.open(path, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
        except FileExistsError:
            old = {}
            try:
                old = json.load(open(path, encoding="utf-8"))
            except Exception:
                pass
            if _pid_alive(int(old.get("pid") or 0)):
                print("REFUSED: driver pid %s already owns %s" % (old.get("pid"), path),
                      flush=True)
                return None
            ts = time.strftime("%Y%m%d-%H%M%S")
            stale = "%s.stale-%s" % (path, ts)
            n = 1
            while os.path.exists(stale):
                stale = "%s.stale-%s-%d" % (path, ts, n)
                n += 1
            try:
                os.rename(path, stale)
            except OSError:
                print("REFUSED: stale lock %s could not be renamed" % path, flush=True)
                return None
            continue
        with os.fdopen(fd, "w") as f:
            json.dump({"pid": os.getpid(), "started": time.time(),
                       "argv": sys.argv[1:]}, f)
        print("LOCK %s pid=%d" % (path, os.getpid()), flush=True)
        return path
    return None


def release_driver_lock(path):
    if not path or not os.path.exists(path):
        return
    done = "%s.done-%s" % (path, time.strftime("%Y%m%d-%H%M%S"))
    try:
        os.rename(path, done)
    except OSError:
        pass



def safe(s):
    return "".join(c if c.isalnum() or c in "-_." else "_" for c in s)


def read_rows():
    return {r["stem"]: r for r in csv.DictReader(open(CAT, encoding="utf-8-sig"))}


def stage_dirs(row):
    rel = row["relpath"].replace("/", "\\")
    parts = rel.split("\\")
    cat = parts[0] if parts else row["category"]
    sub = parts[1] if len(parts) > 2 else cat
    return cat, sub


def run_bake(row, out, strategy, args):
    target = (int(row["target_tris_min"]) + int(row["target_tris_max"])) // 2
    cmd = [BLENDER, "--background", "--factory-startup", "--python", BAKE, "--",
           "--fbx", os.path.join(MODELS, row["relpath"]), "--out", out,
           "--strategy", strategy, "--size", str(int(float(row["texture_size"]))),
           "--device", "cpu", "--samples", "16", "--scale", str(float(row["scale_factor"])),
           "--category", row["category"]]
    if strategy == "proxy":
        cmd += ["--max-tris", row["target_tris_max"], "--min-tris", row["target_tris_min"]]
    else:
        cmd += ["--target", str(target),
                "--max-tris", row["target_tris_max"],
                "--min-tris", row["target_tris_min"]]
    while machine_blenders() >= args.machine_cap:
        time.sleep(5)
    t0 = time.time()
    timeout = 1800
    try:
        p = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout)
        rc, sout, serr = p.returncode, p.stdout or "", p.stderr or ""
    except subprocess.TimeoutExpired as exc:
        rc = 124
        sout = exc.stdout if isinstance(exc.stdout, str) else ""
        serr = (exc.stderr if isinstance(exc.stderr, str) else "") + \
            "\nTIMEOUT after %d s" % timeout
    log = os.path.join(out, "bake.log")
    os.makedirs(out, exist_ok=True)
    open(log, "w", encoding="utf-8", errors="ignore").write(
        sout[-200000:] + "\n" + serr[-50000:])
    return rc, time.time() - t0


QUALITY_PREFIXES = ("visible", "no_hit", "luminance", "proxy_distance",
                    "max_distance", "budget_spike", "silhouette")


def _is_quality(fail):
    return any(fail == p or fail.startswith(p) for p in QUALITY_PREFIXES)


def write_stage(out, key, data):
    d = os.path.join(out, "stages")
    os.makedirs(d, exist_ok=True)
    with open(os.path.join(d, key + ".json"), "w", encoding="utf-8") as f:
        json.dump(data, f, indent=2)


def gate_row(row, out):
    rp = os.path.join(out, "report.json")
    if not os.path.isfile(rp):
        return {"pass": False, "fails": ["no report"], "quality_fails": ["no report"],
                "warn": [], "seconds": 0, "tris": None, "over_budget_1_3": False}
    r = json.load(open(rp, encoding="utf-8"))
    g = r.get("gates", {}) or {}
    fails = []
    status = r.get("status")
    lo, hi = int(row["target_tris_min"]), int(row["target_tris_max"])
    _td = r.get("tris") if isinstance(r.get("tris"), dict) else {}
    tris = _td.get("exported") or _td.get("final")
    if tris is None:
        tris = r.get("final_tris")
    if status in ("ERROR", "REFUSED") or r.get("failed_stage"):
        stage = r.get("failed_stage")
        fails.append(("stage:%s %s" % (stage, r.get("stage_error", ""))) if stage
                     else "bake %s: %s" % (status, (r.get("error") or r.get("reason") or "")[:120]))
        if stage == "07_export":
            try:
                _st = json.load(open(os.path.join(out, "stages", "07_export.json"),
                                     encoding="utf-8"))
                _rt = _st.get("roundtrip") or {}
                if _rt.get("tris"):
                    tris = int(_rt["tris"])
            except Exception:
                pass
        tri = r.get("triage") or {}
        return {"pass": False, "fails": fails, "quality_fails": fails,
                "warn": [], "tris": tris, "over_budget_1_3": False,
                "failed_stage": stage,
                "no_hit": (r.get("bake") or {}).get("no_hit", {}).get("share"),
                "strategy": r.get("strategy"), "status": status,
                "triage_status": tri.get("budget_status"), "triage": tri,
                "gates": {"visible": (g.get("visible") or {})}}
    warn = []
    over_1_3 = False
    if tris is None:
        fails.append("tris=None")
    elif tris > 1.3 * hi:
        over_1_3 = True
        fails.append("over_budget=%d>1.3x%d" % (tris, hi))
    elif tris > hi:
        warn.append("over_budget_%d" % int(round(100.0 * (tris / float(hi) - 1.0))))
    elif tris < lo:
        warn.append("tris=%s < %d (warning)" % (tris, lo))
    # For the triage reduce the triage's own whole-prop depth/silhouette gate is
    # the geometry/budget check; the flow-5 quality gates (visible/tile,
    # luminance, black, no_hit, cutout) and the export/pivot checks still apply.
    is_tri = bool((r.get("triage") or {}).get("budget_status"))
    if r.get("strategy") in ("proxy", "decimate_joined"):
        if not g.get("proxy_distance", {}).get("pass", False):
            fails.append("proxy_distance")
    elif not is_tri:
        if not g.get("max_distance", {}).get("pass", False):
            fails.append("max_distance")
        if "budget_spike" in g and not g["budget_spike"].get("pass", False):
            fails.append("budget_spike")
    if not g.get("luminance", {}).get("pass", False):
        fails.append("luminance")
    if not g.get("basecolor_black", {}).get("pass", False):
        fails.append("black")
    if not g.get("roundtrip", {}).get("pass", False):
        fails.append("roundtrip")
    if "missing_images" in g and not g["missing_images"].get("pass", True):
        fails.append("missing_images")
    nc = g.get("no_cutout") or {}
    if nc and not nc.get("pass", True) and not nc.get("handled", False):
        fails.append("no_cutout %s" % ",".join((nc.get("names") or [])[:3]))
    elif nc.get("handled"):
        warn.append("no_cutout handled: %s" % nc.get("handled_by", "alpha"))
    # silhouette / IoU are strategy-CHOICE quality gates (decision 4), not a
    # new final gate: the accepted v16 bakery already has a known silhouette
    # outside failure (BAKERY-FINAL), so they only steer decimate vs proxy.
    quality_extra = []
    if not is_tri and "silhouette" in g and not g["silhouette"].get("pass", False):
        quality_extra.append("silhouette")
    if not is_tri and "silhouette_iou" in g and not g["silhouette_iou"].get("pass", False):
        quality_extra.append("silhouette_iou")
    gate_error = ""
    for _name, _gg in g.items():
        if not isinstance(_gg, dict):
            continue
        _reason = str(_gg.get("reason") or "")
        _err = _gg.get("error")
        if _err or _reason.startswith("visible gate error"):
            gate_error = "%s: %s" % (_name, _err or _reason)
            break
    vis = g.get("visible") or {}
    empty_px = sorted(v for v, px in (vis.get("reference_visible_px") or {}).items()
                      if not px)
    if empty_px and not gate_error:
        gate_error = ("visible: empty reference frame reference_visible_px=0 for %s"
                      % ", ".join(empty_px))
        fails.append("empty_reference_frame %s" % ",".join(empty_px))
    missing = vis.get("material_missing") or []
    if not vis.get("pass", False):
        if missing:
            fails.append("visible material_missing %s" % ",".join(missing[:3]))
        elif vis.get("worst_median") is not None:
            fails.append("visible %s %.2f" % (
                vis.get("worst_material") or "?", vis["worst_median"]))
        else:
            fails.append("visible %s" % vis.get("reason", "fail"))
    no_hit = (r.get("bake") or {}).get("no_hit") or {}
    nhs = no_hit.get("share", 1.0)
    if nhs is None or float(nhs) > 0.10:
        fails.append("no_hit=%.3f" % (nhs if nhs is not None else -1))
    # bbox max(2%, 2 mm) per axis and pivot z, from the exported round-trip.
    # The triage low's shape is judged by the triage whole-prop gate; the bbox is
    # not one of the flow-5 quality gates listed for this strategy.
    try:
        real = json.loads(row["real_bbox_m"])
        bbox = r.get("bbox_m") or {}
        got = bbox.get("size") or (r.get("imported_bbox_m") or {}).get("size")
        if got and not (r.get("triage") or {}).get("budget_status"):
            for a, b in zip(got, real):
                if abs(a - b) > max(0.02 * max(1e-6, b), 0.002):
                    fails.append("bbox")
                    break
        mn = bbox.get("min")
        if mn and len(mn) > 2 and mn[2] is not None and abs(mn[2]) > 0.01:
            fails.append("pivot_z")
    except Exception:
        pass
    lum_views = (g.get("luminance") or {}).get("views") or {}
    dls = [v.get("delta_L") for v in lum_views.values() if v.get("delta_L") is not None]
    budget = r.get("budget") or {}
    tri = r.get("triage") or {}
    tri_status = tri.get("budget_status")
    if tri_status:
        # The triage budget rule replaces the generic 1.3x label; quality gates
        # still fail the prop whatever the budget says.
        fails = [f for f in fails
                 if not (f.startswith("over_budget") or f == "budget_unreachable")]
        quality_fails = [f for f in fails if _is_quality(f)] + quality_extra
    quality_fails = [f for f in fails if _is_quality(f)] + quality_extra
    tex = r.get("texture") or {}
    return {"pass": not fails and not gate_error, "fails": fails,
            "gate_error": gate_error,
            "quality_fails": quality_fails,
            "triage_status": tri_status, "triage": tri,
            "texture_upsized": bool(tex.get("upsized")),
            "texture_sizes": [a.get("size") for a in (tex.get("attempts") or [])],
            "warn": warn, "tris": tris, "no_hit": nhs, "status": status,
            "over_budget_1_3": bool(over_1_3),
            "over_budget_pct": budget.get("over_budget_pct"),
            "budget_within_max": budget.get("within_max"),
            "enforce_skipped": (budget.get("enforce") or {}).get("skipped"),
            "gates": {
        "luminance": g.get("luminance", {}).get("max_relative_error"),
        "delta_L_max": max(dls) if dls else None,
        "black": g.get("basecolor_black", {}).get("value_pct"),
        "iou": g.get("silhouette_iou", {}).get("views"),
        "proxy_distance": g.get("proxy_distance", {}).get("value_mm"),
        "max_distance": g.get("max_distance", {}).get("value_mm"),
        "visible_median": vis.get("worst_median"),
        "visible_material": vis.get("worst_material"),
        "visible_missing": missing,
        "visible_pass": vis.get("pass"),
        "silhouette_pass": (g.get("silhouette") or {}).get("pass"),
        "silhouette_iou_pass": (g.get("silhouette_iou") or {}).get("pass")}}


def run_preview(work, stem):
    """Run the 1.8 m preview with a file-backed pipe and a hard per-attempt kill.

    The round-1 beverage hung in subprocess.run(capture_output=True): the child's
    grandchildren held the pipe and communicate() never returned.  Files plus
    taskkill /T cannot block, and the decision has already been written.
    """
    tex = os.path.join(work, "Textures")
    os.makedirs(tex, exist_ok=True)
    for key, suffix in (("basecolor", "BaseColor"), ("normal", "Normal"),
                        ("MetallicSmoothness", "MetallicSmoothness")):
        srcp = os.path.join(work, "%s_%s.png" % (stem, key))
        if os.path.isfile(srcp):
            shutil.copy2(srcp, os.path.join(tex, "T_%s_%s.png" % (stem, suffix)))
    fbx = os.path.join(work, stem + ".fbx")
    if not os.path.isfile(fbx):
        return {"ok": False, "error": "no fbx", "attempts": []}
    attempts = []
    t0 = time.time()
    for n, (size, timeout) in enumerate(((512, 120), (384, 90))):
        stale = os.path.join(work, "preview.png")
        if os.path.isfile(stale):
            os.replace(stale, os.path.join(work, "preview-stale%d.png" % n))
        logp = os.path.join(work, "preview-attempt%d.log" % n)
        cmd = [BLENDER, "--background", "--factory-startup", "--python",
               os.path.join(ROOT, "scripts", "blender", "props", "pb_preview.py"),
               "--", fbx, tex, work, str(size)]
        with open(logp, "wb") as lf:
            p = subprocess.Popen(cmd, stdout=lf, stderr=subprocess.STDOUT,
                                 creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        rec = {"attempt": n + 1, "size": size, "timeout_s": timeout}
        try:
            p.wait(timeout=timeout)
            rec["rc"] = p.returncode
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/PID", str(p.pid), "/T", "/F"],
                           capture_output=True)
            try:
                p.wait(timeout=20)
            except subprocess.TimeoutExpired:
                pass
            rec["killed"] = True
            rec["rc"] = None
        ok = os.path.isfile(os.path.join(work, "preview.png"))
        rec["ok"] = ok
        attempts.append(rec)
        if ok:
            break
    return {"ok": os.path.isfile(os.path.join(work, "preview.png")),
            "attempts": attempts, "seconds": round(time.time() - t0, 2)}


def stage_prop(row, work, strategy, verdict, stage, source_root):
    cat, sub = stage_dirs(row)
    stem = row["stem"]
    dst = os.path.join(stage, cat, sub, stem)
    if verdict["pass"]:
        os.makedirs(os.path.join(dst, "Textures"), exist_ok=True)
        fbx = os.path.join(work, stem + ".fbx")
        if os.path.isfile(fbx):
            shutil.copy2(fbx, os.path.join(dst, "SM_%s.fbx" % stem))
        for key, suffix in (("basecolor", "BaseColor"), ("normal", "Normal"),
                            ("MetallicSmoothness", "MetallicSmoothness")):
            src = os.path.join(work, "%s_%s.png" % (stem, key))
            if os.path.isfile(src):
                shutil.copy2(src, os.path.join(dst, "Textures", "T_%s_%s.png" % (stem, suffix)))
        for srcname, dstname in (("report.json", "report.json"),
                                 ("preview.png", "preview.png"),
                                 ("diagnostic.png", "diagnostic.png"),
                                 ("sheet.png", "comparison.png")):
            if os.path.isfile(os.path.join(work, srcname)):
                shutil.copy2(os.path.join(work, srcname), os.path.join(dst, dstname))
        sd = os.path.join(work, "stages")
        if os.path.isdir(sd):
            shutil.copytree(sd, os.path.join(dst, "stages"), dirs_exist_ok=True)
        # source blend + textures to separate source root
        sroot = os.path.join(source_root, cat, sub, stem)
        os.makedirs(sroot, exist_ok=True)
        for f in os.listdir(work):
            if f.endswith("_source.blend"):
                shutil.copy2(os.path.join(work, f), os.path.join(sroot, f))
        srctex = os.path.join(work, "SourceTextures")
        if os.path.isdir(srctex):
            shutil.copytree(srctex, os.path.join(sroot, "SourceTextures"), dirs_exist_ok=True)
        json.dump({"stem": stem, "strategy": strategy, **verdict, "bake": work},
                  open(os.path.join(dst, stem + ".json"), "w"), indent=2)
        return dst
    q = os.path.join(stage, "_quarantine", stem)
    os.makedirs(q, exist_ok=True)
    for f in os.listdir(work):
        if f.endswith((".png", ".fbx", ".json", "_source.blend")):
            shutil.copy2(os.path.join(work, f), os.path.join(q, f))
    if os.path.isfile(os.path.join(work, "sheet.png")):
        shutil.copy2(os.path.join(work, "sheet.png"), os.path.join(q, "comparison.png"))
    sd = os.path.join(work, "stages")
    if os.path.isdir(sd):
        shutil.copytree(sd, os.path.join(q, "stages"), dirs_exist_ok=True)
    lines = list(verdict.get("fails", []))
    if verdict.get("quarantine_reason"):
        lines.insert(0, "reason: %s" % verdict["quarantine_reason"])
    if verdict.get("warn"):
        lines.extend("warning: %s" % w for w in verdict["warn"])
    open(os.path.join(q, "FAIL.txt"), "w", encoding="utf-8").write(
        "\n".join(lines) + "\n")
    srctex = os.path.join(work, "SourceTextures")
    if os.path.isdir(srctex):
        shutil.copytree(srctex, os.path.join(q, "SourceTextures"), dirs_exist_ok=True)
    return q


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--stage", required=True)
    ap.add_argument("--source-root", required=True)
    ap.add_argument("--workers", type=int, default=3)
    ap.add_argument("--machine-cap", type=int, default=10)
    ap.add_argument("--limit", type=int)
    ap.add_argument("--select", default=None)
    ap.add_argument("--pilot-list", default=os.path.join(PILOT, "pilot-list.csv"))
    ap.add_argument("--work-root", default=os.path.join(PILOT, "work"))
    ap.add_argument("--progress", default=os.path.join(PILOT, "convert-progress.json"))
    ap.add_argument("--accepted", default=None,
                    help="JSON mapping stem -> architect acceptance reason")
    ap.add_argument("--reduce", choices=("decimate", "triage"), default="decimate",
                    help="reduce strategy: the existing decimate/proxy order "
                         "(default) or the triage inspect/action reduce")
    ap.add_argument("--no-fallback", action="store_true",
                    help="smoke mode: do not try proxy after a failed decimate")
    args = ap.parse_args()
    lock_path = acquire_driver_lock(args.work_root)
    if lock_path is None:
        sys.exit(2)
    accepted = {}
    if args.accepted and os.path.isfile(args.accepted):
        accepted = json.load(open(args.accepted, encoding="utf-8"))
    os.makedirs(args.stage, exist_ok=True)
    os.makedirs(args.source_root, exist_ok=True)
    progress_path = args.progress
    progress = json.load(open(progress_path, encoding="utf-8")) if os.path.isfile(progress_path) else {}
    allrows = read_rows()
    rows = list(csv.DictReader(open(args.pilot_list, encoding="utf-8-sig")))
    if args.select:
        raw = open(args.select, encoding="utf-8-sig").read().replace(",", " ")
        keep = {s.strip() for s in raw.split() if s.strip()}
        rows = [r for r in rows if r["stem"] in keep]
    if args.limit:
        rows = rows[:args.limit]
    # Catalogue is the source of budgets; a pilot row may override any field
    # (the bakery regression row carries the v16 proxy settings).
    overrides = ("relpath", "category", "size_class", "target_tris_min",
                 "target_tris_max", "texture_size", "scale_factor",
                 "real_bbox_m", "action", "strategy")
    merged = []
    for pr in rows:
        base = dict(allrows.get(pr["stem"], pr))
        for key in overrides:
            val = (pr.get(key) or "").strip()
            if val:
                base[key] = val
        merged.append(base)
    rows = merged
    todo = [r for r in rows if progress.get(r["stem"], {}).get("state") != "done"]
    print("todo", len(todo), flush=True)

    def fresh_work(path):
        """prop_bake refuses a non-empty out dir; keep old attempts, never delete.

        A timestamped name means two drivers can never race for the same
        retry name (the round-5 collision).
        """
        if os.path.isdir(path) and os.listdir(path):
            ts = time.strftime("%Y%m%d-%H%M%S")
            dst = "%s-old-%s" % (path, ts)
            n = 1
            while os.path.exists(dst):
                dst = "%s-old-%s-%d" % (path, ts, n)
                n += 1
            os.rename(path, dst)
        os.makedirs(path, exist_ok=True)

    def one(row):
        stem = row["stem"]
        with LOCK:
            progress.setdefault(stem, {})["state"] = "running"
            progress[stem]["started"] = time.time()
            json.dump(progress, open(progress_path, "w"), indent=2)
        try:
            first = (row.get("strategy") or "decimate").strip().lower()
            if first not in ("decimate", "proxy", "decimate_joined"):
                first = "decimate"
            runs = {}
            seconds = 0.0

            def run_one(strat):
                nonlocal seconds
                work = os.path.join(args.work_root, stem, strat)
                fresh_work(work)
                rc, secs = run_bake(row, work, strat, args)
                v = gate_row(row, work)
                v["strategy"] = strat
                v["seconds"] = round(secs, 1)
                v["rc"] = rc
                runs[strat] = v
                seconds += secs
                print("RUN", stem, strat, "PASS" if v["pass"] else "FAIL",
                      round(secs, 1), v.get("fails"), v.get("warn"), flush=True)
                return v

            if args.reduce == "triage":
                tri = run_one("triage")
                # Only a triage result that cannot meet the budget may fall
                # back to the flow-5 proxy route (the bakery case).
                if (tri.get("triage_status") == "budget_unreachable"
                        and not args.no_fallback):
                    run_one("proxy")
            elif first == "proxy":
                run_one("proxy")
            elif first == "decimate_joined":
                run_one("decimate_joined")
            else:
                dec = run_one("decimate")
                # Proxy only when decimate is beyond 1.3x budget or fails a
                # quality gate (decision 4).  Before the proxy, a far-over
                # decimate gets one generic second chance: join all pieces and
                # collapse globally (compact props with many small objects).
                if (not args.no_fallback
                        and (dec.get("over_budget_1_3")
                             or bool(dec.get("quality_fails")))):
                    if dec.get("over_budget_1_3"):
                        run_one("decimate_joined")
                    run_one("proxy")
            if args.reduce == "triage":
                chosen = "proxy" if "proxy" in runs else "triage"
            else:
                candidates = [k for k in ("decimate", "decimate_joined", "proxy")
                              if k in runs]
                def _choice_key(k):
                    v = runs[k]
                    return (len(v.get("quality_fails") or []),
                            1 if v.get("over_budget_1_3") else 0,
                            {"decimate": 0, "decimate_joined": 1, "proxy": 2}[k])
                chosen = min(candidates, key=_choice_key) if candidates else first
            work = os.path.join(args.work_root, stem, chosen)
            verdict = runs[chosen]
            tri_status = verdict.get("triage_status") if chosen == "triage" else None
            if tri_status == "PASS":
                verdict["pass"] = not verdict.get("quality_fails")
            elif tri_status == "PASS_stretch":
                verdict["pass"] = not verdict.get("quality_fails")
            elif tri_status == "REVIEW":
                verdict["pass"] = False
                verdict["quarantine_reason"] = "REVIEW: budget gate fail, <=1.3x mesh kept"
                if "REVIEW" not in verdict["fails"]:
                    verdict["fails"].append("REVIEW")
            elif tri_status == "budget_unreachable":
                verdict["pass"] = False
                verdict["budget_unreachable"] = True
                verdict["quarantine_reason"] = "budget_unreachable"
                if "budget_unreachable" not in verdict["fails"]:
                    verdict["fails"].append("budget_unreachable")
            # Far over 1.3x and still the better result: a budget question for
            # the user, not a bake bug.  Keep the decimate and quarantine it.
            elif chosen in ("decimate", "decimate_joined") and verdict.get("over_budget_1_3"):
                verdict["budget_unreachable"] = True
                verdict["quarantine_reason"] = "budget_unreachable"
                if "budget_unreachable" not in verdict["fails"]:
                    verdict["fails"].append("budget_unreachable")
                verdict["pass"] = False
            accept_reason = accepted.get(stem)
            gate_error = verdict.get("gate_error") or ""
            if (accept_reason and not verdict.get("pass") and not gate_error
                    and tri_status not in ("REVIEW", "budget_unreachable")):
                verdict["accepted"] = True
                verdict["accept_reason"] = accept_reason
                verdict["pass"] = True
                verdict.pop("quarantine_reason", None)
            if gate_error:
                verdict["pass"] = False
                verdict["accepted"] = False
                verdict["quarantine_reason"] = "gate_error: %s" % gate_error
                if "gate_error" not in verdict["fails"]:
                    verdict["fails"].append("gate_error: %s" % gate_error)
            if gate_error:
                decision = "ERROR"
            elif tri_status in ("PASS", "PASS_stretch", "REVIEW"):
                decision = "FAIL" if verdict.get("quality_fails") else tri_status
            elif tri_status == "budget_unreachable":
                decision = ("FAIL" if verdict.get("quality_fails")
                            else "budget_unreachable")
            elif verdict.get("accepted"):
                decision = "PASS_accepted"
            elif verdict.get("budget_unreachable"):
                decision = "BUDGET_UNREACHABLE"
            elif verdict.get("quality_fails"):
                decision = "FAIL"
            else:
                decision = "PASS" if verdict.get("pass") else "FAIL"
            write_stage(work, "09_decision", {
                "stage": "09_decision", "status": decision,
                "strategy": chosen, "reduce": args.reduce,
                "triage": verdict.get("triage"),
                "triage_status": tri_status,
                "tris": verdict.get("tris"),
                "budget_max": int(row["target_tris_max"]),
                "texture_upsized": bool(verdict.get("texture_upsized")),
                "texture_sizes": verdict.get("texture_sizes") or [],
                "fails": verdict.get("fails") or [],
                "quality_fails": verdict.get("quality_fails") or [],
                "warn": verdict.get("warn") or [],
                "quarantine_reason": verdict.get("quarantine_reason"),
                "accepted": bool(verdict.get("accepted")),
                "accept_reason": verdict.get("accept_reason"),
                "runs": {k: {"pass": v.get("pass"), "fails": v.get("fails"),
                             "quality_fails": v.get("quality_fails"),
                             "triage_status": v.get("triage_status"),
                             "tris": v.get("tris"), "seconds": v.get("seconds"),
                             "failed_stage": v.get("failed_stage")}
                         for k, v in runs.items()},
            })
            # The sheet's header must show the 09 verdict, not the bake's raw
            # gate list; the 09 exists only now, so regenerate the sheet.
            try:
                subprocess.run(
                    [sys.executable,
                     os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                  "make_sheet.py"), "--dir", work],
                    capture_output=True, text=True, timeout=180)
            except Exception as exc:
                verdict.setdefault("warn", []).append("sheet: %s" % exc)
            # Preview after the decision is written; it can never block it.
            try:
                prev = run_preview(work, stem)
                if not prev.get("ok"):
                    verdict.setdefault("warn", []).append(
                        "preview: skipped after %d attempt(s)" % len(prev.get("attempts") or []))
                write_stage(work, "preview", {
                    "preview": prev, "seconds": prev.get("seconds")})
            except Exception as exc:
                verdict.setdefault("warn", []).append("preview: %s" % exc)
            dst = stage_prop(row, work, chosen, verdict, args.stage, args.source_root)
            write_stage(work, "10_stage", {
                "stage": "10_stage", "status": decision, "dest": dst,
                "reduce": args.reduce, "triage_status": tri_status,
                "texture_upsized": bool(verdict.get("texture_upsized")),
                "texture_sizes": verdict.get("texture_sizes") or [],
                "quarantine_reason": verdict.get("quarantine_reason")})
            summary = {k: {"pass": v["pass"], "fails": v["fails"],
                           "quality_fails": v.get("quality_fails"),
                           "triage_status": v.get("triage_status"),
                           "warn": v.get("warn"),
                           "tris": v.get("tris"), "seconds": v.get("seconds"),
                           "rc": v.get("rc"),
                           "over_budget_1_3": v.get("over_budget_1_3"),
                           "over_budget_pct": v.get("over_budget_pct"),
                           "budget_unreachable": v.get("budget_unreachable"),
                           "gates": v.get("gates")}
                       for k, v in runs.items()}
            with LOCK:
                progress[stem].update({"state": "done", "pass": verdict["pass"],
                                       "strategy": chosen, "seconds": round(seconds, 1),
                                       "finished": time.time(),
                                       "status": decision, "reduce": args.reduce,
                                       "triage": verdict.get("triage"),
                                       "triage_status": tri_status,
                                       "fails": verdict.get("fails", []), "dest": dst,
                                       "work": work, "tris": verdict.get("tris"),
                                       "warn": verdict.get("warn"),
                                       "quality_fails": verdict.get("quality_fails"),
                                       "over_budget_1_3": verdict.get("over_budget_1_3"),
                                       "over_budget_pct": verdict.get("over_budget_pct"),
                                       "budget_unreachable": verdict.get("budget_unreachable"),
                                       "quarantine_reason": verdict.get("quarantine_reason"),
                                       "accepted": bool(verdict.get("accepted")),
                                       "accept_reason": verdict.get("accept_reason"),
                                       "runs": summary})
                json.dump(progress, open(progress_path, "w"), indent=2)
            print("DONE", stem, chosen, "PASS" if verdict["pass"] else "FAIL",
                  round(seconds, 1), verdict.get("fails"),
                  ("warn=%s" % verdict.get("warn")) if verdict.get("warn") else "",
                  flush=True)
        except Exception as e:
            with LOCK:
                progress[stem].update({"state": "error", "error": str(e)})
                json.dump(progress, open(progress_path, "w"), indent=2)
            traceback.print_exc()

    from concurrent.futures import ThreadPoolExecutor
    with ThreadPoolExecutor(max_workers=args.workers) as ex:
        list(ex.map(one, todo))
    release_driver_lock(lock_path)


if __name__ == "__main__":
    main()
