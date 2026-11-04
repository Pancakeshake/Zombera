#!/usr/bin/env python3
"""Proof gate for the generated farming item assets.

Exits 0 only when every rule in the F5 brief holds, including the EXPECT-FAIL control: a copy of
one asset with its itemId changed is written under %TEMP% and the same validator must reject it.

Python 3, standard library only.
"""
from __future__ import annotations

import re
import shutil
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_items as gen

FIELD_LINE = re.compile(r"^  ([A-Za-z_][A-Za-z0-9_]*):")
SCRIPT_GUID = re.compile(
    r"m_Script:\s*\{fileID:\s*11500000,\s*guid:\s*([0-9a-f]{32}),\s*type:\s*3\}"
)
META_GUID = re.compile(r"^guid:\s*([0-9a-f]{32})\s*$", re.MULTILINE)
TAG_LINE = re.compile(r"^  - (.*)$")

ITEMS_ROOT = gen.ITEMS_ROOT
FARMING_ROOT = gen.FARMING_ROOT
TEMPLATE = gen.TEMPLATE
FOODS_JSON = gen.ROOT / "Assets" / "01_Game" / "06_Inventory" / "Data" / "Resources" / "Farming" / "foods.json"
CROPS_JSON = gen.ROOT / "Assets" / "01_Game" / "06_Inventory" / "Data" / "Resources" / "Farming" / "crops.json"

FOOD_PREFIXES = ("food_", "crop_", "seed_")


def read_json(path):
    import json

    return json.loads(path.read_text(encoding="utf-8"))


def meta_guid(path):
    match = META_GUID.search(path.read_text(encoding="utf-8"))
    return match.group(1) if match else ""


def parse_asset(path):
    text = path.read_text(encoding="utf-8").replace("\r\n", "\n")
    lines = text.split("\n")
    facts = {
        "item_id": "",
        "script_guid": "",
        "fields": [],
        "tags": [],
        "scalars": {},
    }

    match = SCRIPT_GUID.search(text)
    if match:
        facts["script_guid"] = match.group(1)

    in_mono = False
    in_tags = False
    for line in lines:
        if line == "MonoBehaviour:":
            in_mono = True
            continue
        if not in_mono:
            continue

        if in_tags:
            tag = TAG_LINE.match(line)
            if tag:
                facts["tags"].append(tag.group(1))
                continue
            in_tags = False

        field = FIELD_LINE.match(line)
        if not field:
            continue

        key = field.group(1)
        if key.startswith("m_"):
            continue

        facts["fields"].append(key)
        if key == "tags":
            in_tags = True
            facts["scalars"]["tags"] = ""
            continue

        facts["scalars"][key] = line.split(":", 1)[1].strip()

    facts["item_id"] = facts["scalars"].get("itemId", "")
    return facts


def expected_scalars(item):
    return {
        "itemType": str(item["item_type"]),
        "weight": gen.number(item["weight"]),
        "stackable": "1",
        "maxStack": str(item["max_stack"]),
        "volumeL": gen.number(item["volume_l"]),
        "mealQuality": "1",
        "healAmount": "0",
        "economyValue": str(item["economy"]),
        "rarity": "0",
        "maxDurability": "0",
    }


