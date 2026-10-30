"""Publish every prop already inside its triangle budget (pass-through rule).

Selects candidates from the v5 discovery catalogue, builds the reviewable
category map, runs one headless Blender per prop through pass_through.py, and
finishes with the library catalogue and a contact sheet.

Usage:
  python publish_passthrough.py --plan-only
  python publish_passthrough.py --only right-angle-street-lamp-027,atm-machine-014
  python publish_passthrough.py --workers 6 --machine-cap 10
"""
import argparse
import csv
import hashlib
import json
import math
import os
import re
import subprocess
import sys
import threading
import time
from concurrent.futures import ThreadPoolExecutor, as_completed
from datetime import datetime

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
BLENDER = r"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"
DEST = r"A:\Condran_Game_Assets\Condran_Cleaned_Models"
MODELS = r"D:\Condran_Game_Assets\Models"
DISCOVERY = r"A:\Zombera\artifacts\asset-library\discovery"
CATALOGUE = os.path.join(DISCOVERY, "catalogue.csv")
BUDGETS = os.path.join(DISCOVERY, "budgets.csv")
INVENTORY = r"A:\Zombera\artifacts\asset-library\inventory.csv"
PROGRESS = os.path.join(DISCOVERY, "publish-progress.json")
CATEGORY_MAP = os.path.join(HERE, "category-map.csv")
REASSIGNED = os.path.join(DISCOVERY, "publish-reassigned.csv")
PREFLIGHT = os.path.join(DISCOVERY, "publish-preflight.json")
CONTACT = os.path.join(DISCOVERY, "publish-contact.png")
FOLIAGE = {"Trees", "Plants", "Interior_Plants"}
PRINT_LOCK = threading.Lock()
LAUNCH_LOCK = threading.Lock()


def say(msg):
    with PRINT_LOCK:
        print(msg, flush=True)


# ---------------------------------------------------------------- selection

def pascal_words(text):
    parts = [p for p in re.split(r"[-_ ]+", text.strip()) if p]
    return "".join(p[:1].upper() + p[1:] for p in parts)


def library_category(raw):
    return pascal_words(raw)


def strip_number(stem):
    m = re.match(r"^(.*)-(\d+)$", stem)
    return (m.group(1), m.group(2)) if m else (stem, None)


def base_name(stem):
    return pascal_words(strip_number(stem)[0])


def build_names(rows):
    """AssetName per row; a name collision anywhere in the 4,077 keeps the number."""
    bases = [base_name(r["stem"]) for r in rows]
    counts = {}
    for b in bases:
        counts[b] = counts.get(b, 0) + 1
    names = {}
    for row, base in zip(rows, bases):
        num = strip_number(row["stem"])[1]
        if counts[base] > 1 and num:
            names[row["relpath"]] = "%s_%s" % (base, num)
        else:
            names[row["relpath"]] = base
    return names


