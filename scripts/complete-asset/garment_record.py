"""Per-garment RECORD of the current good fit: pure Python (no bpy).

Scans `clothes-fit/build<N>/steps/04-fit` for the newest non-experiment build that
actually FITTED each item (its report names the item, or an older run log does) and
whose checks all pass on both bodies.  Writes `garment_records.json` and
`garment_records.md` beside this script, and fingerprints the fitted objects by
launching `scripts/blender/fit_fingerprint.py` headless (one launch per build+item).

    python scripts\\complete-asset\\garment_record.py [--no-fingerprint] [--verbose]

Rules (README in artifacts/garment-record/REPORT.md has the evidence):
  * PINS wins over everything; it records a hand decision and its one-line reason.
  * Else the newest build with ALL the item's checks passing on both bodies -> derived.
  * Else the best-scoring build -> review, with every failing check named.
  * A build is evidence for an item only if it names that item in its report/spec
    (or its run log); a fitted.blend that merely inherits the object is not.
  * Builds 255-259 are the QuadriFlow/QuadWild bake-off, never a good build.
  * Builds >=262 are in flight in another task; excluded until that run settles.

Fingerprint contract (reused, not invented): sha1 over
    "%.9f %.9f %.9f\\n" % local vertex co   for every vertex.
"""
import argparse
import json
import os
import re
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
if HERE not in sys.path:
    sys.path.insert(0, HERE)
import retopo_manifest as rm  # noqa: E402  (read-only helpers: read_text, load_items, ...)

ROOT = rm.ROOT
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
FINGERPRINT = os.path.join(REPO, "scripts", "blender", "fit_fingerprint.py")
RETOPO_MANIFEST = os.path.join(REPO, "artifacts", "retopo-library", "manifest.json")
OUT_JSON = os.path.join(HERE, "garment_records.json")
OUT_MD = os.path.join(HERE, "garment_records.md")
CACHE_JSON = os.path.join(REPO, "artifacts", "garment-record", "fingerprints.json")
REFIT = ("python scripts\\complete-asset\\pipeline.py --base "
         "A:\\Zombera\\clothes-fit\\build261.blend --items \"%s\" --race both "
         "--until fit --build %s")
# The fit-args task's own in-flight / verification builds (262-272 were used to reproduce and prove the
# shipped fits). They are reproductions, not new deliverables, so they must not displace a record - the pins
# name the builds that actually shipped.
IN_FLIGHT = frozenset(range(262, 280))
EXPERIMENT = frozenset(range(255, 260))

PINS = {
    # THE SHIPPED JACKET / SHIRT FITS, pinned because "best check count" is not the same question as
    # "which build shipped". Every one of these rows ran the White_Shirt best flag set (see FIT_FLAG_BUILDS).
    "Brown_Leather_Gloves": (260, "fused-pair fix, commit 9a6b6c943"),
    "High_Collared_Jacket": (250, "adopted after sheet review"),
    "Plaid_Jacket": (250, "adopted after sheet review"),
    "Fur_Rimmed_Jacket": (250, "adopted after sheet review"),
    # build 233 and 240 are the same settings; build 240 is the SHIPPED long-sleeve fit (its Denim/Hi_Vis
    # companions were re-run there), while 233 is the earlier all-six sizing run. Checks agree except M
    # body-through (233 passes, 240 fails 8 faces) - the shipped blend is 240, so the record must say 240.
    "Long_shirt": (240, "shipped long-sleeve fit: artifacts/long-sleeves final run (build 240) with the "
                        "White_Shirt best flags; build 233 is the earlier all-six run"),
    # artifacts/jacket-adopt: these three were adopted into build 253 (one blend, point-clear row).
    "Denim_Jacket": (253, "shipped: artifacts/jacket-adopt build 253, point-clear row in the one-blend run"),
    "Hi_Vis_Jacket": (253, "shipped: artifacts/jacket-adopt build 253, point-clear row in the one-blend run"),
    "Brown_Leather_Jacket": (253, "shipped: artifacts/jacket-adopt build 253, point-clear row in the "
                                   "one-blend run"),
}

