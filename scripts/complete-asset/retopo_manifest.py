"""Resolve each registered garment's APPROVED retopo without touching the pipeline.

Pure Python (no bpy): reads `items.ITEMS`, scans the existing `clothes-fit` build
folders for the latest shipped Quad Remesher fit, then traces that fit's cut log
back to the padded blend it used.  The raw stage-1 remesh is the same stem
without `_padded`; the legacy SWAT layout keeps its raw files at the layout root.

This module is the single authority for:
  * which build is a garment's current SHIPPED fit,
  * the padded / raw paths that fit used,
  * the retopo kind (`raw` / `padded` / `MISSING`).

`scripts/blender/build_retopo_base.py` imports it, and the retopo-reuse task is
expected to reuse `source_hash()` from there rather than write a second hash.
"""
import json
import os
import re

ROOT = r"A:\Zombera\clothes-fit"
EXCLUDED_BUILDS = frozenset(range(255, 260))  # QuadriFlow / QuadWild bake-offs
NON_QR_MARKERS = ("quadriflow", "quadwild")
LEGACY_RAW = {  # legacy SWAT layout: padded lives in padded-<slug>, raw at the root
    "Swat Armour": "armour.blend",
    "Swat Pants": "pants.blend",
    "Swat Boots": "boots.blend",
    "Swat Helmet": "helmet.blend",
    "Swat_Gloves": "gloves.blend",
}
ALIASES = {  # filename/item spelling -> ITEMS key
    "Swat Gloves": "Swat_Gloves",
}
# build218 `Clothes Source` object names that differ from the ITEMS key.
SOURCE_OBJECT = {
    "Swat Boots": "Black_Boots",
    "Swat_Gloves": "Black_Armoured_Gloves",
    "Fire_Mans_Gloves": "Black_Armoured_Gloves",
}
# Pairs whose approved remesh was made one half at a time (registry `remesh_split="x"`): Surgical (build 243) and
# Brown_Leather (build 260, committed 9a6b6c943). The value is the registry's, so the reuse check can compare it.
PAIR_SPLIT = {"Surgical_Gloves", "Brown_Leather_Gloves"}
# Set = the `Clothes Source/<set>` child collection each registered row lives in
# (build218), so the new `Clothes Retopo` children can mirror it exactly.
SET_BY_ITEM = {
    "Backpack": "Backpacks",
    "Camo_boots": "Boots", "Swat Boots": "Boots", "Brown_Cowboy_Boots": "Boots",
    "Police_Hat": "Hats/Helmets", "Fire_Man_Helmet": "Hats/Helmets",
    "Police_Helmet": "Hats/Helmets", "Camo_Hat": "Hats/Helmets", "Swat Helmet": "Hats/Helmets",
    "Police_Pants": "Pants", "Camo_Pants": "Pants", "Swat Pants": "Pants",
    "Denim_Shorts": "Pants", "Gym_Shorts": "Pants", "Leather_Pants": "Pants",
    "Hi_Vis_Pants": "Pants", "Suit_Pants": "Pants",
    "Swat Armour": "Armour",
    "Swat_Gloves": "Gloves", "Fire_Mans_Gloves": "Gloves", "Black_Tactical_Gloves": "Gloves",
    "Brown_Leather_Gloves": "Gloves", "Boxing_Gloves": "Gloves",
    "Rubber_Gloves": "Gloves", "Surgical_Gloves": "Gloves",
    "Police_Shirt": "Shirts", "White_Shirt": "Shirts", "Button_Up_Shirt": "Shirts",
    "Long_shirt": "Shirts", "Singlet_Shirt": "Shirts",
    "Brown_Leather_Jacket": "Jackets", "Denim_Jacket": "Jackets",
    "Fur_Rimmed_Jacket": "Jackets", "Hi_Vis_Jacket": "Jackets",
    "High_Collared_Jacket": "Jackets", "Plaid_Jacket": "Jackets",
    "Black_Canvas_Shoes": "Shoes", "Black_Dress_Shoes": "Shoes",
    "Black_Thongs": "Shoes", "Red_Joggers": "Shoes",
}