# Ordered keyword rules. First match wins; the keyword is kept for the map.
SUBCATEGORY_RULES = [
    ("Appliances", r"cooktop|range-hood|extractor-hood|warming-rack|\boven\b|\bfridge\b|freezer|dishwasher|washing-machine|microwave|toaster|kettle|coffee-machine|juicer|mixer|blender|food-processor"),
    ("Seating", r"\bchair\b|armchair|\bstool\b|\bbench\b|\bsofa\b|\bcouch\b|ottoman|lounger|recliner|\bpouf\b|\bseat\b|\bbooth\b|\bswing\b"),
    ("Outdoor", r"arbour|arbor|playhouse|well-cover|gazebo|pergola|shelter"),
    ("Tables", r"\btable\b|\bdesk\b|\bcounter\b|workbench|\bisland\b"),
    ("Beds", r"\bbed\b|mattress|headboard"),
    ("Storage", r"wardrobe|\bcabinet\b|shelving|\bshelf\b|bookcase|\bchest\b|drawer|sideboard|credenza|dresser|locker|cupboard|storage"),
    ("Containers", r"litter|\btrash\b|\bbin\b|\bbasket\b|\bcrate\b|\bpallet\b|container"),
    ("Planters", r"\bplanter\b|trough|\bplant\b|flower|topiary|shrub"),
    ("Accessories", r"towel|\brail\b|accessor"),
    ("Decor", r"mirror|\bdecor\b|\bprint\b|canvas|\brug\b|swatch|mural|tapestry|sculpture|\bvase\b|candle|\bclock\b"),
    ("Lighting", r"\blamp\b|\blight\b|sconce|chandelier|pendant|lantern|spotlight|floodlight"),
    ("Fencing", r"\bfence\b|fencing"),
    ("Barriers", r"railing|\bbarrier\b|bollard|barricade|\bboom\b|\bgate\b|guardrail|bike-rack|divider|grate"),
    ("Doors", r"\bdoor\b|doorway"),
    ("Windows", r"\bwindow\b|glazing|shutter"),
    ("Kiosks", r"\bkiosk\b"),
    ("ShopFittings", r"display-case|display-column|gondola|storefront|checkout|shelf-unit"),
    ("WallPanels", r"\bpanel\b|wainscot|\btile\b|cladding"),
    ("Signage", r"\bsign\b|signage|directory|\badvert\b|\bcolumn\b"),
    ("Electronics", r"\batm\b|\btv\b|monitor|\bscreen\b|computer|laptop|phone|security|\beas\b|electronic"),
    ("Food", r"\bfood\b|\bcake\b|\bbread\b|\bplate\b|\bbowl\b|\bcup\b|\bbottle\b|\bfruit\b|vegetable|\bmeat\b|\bdrink\b"),
]

# Conservative cross-category moves: a keyword that clearly belongs elsewhere.
REASSIGN_RULES = [
    ("KitchenAppliances", r"cooktop|range-hood|extractor-hood"),
    ("StreetEquipment", r"street-lamp|post-lamp|bike-rack|bollard"),
    ("WallPanels", r"acoustic-panel"),
    ("ShopFittings", r"gondola|display-case|display-column|display-fridge|multideck|bottle-fridge|can-fridge|storefront|shelf-unit"),
]

DUP_CANON = {
    "produce-display-stand": "Supermarket",
    "chocolate-layer-cake": "Food",
}

# Visual-QA withholding: discovery's tiny_tris_far heuristic flagged this
# cabinet's 31 shelf boxes as helpers. Removing them leaves two doors and a back
# panel; keeping them no longer matches the v5 cleaned bbox. Withheld, not shipped.
QA_EXCLUDED = {
    "white-storage-cabinet-023":
        "helper removal leaves two doors / back panel only (31 shelf boxes flagged "
        "tiny_tris_far); full geometry would not match the v5 cleaned bbox",
}


def keyword_match(stem, rules):
    low = stem.lower()
    for name, pattern in rules:
        m = re.search(pattern, low)
        if m:
            return name, m.group(0)
    return None, None


def subcategory_for(stem):
    name, kw = keyword_match(stem, SUBCATEGORY_RULES)
    return (name or "Misc"), (kw or "")


def reassign_for(raw_category, stem):
    for target, pattern in REASSIGN_RULES:
        m = re.search(pattern, stem.lower())
        if m and library_category(raw_category) != target:
            return target, m.group(0)
    return None, None


def row_category(row):
    return library_category(row["category"])


def row_target_category(row):
    target, kw = reassign_for(row["category"], row["stem"])
    return target or row_category(row), kw


# ---------------------------------------------------------------- inputs