# WHICH BUILDS ACTUALLY RAN THE WHITE_SHIRT BEST FLAG SET. Kept as an explicit map because these builds'
# `spec.json` predates the `fit_args` key: the evidence is each build's own lab script / report signature.
# A build only counts as a record candidate when this value equals the row's recorded `fit_args`, so a fit
# made with the wrong flags can never become a row's "good build" just because it scored better.
FIT_FLAG_BUILDS = {
    231: "fit-new6 REPORT §3: all-six final run with the White_Shirt best set",
    232: "artifacts/sizing: six-item run with the White_Shirt best set",
    233: "artifacts/sleeve-waist/REPORT §3: same White_Shirt best flags for the all-six run",
    240: "artifacts/long-sleeves/make_lab.py BEST; jacket-sleeve-2 §8 re-ran this spec with those flags",
    249: "artifacts/jacket-sleeve REPORT: six jackets, same flags",
    250: "artifacts/jacket-sleeve-2/diag.ps1 $flags = BEST; report carries the flag signature",
    253: "artifacts/jacket-adopt/lab/configs.json flags=BEST; build253 report signature",
    266: "fit-args task proof: --extra-args <BEST>, report 40/44 = build 253's numbers",
}


_BUILD = re.compile(r"^build(\d+)$")
_SPEC_PATH = re.compile(r"^\s*spec\s*:\s*(.+?)\s+\((\d+) items?\)", re.M)
_CHECKS = re.compile(r"^\s+(Male|Female)\s+(.+?):\s+(.+?)\s+(OK|FAIL)\b(.*)$", re.M)
_TOTAL = re.compile(r"^\s+(\d+) / (\d+) checks passed", re.M)
_EXPECTED = re.compile(r"^\s+(\d+) checks expected", re.M)
_VERDICT = re.compile(r"fit verdict \+ full checks\s+(\S+)\s+verdict=(\S+)(?:\s*-\s*(.+))?")
_RUNLOG = re.compile(r"^run(\d*)\.log$", re.I)


def canon(name):
    return rm._canon((name or "").strip())


def strip_suffix(name):
    for suffix in ("_M", "_F"):
        if name.endswith(suffix):
            return name[:-2]
    return name


def natural_logs(build_dir):
    found = []
    for name in os.listdir(build_dir):
        match = _RUNLOG.match(name)
        if match:
            found.append((int(match.group(1) or 1), os.path.join(build_dir, name)))
    return [path for _, path in sorted(found)]


def read_spec_json(path):
    try:
        with open(path, encoding="utf-8") as handle:
            data = json.load(handle)
        return data if isinstance(data, list) else []
    except (OSError, ValueError):
        return []


def spec_index(entries):
    """item -> entry, matching item_name (_M/_F) or source_object."""
    out = {}
    for entry in entries:
        source = entry.get("source_object")
        base = strip_suffix(entry.get("item_name") or "")
        for key in (source, base):
            if key:
                out.setdefault(canon(key), entry)
    return out


def best_fit_args():
    """The one global flag string this repo's shipped shirt/jacket fits used, from the registry's own text."""
    return rm.load_items().WHITE_SHIRT_BEST_FIT_ARGS


def build_fit_args(build, item):
    """The flags THIS build's run used for `item`, or "" when it ran the historical command.

    A new build records the value in its spec entry. For the pre-`fit_args` builds the evidence is the map
    above: an explicit, per-build lab script / report signature, never a guess from a build number.
    """
    entry = (build.spec_by_item or {}).get(item) or {}
    if "fit_args" in entry:
        return " ".join(str(entry.get("fit_args") or "").split())
    if build.number in FIT_FLAG_BUILDS:
        return " ".join(best_fit_args().split())
    return ""


def build_fit_args_source(build, item):
    entry = (build.spec_by_item or {}).get(item) or {}
    if "fit_args" in entry:
        return "spec.json"
    if build.number in FIT_FLAG_BUILDS:
        return FIT_FLAG_BUILDS[build.number]
    return "no best-flag signature in this build's report"