def validate_one(item, path, template_fields, template_guid, check_meta=True):
    issues = []
    facts = parse_asset(path)

    if path.stem != item["id"]:
        issues.append(path.name + ": file name is not the itemId")
    if facts["item_id"] != path.stem:
        issues.append(path.name + ": itemId '" + facts["item_id"] + "' != file name '" + path.stem + "'")
    if facts["item_id"] != item["id"]:
        issues.append(path.name + ": itemId '" + facts["item_id"] + "' != expected '" + item["id"] + "'")
    if facts["script_guid"] != template_guid:
        issues.append(path.name + ": script GUID '" + facts["script_guid"] + "' != food_canned's " + template_guid)
    if facts["fields"] != template_fields:
        issues.append(path.name + ": serialized fields differ from food_canned.asset")
    if facts["tags"] != item["tags"]:
        issues.append(path.name + ": tags " + repr(facts["tags"]) + " != " + repr(item["tags"]))

    for key, value in expected_scalars(item).items():
        actual = facts["scalars"].get(key, "")
        if actual != value:
            issues.append(path.name + ": " + key + " '" + actual + "' != '" + value + "'")

    if not facts["scalars"].get("displayName", ""):
        issues.append(path.name + ": displayName is empty")
    if not facts["scalars"].get("description", ""):
        issues.append(path.name + ": description is empty")

    if check_meta:
        meta = Path(str(path) + ".meta")
        if not meta.exists():
            issues.append(path.name + ": missing .meta")
        else:
            guid = meta_guid(meta)
            expected = gen.item_guid(item["id"])
            if guid != expected:
                issues.append(path.name + ": meta GUID '" + guid + "' != " + expected)

    return issues


def scan_asset_ids():
    ids = {}
    for path in sorted(ITEMS_ROOT.rglob("*.asset")):
        try:
            item_id = parse_asset(path)["item_id"]
        except (OSError, UnicodeDecodeError):
            continue
        if item_id:
            ids.setdefault(item_id, []).append(path)
    return ids


def scan_meta_guids():
    guids = {}
    for path in sorted(ITEMS_ROOT.rglob("*.meta")):
        try:
            guid = meta_guid(path)
        except (OSError, UnicodeDecodeError):
            continue
        if guid:
            guids.setdefault(guid, []).append(path)
    return guids


def check_coverage(asset_ids):
    issues = []
    foods = read_json(FOODS_JSON).get("foods", [])
    for row in foods:
        item_id = row.get("id", "")
        if item_id.startswith(FOOD_PREFIXES) and item_id not in asset_ids:
            issues.append("foods.json id '" + item_id + "' has no asset under Items/")

    crops = read_json(CROPS_JSON).get("crops", [])
    for row in crops:
        for key in ("seedItemId", "cropItemId"):
            item_id = row.get(key, "")
            if not item_id:
                issues.append("crops.json crop '" + row.get("id", "?") + "' has no " + key)
            elif item_id not in asset_ids:
                issues.append("crops.json " + key + " '" + item_id + "' has no asset under Items/")

    return issues


def check_meal_foods():
    issues = []
    rows = {row.get("id", ""): row for row in read_json(FOODS_JSON).get("foods", [])}
    for item in gen.TABLE:
        if item["folder"] == gen.MEALS and item["id"] not in rows:
            issues.append("meal '" + item["id"] + "' has no foods.json row")

    expected = {"food_egg": (75, 0.04), "food_milk": (640, 0.87)}
    for item_id, (kcal, water_l) in expected.items():
        row = rows.get(item_id)
        if row is None:
            issues.append("foods.json is missing '" + item_id + "'")
            continue
        if row.get("kcal") != kcal:
            issues.append("foods.json '" + item_id + "' kcal != " + str(kcal))
        if abs(float(row.get("waterL", 0)) - water_l) > 0.0001:
            issues.append("foods.json '" + item_id + "' waterL != " + str(water_l))
    return issues