def read_csv(path):
    with open(path, "r", encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def budgets_by_class():
    return {r["size_class"]: r for r in read_csv(BUDGETS)}


def pass_tolerance(row, budgets):
    b = budgets[row["size_class"]]
    return float(b["tris_max"]) * float(b["pass_through_tolerance"])


def found_map(inv_row):
    found = {}
    for path in (inv_row.get("linked_missing_found_paths") or "").split(";"):
        path = path.strip()
        if path:
            found[os.path.basename(path.replace("\\", "/")).casefold()] = path
    return found


def missing_basenames(inv_row):
    return [b.strip() for b in (inv_row.get("linked_missing_basenames") or "").split(";")
            if b.strip()]


def duplicate_canonical(rows):
    """Choose the canonical row per duplicate_name_group (only one gets published)."""
    groups = {}
    for row in rows:
        g = (row.get("duplicate_name_group") or "0").strip()
        if g and g != "0":
            groups.setdefault(g, []).append(row)
    canon = {}
    for g, members in groups.items():
        stem = members[0]["stem"]
        preferred = DUP_CANON.get(stem)
        chosen = None
        if preferred:
            chosen = next((m for m in members if m["category"] == preferred), None)
        if chosen is None and any(m["category"] == "Trees" for m in members):
            chosen = next(m for m in members if m["category"] == "Trees")
        if chosen is None:
            chosen = sorted(members, key=lambda m: m["relpath"])[0]
        canon[g] = chosen["relpath"]
    return canon


def select_candidates(catalogue, budgets, inventory, preflight=None):
    """Return (included, excluded) for the pass-through rule."""
    inv = {r["relpath"].replace("/", "\\").casefold(): r for r in inventory}
    canon = duplicate_canonical(catalogue)
    included, excluded = [], []

    def reason(row, why):
        excluded.append({"relpath": row["relpath"], "category": row["category"],
                         "action": row["action"], "tris": row["tris"],
                         "reason": why})

    for row in catalogue:
        action = row["action"]
        is_candidate = action == "pass_through"
        if not is_candidate and action == "review_size":
            is_candidate = (row["category"] not in FOLIAGE
                            and int(row["tris"] or 0) <= pass_tolerance(row, budgets))
        if not is_candidate:
            continue
        g = (row.get("duplicate_name_group") or "0").strip()
        if g and g != "0" and canon.get(g) != row["relpath"]:
            reason(row, "duplicate (canonical is %s)" % canon.get(g))
            continue
        if int(row["no_uv"] or 0) and int(row["images"] or 0):
            reason(row, "no_uv with %s image texture(s)" % row["images"])
            continue
        irow = inv.get(row["relpath"].replace("/", "\\").casefold())
        if irow is None:
            reason(row, "not in inventory.csv")
            continue
        missing = int(row["missing_images"] or 0)
        if missing:
            basenames = missing_basenames(irow)
            found = found_map(irow)
            uncovered = [b for b in basenames if b.casefold() not in found]
            if uncovered:
                reason(row, "truly_missing after relink: %d (%s)" % (
                    len(uncovered), ", ".join(uncovered[:4])))
                continue
            if not basenames:
                probe = (preflight or {}).get(row["relpath"], {})
                still = probe.get("missing_after_relink")
                if still is None:
                    reason(row, "missing images and no relink evidence (probe not run)")
                    continue
                if still:
                    reason(row, "truly_missing after relink: %d (%s)" % (
                        len(still), ", ".join(still[:4])))
                    continue
        included.append(row)
    included.sort(key=lambda r: (row_target_category(r)[0], subcategory_for(r["stem"])[0],
                                 r["stem"]))
    return included, excluded


def preflight_unknowns(catalogue, budgets, inventory, workers=4):
    """Import only rows whose missing-image evidence is incomplete."""
    inv = {r["relpath"].replace("/", "\\").casefold(): r for r in inventory}
    names = build_names(catalogue)
    todo = []
    for row in catalogue:
        action = row["action"]
        ok = action == "pass_through" or (
            action == "review_size" and row["category"] not in FOLIAGE
            and int(row["tris"] or 0) <= pass_tolerance(row, budgets))
        if not ok or not int(row["missing_images"] or 0):
            continue
        irow = inv.get(row["relpath"].replace("/", "\\").casefold())
        if irow is None:
            continue
        basenames = missing_basenames(irow)
        found = found_map(irow)
        if basenames and any(b.casefold() not in found for b in basenames):
            continue
        if basenames:
            continue
        todo.append(row)
    cache = {}
    if os.path.isfile(PREFLIGHT):
        try:
            cache = json.load(open(PREFLIGHT, encoding="utf-8"))
        except ValueError:
            cache = {}
    pending = [r for r in todo if r["relpath"] not in cache]
    if not pending:
        return cache
    say("PREFLIGHT %d candidate(s) need a Blender relink check" % len(pending))
    lock = threading.Lock()

    def probe(row):
        stem = row["stem"]
        out = os.path.join(DISCOVERY, ".preflight", stem)
        os.makedirs(out, exist_ok=True)
        cat, _kw = row_target_category(row)
        sub, _ = subcategory_for(stem)
        scale = row["scale_factor"]
        bbox = row["real_bbox_m"].strip("[]").replace(" ", "")
        cmd = [BLENDER, "--background", "--factory-startup", "--python",
               os.path.join(HERE, "pass_through.py"), "--",
               "--fbx", os.path.join(MODELS, row["relpath"].replace("/", "\\")),
               "--relpath", row["relpath"], "--name", names[row["relpath"]],
               "--out", out, "--category", cat, "--subcategory", sub,
               "--scale", str(scale), "--expected-bbox", bbox,
               "--helper-detail", row["helper_objects_detail"],
               "--probe-only"]
        with open(os.path.join(out, "probe.log"), "w", encoding="utf-8") as log:
            subprocess.run(cmd, stdout=log, stderr=subprocess.STDOUT, timeout=180)
        p = os.path.join(out, "probe.json")
        if not os.path.isfile(p):
            return row["relpath"], {"missing_after_relink": ["probe failed"],
                                    "uv_layers": [], "tris": 0}
        data = json.load(open(p, encoding="utf-8"))
        return row["relpath"], data

    with ThreadPoolExecutor(max_workers=max(1, min(6, workers))) as pool:
        futs = {pool.submit(probe, r): r for r in pending}
        for fut in as_completed(futs):
            rel, data = fut.result()
            with lock:
                cache[rel] = data
                say("PREFLIGHT %s missing=%s uv=%s" % (
                    rel, data.get("missing_after_relink"), data.get("uv_layers")))
    with open(PREFLIGHT, "w", encoding="utf-8") as f:
        json.dump(cache, f, indent=2)
    return cache


# ---------------------------------------------------------------- category map

def write_category_map(catalogue):
    reassigned = 0
    with open(CATEGORY_MAP, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f)
        w.writerow(["relpath", "library_category", "category", "subcategory", "keyword"])
        for row in catalogue:
            cat, kw = row_target_category(row)
            sub, sub_kw = subcategory_for(row["stem"])
            w.writerow([row["relpath"], row["category"], cat, sub, kw or sub_kw])
            if cat != row_category(row):
                reassigned += 1
    with open(REASSIGNED, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f)
        w.writerow(["relpath", "from", "to", "keyword"])
        for row in catalogue:
            cat, kw = row_target_category(row)
            if cat != row_category(row):
                w.writerow([row["relpath"], row["category"], cat, kw or ""])
    say("CATEGORY_MAP %s (reassigned rows=%d)" % (CATEGORY_MAP, reassigned))


# ---------------------------------------------------------------- machine cap

def blender_count():
    try:
        out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq blender.exe",
                              "/FO", "CSV", "/NH"],
                             capture_output=True, text=True, timeout=30).stdout
    except (OSError, subprocess.SubprocessError):
        return 0
    return sum(1 for line in out.splitlines() if line.lower().startswith('"blender.exe"'))