class BuildInfo(object):
    def __init__(self, number, build_dir):
        self.number = number
        self.dir = build_dir
        fit_dir = os.path.join(build_dir, "steps", "04-fit")
        self.fitted_blend = os.path.join(fit_dir, "fitted.blend")
        report = os.path.join(fit_dir, "report.txt")
        self.report_text = rm.read_text(report) if os.path.isfile(report) else ""
        self.report_items = set()
        self.items = set()
        self.checks = {}          # (body, item) -> [(check, status, detail)]
        self.report_total = None  # (passed, expected)
        self.report_expected = None
        self.failed = []
        self.log_fits = {}        # item -> {"failing": [...]}
        self.spec_path = ""
        self.spec = []
        self._parse_report(fit_dir)
        self._parse_logs(build_dir)

    def _parse_report(self, fit_dir):
        text = self.report_text
        for match in rm._SPEC_ITEM.finditer(text):
            self.report_items.add(canon(match.group(1)))
        for match in rm._SOURCES.finditer(text):
            for name in match.group(1).split(","):
                if name.strip():
                    self.report_items.add(canon(name))
        self.items |= self.report_items
        for body, name, check, status, detail in _CHECKS.findall(text):
            key = (body, canon(strip_suffix(name)))
            self.checks.setdefault(key, []).append((check.strip(), status, detail.strip()))
        total = _TOTAL.findall(text)
        if total:
            self.report_total = (int(total[-1][0]), int(total[-1][1]))
        expected = _EXPECTED.findall(text)
        if expected:
            self.report_expected = int(expected[-1])
        failed = re.findall(r"^\s+FAILED: (.+)$", text, re.M)
        if failed:
            self.failed = [x.strip() for x in failed[-1].split(",") if x.strip()]

        spec_json = os.path.join(fit_dir, "spec.json")
        if os.path.isfile(spec_json):
            self.spec = read_spec_json(spec_json)
        if not self.spec:
            match = _SPEC_PATH.search(text)
            if match:
                path = match.group(1)
                if not os.path.isabs(path):
                    path = os.path.join(REPO, path)
                if os.path.isfile(path):
                    self.spec_path = path
                    self.spec = read_spec_json(path)
        if not self.spec_path and self.spec:
            self.spec_path = spec_json
        self.spec_by_item = spec_index(self.spec)

    def _parse_logs(self, build_dir):
        for path in natural_logs(build_dir):
            text = rm.read_text(path)
            names = {canon(m.group(1)) for m in rm._RUN_ITEM.finditer(text)}
            verdict = _VERDICT.search(text)
            failing = []
            if verdict and verdict.group(3):
                for piece in verdict.group(3).split(", "):
                    match = re.match(r"(Male|Female)\s+(.+?):\s+(.+)$", piece.strip())
                    if match:
                        failing.append("%s %s: %s" % (match.group(1), match.group(2), match.group(3)))
            for item in names:
                slot = self.log_fits.setdefault(item, {"failing": []})
                if verdict:
                    mine = []
                    for line in failing:
                        match = re.match(r"(Male|Female)\s+(.+?):\s+(.+)$", line)
                        if match and canon(strip_suffix(match.group(2))) == item:
                            mine.append(line)
                    slot["failing"] = mine
                self.items.add(item)


def scan_builds():
    builds = {}
    for name in sorted(os.listdir(ROOT)):
        match = _BUILD.match(name)
        if not match:
            continue
        number = int(match.group(1))
        if number in EXPERIMENT or number in IN_FLIGHT:
            continue
        build_dir = os.path.join(ROOT, name)
        if not os.path.isfile(os.path.join(build_dir, "steps", "04-fit", "fitted.blend")):
            continue
        if not rm.build_is_quad_remesher(build_dir):
            continue
        builds[number] = BuildInfo(number, build_dir)
    return builds


def body_checks(build, item):
    out = {}
    for body in ("Male", "Female"):
        rows = build.checks.get((body, item), [])
        failing = [check for check, status, _ in rows if status != "OK"]
        passed = sum(1 for _, status, _ in rows if status == "OK")
        out[body] = {"passed": passed, "expected": len(rows), "failing": failing,
                     "rows": [{"check": c, "status": s, "value": v} for c, s, v in rows]}
    return out


def log_checks(failing):
    """Run-log verdicts name failures but not counts; keep the names per body."""
    out = {body: {"passed": 0, "expected": 0, "failing": [], "rows": []}
           for body in ("Male", "Female")}
    for line in failing:
        match = re.match(r"(Male|Female)\s+(.+?):\s+(.+)$", line)
        if not match:
            continue
        body, check = match.group(1), match.group(3)
        out[body]["failing"].append(check)
        out[body]["rows"].append({"check": check, "status": "FAIL",
                                  "value": "from run.log verdict (counts lost)"})
    return out