_SPEC_ITEM = re.compile(
    r"^\s{2}([A-Za-z0-9_ ]+?)\s+(Chest|Legs|Helmet|Feet|Hands|Cape|Underwear)\b", re.M)
_SOURCES = re.compile(r"^sources\s*:\s*(.+)$", re.M)
_RUN_ITEM = re.compile(
    r"^\s{0,6}([A-Za-z0-9_ ]+?)\s+->\s+(Chest|Legs|Helmet|Feet|Hands|Cape|Underwear)\b", re.M)
_PADDED = re.compile(r'Read blend:\s*"([^"]+?_padded\.blend)"', re.I)
_BUILD = re.compile(r"^build(\d+)$")


def read_text(path):
    raw = open(path, "rb").read()
    if raw[:2] in (b"\xff\xfe", b"\xfe\xff") or raw.count(b"\x00") > len(raw) // 4:
        return raw.decode("utf-16", errors="replace")
    return raw.decode("utf-8", errors="replace")


def _canon(name):
    name = name.strip()
    return ALIASES.get(name, name)


def load_items():
    import sys
    path = os.path.join(os.path.dirname(os.path.abspath(__file__)))
    if path not in sys.path:
        sys.path.insert(0, path)
    import items
    return items


def resolved_budget(row, items):
    if row.get("poly_budget") is not None:
        return int(row["poly_budget"])
    return int(items.SLOT_DEFAULTS[row["slot"]]["poly_budget"])


def fit_items_in_build(build_dir):
    """Every garment name a build's fit step records (report, then run logs)."""
    report_found, run_found = set(), set()
    report = os.path.join(build_dir, "steps", "04-fit", "report.txt")
    if os.path.isfile(report):
        text = read_text(report)
        report_found.update(_canon(m.group(1)) for m in _SPEC_ITEM.finditer(text))
        for m in _SOURCES.finditer(text):
            report_found.update(_canon(x) for x in m.group(1).split(",") if x.strip())
    for name in ("run.log", "run2.log", "run3.log", "run4.log", "run5.log", "run6.log"):
        path = os.path.join(build_dir, name)
        if os.path.isfile(path):
            text = read_text(path)
            run_found.update(_canon(m.group(1)) for m in _RUN_ITEM.finditer(text))
    return report_found, run_found


def build_is_quad_remesher(build_dir):
    """False when the build's source log/run notes record a non-QR engine."""
    for sub in ("steps/01-source", "."):
        folder = os.path.join(build_dir, *sub.split("/"))
        if not os.path.isdir(folder):
            continue
        for name in os.listdir(folder):
            if not (name.endswith(".log") or name.endswith(".txt")):
                continue
            head = read_text(os.path.join(folder, name))[:20000].lower()
            if any(marker in head for marker in NON_QR_MARKERS):
                return False
    return True


def shipped_fits():
    """Latest non-experiment build per garment.

    A build's report summarises its last fit run, so reports win where they name
    the item (an older run.log entry for the same build is a superseded attempt).
    Run logs are the fallback for the hand-added items whose report was later
    overwritten by a one-item run (Police_* in build 218).
    """
    report_best, run_best = {}, {}
    for name in sorted(os.listdir(ROOT)):
        match = _BUILD.match(name)
        if not match:
            continue
        build = int(match.group(1))
        if build in EXCLUDED_BUILDS:
            continue
        build_dir = os.path.join(ROOT, name)
        if not build_is_quad_remesher(build_dir):
            continue
        report_items, run_items = fit_items_in_build(build_dir)
        for item in report_items:
            report_best[item] = max(build, report_best.get(item, 0))
        for item in run_items:
            run_best[item] = max(build, run_best.get(item, 0))
    return {item: report_best.get(item, run_best.get(item))
            for item in set(report_best) | set(run_best)}