def wait_for_capacity(cap):
    t0 = time.time()
    while blender_count() >= cap:
        if time.time() - t0 > 900:
            raise RuntimeError("no Blender slot: machine has >= %d Blender processes for 15 min" % cap)
        time.sleep(3.0)


# ---------------------------------------------------------------- hashing

def sha1_file(path):
    h = hashlib.sha1()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            h.update(chunk)
    return h.hexdigest()


def content_hash(tool, src, name, cat, sub, scale, keep_helpers=False):
    h = hashlib.sha1()
    h.update(sha1_file(tool).encode())
    h.update(sha1_file(src).encode())
    h.update(("%s|%s|%s|%s|%s" % (name, cat, sub, scale,
                                  "keep" if keep_helpers else "strip")).encode())
    return h.hexdigest()


# ---------------------------------------------------------------- progress

class Progress:
    def __init__(self, path):
        self.path = path
        self.lock = threading.Lock()
        self.data = {"updated": "", "props": {}}
        if os.path.isfile(path):
            try:
                self.data = json.load(open(path, encoding="utf-8"))
            except ValueError:
                pass
            self.data.setdefault("props", {})

    def set(self, relpath, **fields):
        with self.lock:
            rec = self.data["props"].setdefault(relpath, {})
            rec.update(fields)
            rec["at"] = time.strftime("%Y-%m-%dT%H:%M:%S")
            self.data["updated"] = rec["at"]
            tmp = self.path + ".tmp"
            with open(tmp, "w", encoding="utf-8") as f:
                json.dump(self.data, f, indent=2)
            os.replace(tmp, self.path)

    def get(self, relpath):
        return self.data["props"].get(relpath, {})