def candidate(build, item):
    """Evidence that THIS build fitted the item, or None."""
    in_report = item in build.report_items
    entry = build.spec_by_item.get(item)
    flags = build_fit_args(build, item)
    if in_report:
        checks = body_checks(build, item)
        return {"build": build.number, "evidence": "report", "checks": checks,
                "spec_entry": entry, "spec_path": build.spec_path,
                "report_total": build.report_total, "fit_args": flags,
                "failing": ["%s %s: %s" % (b, item, c)
                            for b in ("Male", "Female") for c in checks[b]["failing"]]}
    if entry is not None:
        checks = body_checks(build, item)
        return {"build": build.number, "evidence": "spec.json only", "checks": checks,
                "spec_entry": entry, "spec_path": build.spec_path,
                "report_total": build.report_total, "fit_args": flags,
                "failing": ["%s %s: %s" % (b, item, c)
                            for b in ("Male", "Female") for c in checks[b]["failing"]]}
    log = build.log_fits.get(item)
    if log is not None:
        failing = log["failing"]
        checks = log_checks(failing)
        return {"build": build.number, "evidence": "run.log", "checks": checks,
                "spec_entry": None, "spec_path": "", "report_total": None, "fit_args": flags,
                "failing": failing}
    return None


def passes_all(cand):
    checks = cand["checks"]
    return all(checks.get(body, {}).get("expected", 0) > 0
               and checks[body]["passed"] == checks[body]["expected"]
               for body in ("Male", "Female"))


def score(cand):
    checks = cand["checks"]
    passed = sum(checks.get(b, {}).get("passed", 0) for b in ("Male", "Female"))
    expected = sum(checks.get(b, {}).get("expected", 0) for b in ("Male", "Female"))
    return (passed / float(expected) if expected else -1.0, passed, expected)


def spec_for(cand, item):
    entry = cand.get("spec_entry")
    if not entry:
        return {"M": None, "F": None, "path": "", "note": "no spec entry survives in this build"}
    male = json.loads(json.dumps(entry))
    female = json.loads(json.dumps(entry))
    female["item_name"] = item + "_F"
    male["item_name"] = item + "_M"
    return {"M": male, "F": female, "path": cand["spec_path"],
            "note": "spec.json holds one row per item; the pipeline mirrors it to _F "
                    "(pipeline.py SUFFIX); all other keys are identical"}


def source_for(item, entry):
    source_object = (entry or {}).get("source_object") or rm.SOURCE_OBJECT.get(item, item)
    return {"object": source_object}


def load_retopo():
    try:
        with open(RETOPO_MANIFEST, encoding="utf-8") as handle:
            data = json.load(handle)
        return {entry["item"]: entry for entry in data.get("items", [])}
    except (OSError, ValueError, KeyError):
        return {}