def check_collisions(asset_ids, meta_guids):
    issues = []
    seen_ids = set()
    seen_guids = set()
    for item in gen.TABLE:
        item_id = item["id"]
        if item_id in seen_ids:
            issues.append("duplicate generated itemId '" + item_id + "'")
        seen_ids.add(item_id)

        expected_path = (FARMING_ROOT / item["folder"] / (item_id + ".asset")).resolve()
        for path in asset_ids.get(item_id, []):
            if path.resolve() != expected_path:
                issues.append("itemId '" + item_id + "' collides with " + str(path))

        guid = gen.item_guid(item_id)
        if guid in seen_guids:
            issues.append("duplicate generated GUID " + guid)
        seen_guids.add(guid)

        expected_meta = Path(str(expected_path) + ".meta").resolve()
        for path in meta_guids.get(guid, []):
            if path.resolve() != expected_meta:
                issues.append("GUID " + guid + " (" + item_id + ") collides with " + str(path))

    folders = [FARMING_ROOT] + [FARMING_ROOT / name for name in (gen.SEEDS, gen.CROPS, gen.MEALS, gen.FEED)]
    for folder in folders:
        if not folder.is_dir():
            issues.append("missing folder " + folder.relative_to(gen.ROOT).as_posix())
            continue
        expected_meta = gen.folder_meta_path(folder).resolve()
        guid = gen.folder_guid(folder)
        if not expected_meta.exists():
            issues.append("missing folder meta " + expected_meta.name)
            continue
        if meta_guid(expected_meta) != guid:
            issues.append("folder meta " + expected_meta.name + " has the wrong GUID")
        for path in meta_guids.get(guid, []):
            if path.resolve() != expected_meta:
                issues.append("folder GUID " + guid + " collides with " + str(path))

    return issues


def check_assets(template_fields, template_guid):
    issues = []
    for item in gen.TABLE:
        path = FARMING_ROOT / item["folder"] / (item["id"] + ".asset")
        if not path.exists():
            issues.append("missing asset " + path.relative_to(gen.ROOT).as_posix())
            continue
        issues.extend(validate_one(item, path, template_fields, template_guid))
    return issues


def run_control(template_fields, template_guid):
    """Write a mutated copy under %TEMP%; the validator must reject it and accept the original."""
    item = next(row for row in gen.TABLE if row["id"] == "seed_potato")
    source = FARMING_ROOT / item["folder"] / (item["id"] + ".asset")
    temp_dir = Path(tempfile.mkdtemp(prefix="zombera-farming-items-"))
    try:
        temp_path = temp_dir / source.name
        original = source.read_text(encoding="utf-8")

        temp_path.write_text(original, encoding="utf-8", newline="\n")
        accepted = validate_one(item, temp_path, template_fields, template_guid, check_meta=False)
        if accepted:
            return ["control: the unmutated temp copy was rejected: " + "; ".join(accepted)]

        mutated = original.replace("  itemId: seed_potato\n", "  itemId: seed_potato_control\n", 1)
        if mutated == original:
            return ["control: could not find the itemId line to mutate"]
        temp_path.write_text(mutated, encoding="utf-8", newline="\n")

        rejected = validate_one(item, temp_path, template_fields, template_guid, check_meta=False)
        if not rejected:
            return ["control: a temp copy with a changed itemId was NOT rejected"]
        return []
    finally:
        shutil.rmtree(temp_dir, ignore_errors=True)


def report(name, issues, checks):
    checks.append((name, issues))
    if issues:
        print("FAIL " + name)
        for issue in issues:
            print("  - " + issue)
    else:
        print("PASS " + name)


def main():
    template = parse_asset(TEMPLATE)
    template_fields = template["fields"]
    template_guid = template["script_guid"]
    if not template_fields or not template_guid:
        print("FAIL could not read food_canned.asset")
        return 1

    asset_ids = scan_asset_ids()
    meta_guids = scan_meta_guids()

    checks = []
    report("coverage: foods.json + crops.json", check_coverage(asset_ids), checks)
    report("meal foods.json rows", check_meal_foods(), checks)
    report("no new itemId/GUID collisions", check_collisions(asset_ids, meta_guids), checks)
    report("generated assets match food_canned.asset", check_assets(template_fields, template_guid), checks)
    report("EXPECT-FAIL control (%TEMP%)", run_control(template_fields, template_guid), checks)

    failures = [name for name, issues in checks if issues]
    print("")
    if failures:
        print("RESULT: FAIL ({0} checks failed, {1} assets expected)".format(len(failures), len(gen.TABLE)))
        return 1

    print("RESULT: PASS ({0} assets, {1} checks, control rejected a changed itemId)".format(
        len(gen.TABLE), len(checks)))
    return 0


if __name__ == "__main__":
    sys.exit(main())