# ---------------------------------------------------------------- run one

def unique_sibling(path, suffix):
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S")
    target = "%s.%s-%s" % (path, suffix, stamp)
    n = 1
    while os.path.exists(target):
        target = "%s.%s-%s-%d" % (path, suffix, stamp, n)
        n += 1
    return target


def read_json(path):
    try:
        return json.load(open(path, encoding="utf-8"))
    except (OSError, ValueError):
        return None


def run_one(ctx, row):
    name = ctx["names"][row["relpath"]]
    cat = ctx["plan"][row["relpath"]]["category"]
    sub = ctx["plan"][row["relpath"]]["subcategory"]
    src = os.path.join(MODELS, row["relpath"].replace("/", "\\"))
    dest = os.path.join(ctx["dest"], cat, sub, name)
    digest = content_hash(ctx["tool"], src, name, cat, sub,
                          row["scale_factor"], False)
    existing = read_json(os.path.join(dest, "%s.json" % name)) if os.path.isdir(dest) else None
    if existing and existing.get("content_hash") == digest:
        ctx["progress"].set(row["relpath"], status="skipped", asset=name,
                            destination=dest, content_hash=digest)
        say("SKIP %s (same content hash)" % name)
        return {"row": row, "name": name, "status": "skipped", "dest": dest}

    staging_root = os.path.join(ctx["dest"], ".staging")
    os.makedirs(staging_root, exist_ok=True)
    staging = os.path.join(staging_root, name)
    if os.path.isdir(staging):
        os.rename(staging, unique_sibling(staging, "incomplete"))
    os.makedirs(staging, exist_ok=True)
    bbox = row["real_bbox_m"].strip("[]").replace(" ", "")
    cmd = [BLENDER, "--background", "--factory-startup", "--python", ctx["tool"], "--",
           "--fbx", src, "--relpath", row["relpath"], "--name", name,
           "--out", staging, "--category", cat, "--subcategory", sub,
           "--library-category", row["category"],
           "--scale", row["scale_factor"],
           "--scale-source", row["scale_factor_source"],
           "--expected-bbox", bbox,
           "--expected-tris", row["tris"],
           "--helper-detail", row["helper_objects_detail"]]
    with LAUNCH_LOCK:
        wait_for_capacity(ctx["machine_cap"])
        log_path = os.path.join(staging, "blender.log")
        log = open(log_path, "w", encoding="utf-8")
        log.write("START %s\nCMD %s\n" % (time.strftime("%Y-%m-%d %H:%M:%S"),
                                          " ".join(cmd)))
        log.flush()
        t0 = time.time()
        proc = subprocess.Popen(cmd, stdout=log, stderr=subprocess.STDOUT)
    timed_out = False
    try:
        proc.wait(timeout=ctx["timeout"])
    except subprocess.TimeoutExpired:
        timed_out = True
        proc.kill()
        proc.wait()
    finally:
        log.close()
    wall = time.time() - t0
    report = read_json(os.path.join(staging, "%s.json" % name))
    error = read_json(os.path.join(staging, "error.json"))
    ok = bool(report and report.get("status") == "PASS"
              and os.path.isfile(os.path.join(staging, "SM_%s.fbx" % name))
              and os.path.isfile(os.path.join(staging, "preview.png")))
    if ok:
        report["content_hash"] = digest
        report["seconds_wall"] = round(wall, 2)
        with open(os.path.join(staging, "%s.json" % name), "w", encoding="utf-8") as f:
            json.dump(report, f, indent=2)
        if os.path.isdir(dest):
            old = unique_sibling(dest, "old")
            os.rename(dest, old)
            say("RENAME old %s -> %s" % (dest, old))
        os.makedirs(os.path.dirname(dest), exist_ok=True)
        os.rename(staging, dest)
        status = "PASS"
        say("DONE %s PASS tris=%s wall=%.1fs" % (
            name, report.get("tris", {}).get("final"), wall))
    else:
        failed = unique_sibling(staging, "failed")
        os.rename(staging, failed)
        status = "FAIL"
        reason = (error or {}).get("error") or (
            "timeout after %ds" % ctx["timeout"] if timed_out else "no PASS report")
        say("DONE %s FAIL %s (staging %s)" % (name, reason, failed))
    ctx["progress"].set(row["relpath"], status=status, asset=name, destination=dest,
                        content_hash=digest if ok else None,
                        wall_seconds=round(wall, 2),
                        error=None if ok else (error or {}).get("error")
                        or ("timeout" if timed_out else "no PASS report"))
    return {"row": row, "name": name, "status": status, "dest": dest,
            "report": report, "wall_seconds": wall}