def pick(item, builds, row_fit_args=""):
    """The record for one item, among builds that ran the ROW'S OWN recorded settings/flags.

    THE FLAGS ARE PART OF THE RESULT. A build fitted with a different `--extra-args` is a different fit even
    when its check count is higher, so only candidates whose run flags equal the row's `fit_args` are eligible.
    That is what keeps Long_shirt/shipped jackets off build 233/250 when they are recorded as 240/253, and it
    is also why build 265 (no flags) cannot become a record for a flagged row.
    """
    pin = PINS.get(item)
    if pin:
        number, reason = pin
        build = builds.get(number)
        cand = candidate(build, item) if build else None
        if cand is None:
            return {"build": number, "status": "review", "checks": {},
                    "reason": "PINNED to %s (%s) but that build holds no fit evidence for the item"
                              % (number, reason), "spec": {"M": None, "F": None},
                    "evidence": "missing", "fit_args": cand and cand["fit_args"] or "",
                    "failing": []}
        if cand["fit_args"] != row_fit_args:
            return {"build": None, "status": "review", "checks": {},
                    "reason": "PINNED to %s (%s) but that build ran fit_args %r while the row records %r"
                              % (number, reason, cand["fit_args"] or "none", row_fit_args or "none"),
                    "spec": {"M": None, "F": None}, "evidence": "wrong flags", "fit_args": cand["fit_args"],
                    "failing": []}
        return {"build": number, "status": "pinned", "checks": cand["checks"],
                "reason": reason, "spec": spec_for(cand, item),
                "evidence": cand["evidence"], "failing": cand["failing"],
                "report_total": cand["report_total"], "fit_args": cand["fit_args"]}

    cands = [c for c in (candidate(b, item) for b in builds.values()) if c]
    if not cands:
        return {"build": None, "status": "review", "checks": {},
                "reason": "no scanned build fitted this item (hand-authored base object)",
                "spec": {"M": None, "F": None}, "evidence": "none", "failing": [],
                "fit_args": ""}
    cands = [c for c in cands if c["fit_args"] == row_fit_args]
    if not cands:
        return {"build": None, "status": "review", "checks": {},
                "reason": "no scanned build fitted this item with the row's fit_args (%r)"
                          % (row_fit_args or "none"),
                "spec": {"M": None, "F": None}, "evidence": "wrong flags", "failing": [],
                "fit_args": ""}

    passing = [c for c in cands if passes_all(c)]
    if passing:
        best = max(passing, key=lambda c: c["build"])
        return {"build": best["build"], "status": "derived", "checks": best["checks"],
                "reason": "newest build with all item checks passing on both bodies and the row's fit_args",
                "spec": spec_for(best, item), "evidence": best["evidence"],
                "failing": [], "report_total": best["report_total"], "fit_args": best["fit_args"]}

    ranked = sorted(cands, key=lambda c: (score(c), c["build"]), reverse=True)
    best = ranked[0]
    top = [c for c in ranked if score(c) == score(best)]
    tied = len({c["build"] for c in top}) > 1
    passed, expected = score(best)[1], score(best)[2]
    missing = [b for b in ("Male", "Female")
               if best["checks"].get(b, {}).get("expected", 0) == 0]
    if missing:
        reason = ("build %d fitted the item but recorded no %s checks, so both bodies "
                  "cannot be verified" % (best["build"], "/".join(missing)))
    else:
        reason = ("no build passes every check on both bodies; best is build %d at %d/%d"
                  % (best["build"], passed, expected))
    if expected == 0:
        reason = ("build %d fitted the item but its checks survive only in a run.log "
                  "(verdict recorded, counts lost)" % best["build"])
    if tied:
        reason += "; tie between builds %s" % ", ".join(str(c["build"]) for c in top)
    if best["failing"]:
        reason += "; failing: " + "; ".join(best["failing"])
    return {"build": best["build"], "status": "review", "checks": best["checks"],
            "reason": reason, "spec": spec_for(best, item), "evidence": best["evidence"],
            "failing": best["failing"], "report_total": best["report_total"],
            "fit_args": best["fit_args"]}


def fingerprint_one(blend, item):
    cmd = [BLENDER, "--background", blend, "--python", FINGERPRINT, "--", "--item", item]
    proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=300)
    text = proc.stdout.decode("utf-8", errors="replace")
    for line in reversed(text.splitlines()):
        if line.startswith("{") and '"objects"' in line:
            try:
                return json.loads(line)["objects"]
            except ValueError:
                continue
    return {"error": "no JSON from fit_fingerprint.py",
            "tail": text[-800:]}