def padded_cuts():
    """item -> list of (origin_build, retopo_build, padded_path) from cut logs."""
    cuts = {}
    for name in os.listdir(ROOT):
        match = _BUILD.match(name)
        if not match:
            continue
        origin = int(match.group(1))
        for dirpath, _, files in os.walk(os.path.join(ROOT, name)):
            for filename in files:
                if not (filename.startswith("cut-") and filename.endswith(".log")):
                    continue
                text = read_text(os.path.join(dirpath, filename))
                for match in _PADDED.finditer(text):
                    path = match.group(1)
                    stem = os.path.basename(path)
                    item = _canon(re.sub(r"(_\d+)?_padded\.blend$", "", stem, flags=re.I))
                    rb = re.search(r"retopo-build(\d+)|(swat-retopo)|(shirt-retopo)", path, re.I)
                    number = int(rb.group(1)) if rb and rb.group(1) else 0
                    cuts.setdefault(item, []).append((origin, number, path))
    return cuts


def _raw_for(padded_path):
    raw = re.sub(r"_padded\.blend$", ".blend", padded_path)
    return raw if os.path.isfile(raw) else None


def resolve(items_module=None):
    items = items_module or load_items()
    fits = shipped_fits()
    cuts = padded_cuts()
    records = []
    for item, row in items.ITEMS.items():
        fit = fits.get(item)
        candidates = cuts.get(item, [])
        # The shipped fit build's OWN cut log is the strongest evidence; older
        # builds are only a fallback (233/240/242/253 re-fit an existing assembly).
        own = [c for c in candidates
               if c[0] == fit and c[1] not in EXCLUDED_BUILDS]
        eligible = [c for c in candidates
                    if c[1] not in EXCLUDED_BUILDS and (fit is None or c[1] <= fit)]
        pool = own or eligible
        padded_path, retopo_build = "", 0
        if pool:
            origin, retopo_build, padded_path = max(pool, key=lambda c: (c[1], c[0]))
        raw_path = _raw_for(padded_path) if padded_path else None
        if raw_path is None and item in LEGACY_RAW:
            legacy = os.path.join(ROOT, "swat-retopo", LEGACY_RAW[item])
            raw_path = legacy if os.path.isfile(legacy) else None
        if raw_path:
            kind, use_path = "raw", raw_path
        elif padded_path:
            kind, use_path = "padded", padded_path
        else:
            kind, use_path = "MISSING", ""
        records.append(dict(
            item=item, set=SET_BY_ITEM[item],
            source_object=SOURCE_OBJECT.get(item, item),
            slot=row["slot"],
            budget=resolved_budget(row, items),
            shipped_fit_build=fit,
            retopo_build=retopo_build if retopo_build else ("legacy" if padded_path else None),
            raw_path=raw_path or "",
            padded_path=padded_path,
            from_path=use_path,
            retopo_kind=kind,
            remesh_split="x" if item in PAIR_SPLIT else "none",
            source_clean=row.get("source_clean") or "none",
            openings=row.get("openings") or "none",
            density_map=False,
            symmetry="X",
            reason=_reason(kind, item, fit, retopo_build),
        ))
    return records


def _reason(kind, item, fit, retopo_build):
    if kind != "MISSING":
        return "cut log of shipped fit %s -> retopo-build %s" % (fit, retopo_build)
    if item in ("Camo_Pants", "Camo_Hat", "Camo_boots", "Backpack"):
        return "hand-authored source; fitted in place, no remesh stage on disk"
    if item == "White_Shirt":
        return "shipped fit 218 used the 481v/438p source; only retopo is QuadriFlow build 255 (excluded)"
    return "no padded blend for the shipped fit"


def manifest(records):
    return {"generated": "2026-10-26", "root": ROOT, "items": records}


if __name__ == "__main__":
    import sys
    out = sys.argv[1] if len(sys.argv) > 1 else os.path.join(
        ROOT, "build261", "candidates.json")
    recs = resolve()
    os.makedirs(os.path.dirname(out), exist_ok=True)
    with open(out, "w", encoding="utf-8") as handle:
        json.dump(manifest(recs), handle, indent=2)
    for rec in recs:
        print("%-24s %-8s fit=%-4s rb=%-6s %s" % (
            rec["item"], rec["retopo_kind"], rec["shipped_fit_build"],
            rec["retopo_build"], rec["from_path"]))