# ---------------------------------------------------------------- outputs

def build_catalog(dest):
    rows = []
    for root, dirs, files in os.walk(dest):
        dirs[:] = [d for d in dirs if not d.startswith(".") and not d.startswith("_")
                   and ".old-" not in d
                   and ".withdrawn-" not in d]
        for fn in files:
            if not fn.endswith(".json") or fn.startswith("_catalog"):
                continue
            data = read_json(os.path.join(root, fn))
            if not data or data.get("status") != "PASS":
                continue
            bbox = data.get("bbox_m", {}).get("size", [0, 0, 0])
            pub = data.get("published", {})
            rows.append({
                "Category": pub.get("category", ""),
                "Subcategory": pub.get("subcategory", ""),
                "AssetName": data.get("asset_name", ""),
                "tris": data.get("tris", {}).get("final", ""),
                "real size": "%.4f x %.4f x %.4f" % tuple(bbox),
                "source relpath": data.get("source", {}).get("relpath", ""),
                "flags": ";".join(data.get("flags", [])),
            })
    rows.sort(key=lambda r: (r["Category"], r["Subcategory"], r["AssetName"]))
    path = os.path.join(dest, "_catalog.csv")
    with open(path, "w", encoding="utf-8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=["Category", "Subcategory", "AssetName", "tris",
                                          "real size", "source relpath", "flags"])
        w.writeheader()
        w.writerows(rows)
    say("CATALOG %s rows=%d" % (path, len(rows)))
    return rows


def _font(size, bold=False):
    name = "arialbd.ttf" if bold else "arial.ttf"
    try:
        return ImageFont.truetype(os.path.join(r"C:\Windows\Fonts", name), size)
    except OSError:
        return ImageFont.load_default()