def fingerprint_all(records, workers=2):
    cache = {}
    if os.path.isfile(CACHE_JSON):
        try:
            with open(CACHE_JSON, encoding="utf-8") as handle:
                cache = json.load(handle)
        except ValueError:
            cache = {}
    todo, seen = [], set()
    for rec in records:
        build = rec.get("good_build")
        if build is None:
            continue
        key = "%d|%s" % (build, rec["item"])
        if key not in cache and key not in seen:
            seen.add(key)
            todo.append((key, build, rec["item"], rec["fitted_blend"]))
    print("fingerprint: %d cached, %d to run" % (len(seen) - len(todo), len(todo)), flush=True)
    if todo:
        with ThreadPoolExecutor(max_workers=workers) as pool:
            futures = {pool.submit(fingerprint_one, blend, item): key
                       for key, build, item, blend in todo}
            for future in futures:
                key = futures[future]
                try:
                    cache[key] = future.result()
                except Exception as exc:  # noqa: BLE001 - record the failure, keep going
                    cache[key] = {"error": "%s: %s" % (type(exc).__name__, exc)}
                print("  fingerprint %-40s %s" % (key, "ok" if "error" not in cache[key] else "FAILED"),
                      flush=True)
        os.makedirs(os.path.dirname(CACHE_JSON), exist_ok=True)
        with open(CACHE_JSON, "w", encoding="utf-8") as handle:
            json.dump(cache, handle, indent=1, sort_keys=True)
    for rec in records:
        build = rec.get("good_build")
        if build is None:
            rec["fingerprints"] = {"M": None, "F": None}
            continue
        rec["fingerprints"] = cache.get("%d|%s" % (build, rec["item"]),
                                        {"M": None, "F": None})


def build_records(builds, retopo):
    items = rm.load_items()
    records = []
    for item, row in items.ITEMS.items():
        row_args = " ".join(str(items.resolve(item).get("fit_args") or "").split())
        picked = pick(item, builds, row_args)
        blend = (os.path.join(ROOT, "build%d" % picked["build"], "steps", "04-fit", "fitted.blend")
                 if picked["build"] is not None else "")
        source = source_for(item, picked["spec"].get("M"))
        r = retopo.get(item, {})
        checks = picked["checks"]
        build = builds.get(picked["build"]) if picked["build"] is not None else None
        records.append({
            "item": item,
            "slot": row["slot"],
            "good_build": picked["build"],
            "status": picked["status"],
            "reason": picked["reason"],
            "evidence": picked["evidence"],
            # THE ROW'S RECORDED FLAGS: the value a refit will pass. `good_build_fit_args` is what the
            # recorded build ACTUALLY ran, so a mismatch is visible instead of implied.
            "fit_args": row_args,
            "good_build_fit_args": (build_fit_args(build, item) if build else ""),
            "fit_args_source": (build_fit_args_source(build, item) if build else "no good build"),
            "checks": {
                "Male": {"passed": checks.get("Male", {}).get("passed", 0),
                         "expected": checks.get("Male", {}).get("expected", 0),
                         "failing": checks.get("Male", {}).get("failing", [])},
                "Female": {"passed": checks.get("Female", {}).get("passed", 0),
                           "expected": checks.get("Female", {}).get("expected", 0),
                           "failing": checks.get("Female", {}).get("failing", [])},
            },
            "spec": picked["spec"],
            "fitted_blend": blend,
            "source": {
                "clothes_source_object": source["object"],
                "retopo_kind": r.get("retopo_kind", "MISSING"),
                "retopo_path": r.get("from_path", ""),
                "from_build": r.get("retopo_build"),
            },
            "fingerprints": {"M": None, "F": None},
            "refit_command": REFIT % (item, picked["build"] if picked["build"] is not None else "<N>"),
        })
    return records


def fmt_checks(rec):
    out = []
    for tag in ("Male", "Female"):
        c = rec["checks"][tag]
        out.append("%d/%d" % (c["passed"], c["expected"]) if c["expected"] else "-")
    return out


def write_json(records):
    payload = {
        "generated": "2026-10-26",
        "root": ROOT,
        "blender": BLENDER,
        "fingerprint_contract": "sha1(for v in vertices: '%.9f %.9f %.9f\\n' % local co)",
        "pins": {k: {"build": v[0], "reason": v[1]} for k, v in PINS.items()},
        "fit_flag_builds": {str(k): v for k, v in FIT_FLAG_BUILDS.items()},
        "items": records,
    }
    with open(OUT_JSON, "w", encoding="utf-8") as handle:
        json.dump(payload, handle, indent=2, sort_keys=True)
        handle.write("\n")


def write_md(records):
    lines = ["# Garment records", "",
             "Generated by `scripts/complete-asset/garment_record.py`. Each row is the newest",
             "build that actually FITTED the item (report/spec/run-log evidence, not just an",
             "inherited object) with every item check passing on both bodies, unless a PIN",
             "records a hand decision. `review` means no such build exists or the evidence is",
             "ambiguous - the best-scoring build is recorded and every failing check is named.", "",
             "A build is only eligible when the flags it RAN with equal the row's recorded `fit_args`;",
             "the two are shown side by side. `none` means the historical command, no extra flags.", "",
             "| item | slot | good build | status | fit_args (row) | build flags (actual) | checks M | checks F | reason |",
             "|---|---|---|---|---|---|---|---|---|"]
    for rec in records:
        m, f = fmt_checks(rec)
        reason = rec["reason"].replace("|", "/")
        if len(reason) > 180:
            reason = reason[:177] + "..."
        row_args = rec.get("fit_args") or "none"
        build_args = rec.get("good_build_fit_args") or "none"
        lines.append("| %s | %s | %s | %s | `%s` | `%s` | %s | %s | %s |" % (
            rec["item"], rec["slot"], rec["good_build"] if rec["good_build"] is not None else "-",
            rec["status"], row_args, build_args, m, f, reason))
    lines += ["", "## Pins", ""]
    for item, (number, reason) in sorted(PINS.items()):
        lines.append("- `%s` -> build %d - %s" % (item, number, reason))
    lines += ["", "## Builds that ran the White_Shirt best flag set", "",
              "Recorded because these builds' `spec.json` predates the `fit_args` key; each entry is",
              "the lab script / report the flag set was read from, not an inference.", ""]
    for number in sorted(FIT_FLAG_BUILDS):
        lines.append("- build %d - %s" % (number, FIT_FLAG_BUILDS[number]))
    lines += ["", "## Review rows", ""]
    for rec in records:
        if rec["status"] != "review":
            continue
        lines.append("### %s" % rec["item"])
        lines.append("")
        lines.append("- good build: %s (%s)" % (
            rec["good_build"] if rec["good_build"] is not None else "none", rec["evidence"]))
        lines.append("- %s" % rec["reason"])
        for tag in ("Male", "Female"):
            c = rec["checks"][tag]
            if c["failing"]:
                lines.append("- %s failing: %s" % (tag, ", ".join(c["failing"])))
        lines.append("- refit: `%s`" % rec["refit_command"])
        lines.append("")
    lines += ["## Notes", "",
              "- Builds 255-259 (QuadriFlow/QuadWild bake-off) are never good.",
              "- Builds 262-279 are the fit-args task's in-flight / verification runs (they reproduce a",
              "  shipped fit rather than ship a new one); re-run this script after they settle to use them.",
              "- `fit_args` is the row's recorded extra command line for `EquipClothesOnUmaBody.py`; the",
              "  pipeline runs one Equip invocation per distinct value and chains them. `none` = no flags.",
              "- `good_build_fit_args` is what the recorded build actually ran; for builds before the key",
              "  existed it comes from the lab script / report mapped by `FIT_FLAG_BUILDS`.",
              "- `spec.F` is the same fit spec as `spec.M` with `item_name` set to `<Item>_F`:",
              "  `spec.json` stores one row per item and the pipeline mirrors it (SUFFIX).",
              ""]
    with open(OUT_MD, "w", encoding="utf-8") as handle:
        handle.write("\n".join(lines))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--no-fingerprint", action="store_true")
    ap.add_argument("--verbose", action="store_true")
    opts = ap.parse_args()

    builds = scan_builds()
    print("scanned %d builds (%s)" % (len(builds), ", ".join(map(str, sorted(builds)[-8:]))))
    records = build_records(builds, load_retopo())
    if not opts.no_fingerprint:
        fingerprint_all(records)
    write_json(records)
    write_md(records)
    counts = {}
    for rec in records:
        counts[rec["status"]] = counts.get(rec["status"], 0) + 1
    print("wrote %s and %s" % (OUT_JSON, OUT_MD))
    print("status: " + ", ".join("%s=%d" % (k, counts[k]) for k in sorted(counts)))
    print("%-26s %-6s %-8s %-7s %-7s" % ("item", "build", "status", "M", "F"))
    for rec in records:
        m, f = fmt_checks(rec)
        print("%-26s %-6s %-8s %-7s %-7s" % (
            rec["item"], rec["good_build"] if rec["good_build"] is not None else "-",
            rec["status"], m, f))
        if opts.verbose and rec["status"] == "review":
            print("    " + rec["reason"])


if __name__ == "__main__":
    main()