def build_contact(dest):
    entries = []
    for root, dirs, files in os.walk(dest):
        dirs[:] = [d for d in dirs if not d.startswith(".") and not d.startswith("_")
                   and ".old-" not in d
                   and ".withdrawn-" not in d]
        if "preview.png" not in files:
            continue
        js = [f for f in files if f.endswith(".json") and not f.startswith("_")]
        if len(js) != 1:
            continue
        data = read_json(os.path.join(root, js[0]))
        if not data or data.get("status") != "PASS":
            continue
        entries.append((os.path.join(root, "preview.png"), data))
    entries.sort(key=lambda e: (e[1].get("published", {}).get("category", ""),
                                e[1].get("published", {}).get("subcategory", ""),
                                e[1].get("asset_name", "")))
    if not entries:
        say("CONTACT no previews")
        return None
    cols, tile, label_h, pad = 6, 220, 54, 12
    rows_n = math.ceil(len(entries) / cols)
    width = pad * 2 + cols * (tile + pad)
    height = 58 + pad + rows_n * (tile + label_h + pad)
    sheet = Image.new("RGB", (width, height), (24, 25, 28))
    d = ImageDraw.Draw(sheet)
    bold, small = _font(22, True), _font(12)
    d.text((pad, 10), "PASS-THROUGH PUBLISH - %d assets, 1.8 m figure in every preview" %
           len(entries), font=bold, fill=(240, 240, 242))
    y = 58
    for i, (path, data) in enumerate(entries):
        col = i % cols
        x = pad + col * (tile + pad)
        if i and col == 0:
            y += tile + label_h + pad
        try:
            im = Image.open(path).convert("RGB")
            im.thumbnail((tile, tile), Image.LANCZOS)
            sheet.paste(im, (x + (tile - im.width) // 2, y + (tile - im.height) // 2))
        except OSError:
            d.rectangle([x, y, x + tile, y + tile], fill=(60, 30, 30))
        pub = data.get("published", {})
        bbox = data.get("bbox_m", {}).get("size", [0, 0, 0])
        d.text((x, y + tile + 2), data.get("asset_name", ""), font=small,
               fill=(238, 238, 240))
        d.text((x, y + tile + 17), "%s/%s" % (pub.get("category", ""),
                                              pub.get("subcategory", "")),
               font=small, fill=(170, 194, 220))
        d.text((x, y + tile + 32), "%s tris  %.2f x %.2f x %.2f m" % (
            format(int(data.get("tris", {}).get("final", 0)), ","), bbox[0], bbox[1], bbox[2]),
            font=small, fill=(180, 180, 186))
    sheet.save(CONTACT)
    say("CONTACT %s %s entries=%d" % (CONTACT, sheet.size, len(entries)))
    return CONTACT


def print_tree(dest):
    lines = [dest]
    for cat in sorted(os.listdir(dest)):
        cpath = os.path.join(dest, cat)
        if not os.path.isdir(cpath) or cat.startswith("."):
            continue
        subs = [s for s in sorted(os.listdir(cpath))
                if os.path.isdir(os.path.join(cpath, s)) and not s.startswith(".")]
        lines.append("  %s/" % cat)
        for sub in subs:
            n = len([a for a in os.listdir(os.path.join(cpath, sub))
                     if os.path.isdir(os.path.join(cpath, sub, a))
                     and not a.startswith(".") and ".old-" not in a
                     and ".withdrawn-" not in a])
            lines.append("    %s/  (%d)" % (sub, n))
    return "\n".join(lines)


# ---------------------------------------------------------------- main

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dest", default=DEST)
    ap.add_argument("--workers", type=int, default=6)
    ap.add_argument("--machine-cap", type=int, default=10)
    ap.add_argument("--timeout", type=int, default=180)
    ap.add_argument("--only", default="")
    ap.add_argument("--plan-only", action="store_true")
    ap.add_argument("--skip-preflight", action="store_true")
    ap.add_argument("--no-outputs", action="store_true")
    args = ap.parse_args()
    os.makedirs(args.dest, exist_ok=True)

    catalogue = read_csv(CATALOGUE)
    budgets = budgets_by_class()
    inventory = read_csv(INVENTORY)
    dup_by_rel = {(r["relpath"] or "").replace("/", "\\").casefold():
                  (r.get("duplicate_name_group") or "0") for r in inventory}
    for row in catalogue:
        row["duplicate_name_group"] = dup_by_rel.get(
            row["relpath"].replace("/", "\\").casefold(), "0")
    preflight = {}
    if not args.skip_preflight:
        preflight = preflight_unknowns(catalogue, budgets, inventory,
                                       min(6, args.workers))
    included, excluded = select_candidates(catalogue, budgets, inventory, preflight)
    qa = [row for row in included if row["stem"] in QA_EXCLUDED]
    included = [row for row in included if row["stem"] not in QA_EXCLUDED]
    for row in qa:
        excluded.append({"relpath": row["relpath"], "category": row["category"],
                         "action": row["action"], "tris": row["tris"],
                         "reason": "QA withheld: " + QA_EXCLUDED[row["stem"]]})
    names = build_names(catalogue)
    plan = {}
    for row in included:
        cat, _kw = row_target_category(row)
        sub, _skw = subcategory_for(row["stem"])
        plan[row["relpath"]] = {"category": cat, "subcategory": sub}

    say("CANDIDATES %d publish, %d excluded" % (len(included), len(excluded)))
    for ex in excluded:
        say("EXCLUDED %s | %s | %s" % (ex["relpath"], ex["reason"], ex["action"]))
    dup = {}
    for n in names.values():
        dup[n] = dup.get(n, 0) + 1
    say("NAMES %d unique-for-collision groups" % sum(1 for v in dup.values() if v > 1))
    write_category_map(catalogue)

    if args.plan_only:
        for row in included:
            p = plan[row["relpath"]]
            say("PLAN %s | %s/%s | %s | %s tris | %s" % (
                names[row["relpath"]], p["category"], p["subcategory"],
                row["relpath"], row["tris"], row["real_bbox_m"]))
        return 0

    if args.only:
        want = {s.strip().casefold() for s in args.only.split(",") if s.strip()}
        included = [r for r in included if r["stem"].casefold() in want
                    or r["relpath"].casefold() in want]
        say("ONLY %d prop(s)" % len(included))
        if not included:
            say("ONLY matched nothing")
            return 2

    progress = Progress(PROGRESS)
    ctx = {"dest": args.dest, "names": names, "plan": plan,
           "tool": os.path.join(HERE, "pass_through.py"),
           "machine_cap": args.machine_cap, "timeout": args.timeout,
           "progress": progress}
    say("RUN %d prop(s) workers=%d machine_cap=%d timeout=%ds dest=%s" % (
        len(included), args.workers, args.machine_cap, args.timeout, args.dest))

    results = []
    with ThreadPoolExecutor(max_workers=args.workers) as pool:
        futs = {pool.submit(run_one, ctx, row): row for row in included}
        for fut in as_completed(futs):
            row = futs[fut]
            try:
                results.append(fut.result())
            except Exception as exc:
                say("ERROR %s %s: %s" % (row["relpath"], type(exc).__name__, exc))
                progress.set(row["relpath"], status="FAIL", asset=names[row["relpath"]],
                             error="%s: %s" % (type(exc).__name__, exc))
                results.append({"row": row, "name": names[row["relpath"]],
                                "status": "FAIL", "dest": None, "report": None})

    passed = sum(1 for r in results if r["status"] == "PASS")
    skipped = sum(1 for r in results if r["status"] == "skipped")
    failed = sum(1 for r in results if r["status"] == "FAIL")
    say("RUN done pass=%d skipped=%d fail=%d" % (passed, skipped, failed))
    for r in results:
        if r["status"] == "FAIL":
            say("FAILED %s" % r["row"]["relpath"])
    if not args.no_outputs:
        build_catalog(args.dest)
        build_contact(args.dest)
        say(print_tree(args.dest))
    return 0 if failed == 0 else 3


if __name__ == "__main__":
    raise SystemExit(main())
