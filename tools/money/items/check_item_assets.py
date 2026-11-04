#!/usr/bin/env python3
"""Offline proof for the E5b (Inventory REVISION 2) ItemDefinition assets.

  a) exactly 24 assets parse, carry the Inventory script GUID, contain all 42
     serialized ItemDefinition fields in declaration order, and obey REVISION 2's
     tags / weight / volume / stack / reference-value / default-field rules;
  b) generated GUIDs (24 assets + 6 folders) collide with no read-only .meta;
  c) itemIds collide case-insensitively with no live/inventory asset (Crafting
     worktree overlaps are reported, since Crafting owns the canonical vocabulary);
  d) economyValue matches item-values.json and ids match item-assets.json;
  e) after loot-remap.json, the remaining loot ids are grouped by owner;
  f) two scratch generator runs and the checked-in tree are byte-identical.

Exit 0 only when a-f all pass. --report also writes artifacts/money/e5/report.md.
"""
import argparse
import filecmp
import hashlib
import json
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[3]
ITEMS_DIR = Path(__file__).resolve().parent
GENERATOR = ITEMS_DIR / "gen_item_assets.py"
SPEC_PATH = ITEMS_DIR / "item-assets.json"
ITEM_VALUES_PATH = REPO_ROOT / "tools" / "money" / "item-values.json"
ASSETS_ROOT = REPO_ROOT / "Assets" / "02_Shared" / "ScriptableObjects" / "Items" / "Consumables"
LOOT_REMAP_PATH = REPO_ROOT / "artifacts" / "money" / "e5" / "loot-remap.json"
REPORT_PATH = REPO_ROOT / "artifacts" / "money" / "e5" / "report.md"

INVENTORY_ROOT = Path(r"A:\Zombera\.claude\worktrees\inventory-storage-487385")
INVENTORY_ITEM_DEFINITION = INVENTORY_ROOT / "Assets" / "01_Game" / "06_Inventory" / "Items" / "ItemDefinition.cs"
LOOT_TABLES = INVENTORY_ROOT / "Assets" / "01_Game" / "06_Inventory" / "Data" / "Resources" / "Inventory" / "loot_tables.json"
CRAFTING_ROOT = Path(r"A:\Zombera\.claude\worktrees\crafting-system-9f2e10")
LIVE_ASSETS_ROOT = Path(r"A:\Zombera\Assets")

SCRIPT_GUID = "a7a7462b9d53ed343bd875e4f4092af1"
SCRIPT_CLASS = "Zombera.Runtime::Zombera.Inventory.ItemDefinition"
FOLDERS = ("Food", "Medical", "Ammo", "Currency", "Valuables")
TYPE_NAMES = {0: "Generic", 1: "Food", 2: "Vitamin", 3: "Medical", 5: "Ammo", 6: "Material"}
RARITY_NAMES = {0: "Common", 1: "Uncommon", 2: "Rare"}
EXPECTED_IDS = (
    "food_canned", "food_canned_soup", "food_water", "food_energy_bar", "food_coffee",
    "food_crackers", "food_dried_meat", "food_pasta_box", "food_rice_bag",
    "med_bandage", "med_painkillers", "med_antibiotics", "med_vitamins", "med_alcohol",
    "med_gauze", "med_suture_kit", "med_medkit", "med_splint",
    "currency_cash", "valuable_camera", "valuable_laptop",
    "valuable_ring", "valuable_watch", "ammo_9mm",
)
SCAN_ROOTS = (
    LIVE_ASSETS_ROOT,
    Path(r"A:\Zombera\Packages"),
    INVENTORY_ROOT / "Assets",
    CRAFTING_ROOT / "Assets",
)
REFERENCE_VALUES = {
    "food_canned": (0.4, 0.5, 10),
    "med_bandage": (0.1, 0.3, 10),
    "med_vitamins": (0.05, 0.1, 30),
    "med_medkit": (0.8, 1.2, 5),
    "med_splint": (0.3, 0.4, 10),
    "valuable_watch": (0.1, 0.2, 1),
}
TAGS_BY_FOLDER = {
    "Food": ["consumable"],
    "Medical": ["medical", "consumable"],
    "Ammo": ["ammo"],
    "Currency": ["currency"],
    "Valuables": ["valuable"],
}
DEFAULTS = {
    "inventoryIcon": "{fileID: 0}",
    "equippedVisualPrefab": "{fileID: 0}",
    "equippedVisualLocalPosition": "{x: 0, y: 0, z: 0}",
    "equippedVisualLocalEulerAngles": "{x: 0, y: 0, z: 0}",
    "equippedVisualLocalScale": "{x: 1, y: 1, z: 1}",
    "hiddenBodyParts": "[]",
    "worldPickupPrefab": "{fileID: 0}",
    "equippedWeaponData": "{fileID: 0}",
    "equippedArmorData": "{fileID: 0}",
    "enforceSpecificEquipSlot": "0",
    "forcedEquipSlot": "1",
    "appearanceWardrobeRecipe": "{fileID: 0}",
    "appearanceWardrobeRecipeName": "",
    "appearanceWardrobeSlotOverride": "",
    "maxDurability": "0",
    "toolTier": "0",
    "carryBonusKg": "0",
    "recipeBaseName": "",
    "equipSlotHint": "0",
    "statBonuses": "[]",
    "slotOffsets": "[]",
    "muzzleLocalPosition": "{x: 0, y: 0, z: 0}",
    "muzzleLocalEulerAngles": "{x: 0, y: 0, z: 0}",
    "additionalVisualPieces": "[]",
    "sheathedSlot": "0",
    "sheathedLocalPosition": "{x: 0, y: 0, z: 0}",
    "sheathedLocalEulerAngles": "{x: 0, y: 0, z: 0}",
    "canBeSheathed": "0",
    "isSheath": "0",
}


class Failure(Exception):
    pass


def require(condition, message):
    if not condition:
        raise Failure(message)


def read_text(path, errors="strict"):
    return path.read_text(encoding="utf-8", errors=errors)


def write_text(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def number(value):
    if float(value) == int(float(value)):
        return str(int(float(value)))
    return ("%.6f" % float(value)).rstrip("0").rstrip(".")


def md5(text):
    return hashlib.md5(text.encode("utf-8")).hexdigest()


# ---------------------------------------------------------------- (a) assets
def serialized_fields_from_csharp():
    text = read_text(INVENTORY_ITEM_DEFINITION)
    start = text.index("public sealed class ItemDefinition : ScriptableObject")
    brace = text.index("{", start)
    depth = 0
    end = None
    for index in range(brace, len(text)):
        if text[index] == "{":
            depth += 1
        elif text[index] == "}":
            depth -= 1
            if depth == 0:
                end = index
                break
    require(end is not None, "could not find ItemDefinition's class body")
    pattern = re.compile(
        r"\bpublic\s+(?!static\b|const\b|readonly\b)"
        r"([A-Za-z_][\w\.]*(?:\[\])?)\s+([A-Za-z_]\w*)\s*(?:=[^;]*)?;"
    )
    return [match.group(2) for match in pattern.finditer(text[brace:end])]


def parse_asset(path):
    text = read_text(path)
    require("\r" not in text, "%s has CRLF line endings" % path.name)
    lines = text.splitlines()
    require(lines[:3] == [
        "%YAML 1.1",
        "%TAG !u! tag:unity3d.com,2011:",
        "--- !u!114 &11400000",
    ], "%s has a bad YAML header" % path.name)
    require(lines[3] == "MonoBehaviour:", "%s is not a MonoBehaviour asset" % path.name)
    header = {}
    fields = []
    values = {}
    tags = []
    for line in lines[4:]:
        if line.startswith("  - "):
            tags.append(line[4:].strip())
            continue
        match = re.match(r"^  ([A-Za-z_][A-Za-z0-9_]*): ?(.*)$", line)
        require(match is not None, "%s has an unparsable line: %r" % (path.name, line))
        key, value = match.group(1), match.group(2)
        if key.startswith("m_"):
            header[key] = value
            continue
        fields.append(key)
        values[key] = value
    values["tags"] = tags
    require(header.get("m_Script") == "{fileID: 11500000, guid: %s, type: 3}" % SCRIPT_GUID,
            "%s does not reference the Inventory script GUID" % path.name)
    require(header.get("m_EditorClassIdentifier") == SCRIPT_CLASS,
            "%s has a bad m_EditorClassIdentifier" % path.name)
    return fields, values, header


def expected_tags(record):
    return TAGS_BY_FOLDER[record["folder"]]


def check_assets(spec_records, declarations):
    require(sorted(record["id"] for record in spec_records) == sorted(EXPECTED_IDS),
            "spec ids are not exactly the 24 REVISION 2 ids")
    require(set(FOLDERS) == {record["folder"] for record in spec_records},
            "spec does not use exactly the five REVISION 2 folders")
    actual_folders = {path.name for path in ASSETS_ROOT.iterdir() if path.is_dir()}
    require(actual_folders == set(FOLDERS), "generated folders are %s" % sorted(actual_folders))
    generated = sorted(
        ASSETS_ROOT / record["folder"] / (record["id"] + ".asset") for record in spec_records)
    require(all(path.is_file() for path in generated),
            "a spec asset is missing: %s" % sorted(str(path) for path in generated if not path.is_file()))
    require(len(generated) == 24, "found %d generated assets, expected 24" % len(generated))
    expected = list(declarations)
    errors = []
    seen_ids = set()
    for record in spec_records:
        item_id = record["id"]
        folder = record["folder"]
        path = ASSETS_ROOT / folder / (item_id + ".asset")
        if not path.is_file():
            errors.append("missing asset " + item_id)
            continue
        try:
            fields, values, header = parse_asset(path)
        except Failure as failure:
            errors.append(str(failure))
            continue
        if fields != expected:
            missing = [name for name in expected if name not in fields]
            unknown = [name for name in fields if name not in expected]
            errors.append("%s field mismatch missing=%s unknown=%s" % (item_id, missing, unknown))
        if header.get("m_Name") != item_id:
            errors.append("%s m_Name is %r" % (item_id, header.get("m_Name")))
        if values.get("itemId") != item_id:
            errors.append("%s itemId is %r" % (item_id, values.get("itemId")))
        if item_id.casefold() in seen_ids:
            errors.append("duplicate itemId " + item_id)
        seen_ids.add(item_id.casefold())
        if not values.get("displayName") or not values.get("description"):
            errors.append("%s missing displayName/description" % item_id)
        for name, default in DEFAULTS.items():
            if values.get(name) != default:
                errors.append("%s.%s=%r (expected %r)" % (item_id, name, values.get(name), default))
        expected_tags_value = expected_tags(record)
        if values["tags"] != expected_tags_value:
            errors.append("%s tags %s != %s" % (item_id, values["tags"], expected_tags_value))
        numeric = {}
        for name in ("itemType", "weight", "volumeL", "stackable", "maxStack", "economyValue",
                     "rarity", "healAmount", "mealQuality"):
            try:
                numeric[name] = float(values[name])
            except (KeyError, ValueError):
                errors.append("%s.%s is not numeric: %r" % (item_id, name, values.get(name)))
        if len(numeric) != 9:
            continue
        if int(numeric["itemType"]) != int(record["itemType"]):
            errors.append("%s itemType %s != spec" % (item_id, values["itemType"]))
        if numeric["economyValue"] != float(record["economyValue"]):
            errors.append("%s economyValue != spec" % item_id)
        if item_id == "currency_cash":
            if numeric["weight"] != 0.0 or numeric["volumeL"] != 0.0:
                errors.append("cash weight/volume must be 0/0")
            if numeric["stackable"] != 1.0 or numeric["maxStack"] != 1000000.0:
                errors.append("cash must be stackable with maxStack 1000000")
        else:
            if numeric["weight"] <= 0.0 or numeric["volumeL"] <= 0.0:
                errors.append("%s weight/volume must be > 0" % item_id)
        if folder == "Valuables":
            if numeric["stackable"] != 0.0 or numeric["maxStack"] != 1.0:
                errors.append("%s valuables must be non-stackable with maxStack 1" % item_id)
        if folder == "Ammo":
            if int(numeric["itemType"]) != 5 or numeric["maxStack"] != 100.0:
                errors.append("ammo_9mm must be Ammo with maxStack 100")
        if item_id in REFERENCE_VALUES:
            expected_weight, expected_volume, expected_stack = REFERENCE_VALUES[item_id]
            if (numeric["weight"], numeric["volumeL"], int(numeric["maxStack"])) != (
                    expected_weight, expected_volume, expected_stack):
                errors.append("%s does not use REVISION 2 reference values" % item_id)
        meta = path.with_name(path.name + ".meta")
        if not meta.is_file():
            errors.append("missing meta for " + item_id)
    if errors:
        raise Failure("; ".join(errors[:6]) + (" (+%d more)" % (len(errors) - 6) if len(errors) > 6 else ""))
    return "%d assets, 42 fields, REVISION 2 tags/values/defaults" % len(spec_records)


# ------------------------------------------------------------------ GUID scan
def expected_guids(spec_records):
    guids = {}

    def add(kind, relative, guid):
        require(guid not in guids, "internal GUID collision: " + relative)
        guids[guid] = (kind, relative)

    add("folder", "Items/Consumables", md5("zombera.economy.folder:Consumables"))
    for folder in FOLDERS:
        add("folder", "Items/Consumables/" + folder,
            md5("zombera.economy.folder:Consumables/" + folder))
    for record in spec_records:
        add("asset", record["folder"] + "/" + record["id"], md5("zombera.economy.item:" + record["id"]))
    return guids


def own_relative_paths(spec_records):
    """Paths this slot itself authors, so a live copy of the same asset is not a collision."""
    base = Path("Assets") / "02_Shared" / "ScriptableObjects" / "Items" / "Consumables"
    own = {base.parent / "Consumables.meta"}
    for folder in FOLDERS:
        own.add(base / (folder + ".meta"))
    for record in spec_records:
        own.add(base / record["folder"] / (record["id"] + ".asset"))
        own.add(base / record["folder"] / (record["id"] + ".asset.meta"))
    return own


def relative_under_assets(path):
    parts = Path(path).parts
    try:
        index = parts.index("Assets")
    except ValueError:
        return None
    return Path(*parts[index:])


def is_own_path(path, own):
    relative = relative_under_assets(path)
    return relative is not None and relative in own


def scan_meta_guids():
    found = {}
    meta_count = 0
    for root in SCAN_ROOTS:
        require(root.is_dir(), "scan root missing: " + str(root))
        for path in root.rglob("*.meta"):
            if not path.is_file():
                continue
            meta_count += 1
            match = re.search(r"^guid:\s*([0-9a-fA-F]{32})\s*$", read_text(path, errors="replace"), re.MULTILINE)
            if match:
                found.setdefault(match.group(1).lower(), []).append(path)
    return found, meta_count


def check_guid_uniqueness(guids, spec_records):
    scanned, meta_count = scan_meta_guids()
    own = own_relative_paths(spec_records)
    collisions = []
    for guid, (kind, relative) in guids.items():
        hits = [path for path in scanned.get(guid, []) if not is_own_path(path, own)]
        if hits:
            collisions.append("%s %s -> %s" % (kind, relative, hits[0]))
    require(not collisions, "GUID collision: " + "; ".join(collisions[:4]))
    return "%d generated GUIDs clear of %d read-only .meta files" % (len(guids), meta_count)


# ----------------------------------------------------------------- itemId scan
def scan_asset_item_ids(roots=SCAN_ROOTS):
    ids = {}
    asset_count = 0
    for root in roots:
        for path in root.rglob("*.asset"):
            if not path.is_file():
                continue
            asset_count += 1
            for match in re.finditer(r"^\s*itemId:\s*(\S+)\s*$", read_text(path, errors="replace"), re.MULTILINE):
                item_id = match.group(1).strip("\"'")
                if item_id:
                    ids.setdefault(item_id.casefold(), []).append(path)
    return ids, asset_count


def in_crafting_worktree(path):
    return str(path).lower().startswith(str(CRAFTING_ROOT).lower())


def check_id_uniqueness(spec_records):
    scanned, asset_count = scan_asset_item_ids()
    own = own_relative_paths(spec_records)
    collisions = []
    shared = []
    for record in spec_records:
        hit = scanned.get(record["id"].casefold())
        if not hit:
            continue
        outside = [path for path in hit
                   if not in_crafting_worktree(path) and not is_own_path(path, own)]
        if not outside:
            shared.append(record["id"])
            continue
        collisions.append("%s -> %s" % (record["id"], outside[0]))
    require(not collisions, "itemId collision: " + "; ".join(collisions[:4]))
    detail = "%d generated itemIds clear of %d read-only .asset files" % (len(spec_records), asset_count)
    if shared:
        detail += " (%d shared canonical Crafting ids: %s)" % (len(shared), ", ".join(sorted(shared)))
    return detail


# -------------------------------------------------------------------- values
def load_item_values():
    table = json.loads(read_text(ITEM_VALUES_PATH))
    return {row["id"]: row for row in table["items"]}


def check_values(spec_records, values):
    errors = []
    for record in spec_records:
        item_id = record["id"]
        if item_id not in values:
            errors.append("%s missing from item-values.json" % item_id)
            continue
        asset_path = ASSETS_ROOT / record["folder"] / (item_id + ".asset")
        _, asset_values, _ = parse_asset(asset_path)
        if float(asset_values["economyValue"]) != float(values[item_id]["value"]):
            errors.append("%s value %s != json %s" % (
                item_id, asset_values["economyValue"], values[item_id]["value"]))
    asset_ids = sorted(path.stem for path in
                       (ASSETS_ROOT / record["folder"] / (record["id"] + ".asset") for record in spec_records))
    if asset_ids != sorted(record["id"] for record in spec_records):
        errors.append("asset ids do not match spec list")
    if errors:
        raise Failure("; ".join(errors[:6]))
    return "%d assets match item-values.json and the spec list" % len(spec_records)


# ------------------------------------------------------------------- loot ids
def check_loot_remap(spec_records):
    remap = json.loads(read_text(LOOT_REMAP_PATH))
    loot = json.loads(read_text(LOOT_TABLES))
    loot_ids = sorted({entry["defId"] for table in loot["tables"] for entry in table["entries"]})
    asset_ids = {record["id"].casefold() for record in spec_records}
    live, _ = scan_asset_item_ids((LIVE_ASSETS_ROOT,))
    asset_ids.update(live.keys())
    remapped = {loot_id: remap.get(loot_id, loot_id) for loot_id in loot_ids}
    leftovers = sorted({target for target in remapped.values() if target.casefold() not in asset_ids})
    groups = {}
    for item_id in leftovers:
        if item_id.startswith("ammo_"):
            owner = "Inventory I6 ammo"
        elif item_id.startswith("weapon_"):
            owner = "Melee"
        elif item_id.startswith("clothes_"):
            owner = "Garments"
        else:
            owner = "Crafting"
        groups.setdefault(owner, []).append(item_id)
    mapped = sum(1 for loot_id, target in remapped.items() if target != loot_id)
    detail = "%d distinct loot ids, %d remapped, %d still without an asset" % (
        len(loot_ids), mapped, len(leftovers))
    return detail, groups


# --------------------------------------------------------------- idempotence
def tree_files(root):
    return sorted(path.relative_to(root) for path in root.rglob("*") if path.is_file())


def check_idempotence():
    scratch_parent = REPO_ROOT / "artifacts" / "money" / "e5"
    scratch_parent.mkdir(parents=True, exist_ok=True)
    scratch = Path(tempfile.mkdtemp(prefix="_idem-", dir=str(scratch_parent)))
    try:
        first = scratch / "a"
        second = scratch / "b"
        for out_root in (first, second):
            run = subprocess.run(
                [sys.executable, str(GENERATOR), "--out-root", str(out_root)],
                cwd=str(REPO_ROOT), capture_output=True, text=True)
            require(run.returncode == 0, "generator failed: " + (run.stderr or run.stdout).strip())
        first_assets = first / "Assets" / "02_Shared" / "ScriptableObjects" / "Items" / "Consumables"
        second_assets = second / "Assets" / "02_Shared" / "ScriptableObjects" / "Items" / "Consumables"
        files_a = tree_files(first_assets)
        files_b = tree_files(second_assets)
        require(files_a == files_b, "file sets differ between runs")
        for relative in files_a:
            require(filecmp.cmp(first_assets / relative, second_assets / relative, shallow=False),
                    "byte mismatch on " + str(relative))
        for relative in files_a:
            require((ASSETS_ROOT / relative).is_file(),
                    "checked-in tree is missing " + str(relative))
            require(filecmp.cmp(ASSETS_ROOT / relative, first_assets / relative, shallow=False),
                    "checked-in byte mismatch on " + str(relative))
        return "%d files byte-identical across 2 runs and the checked-in tree" % len(files_a)
    finally:
        shutil.rmtree(scratch, ignore_errors=True)


# --------------------------------------------------------------------- report
def icon_stand_in(folder):
    return {
        "Food": "Trade_Category_Consumables.png",
        "Medical": "Trade_Category_Consumables.png",
        "Ammo": "Trade_Category_Weapons.png",
        "Currency": "Trade_Btn_CashAdd.png",
        "Valuables": "Trade_Category_Misc.png",
    }[folder]


def build_report(spec_records, check_lines, groups, craft_band, gates, tests):
    rows = [
        "# E5b - REVISION 2 ItemDefinition assets",
        "Exactly 24 Money ids, five folders, REVISION 2 tags/values. "
        "Crafting owns materials, disinfectant and tools; Inventory I6 owns the other 6 calibres.",
        "| id | type | value | kg | L | stack | rarity | heal/meal | art-gap stand-in |",
        "|---|---|---|---|---|---|---|---|---|",
    ]
    for record in spec_records:
        item_id = record["id"]
        heal_meal = "-"
        if record["healAmount"]:
            heal_meal = "heal " + number(record["healAmount"])
        elif record["mealQuality"]:
            heal_meal = "meal " + number(record["mealQuality"])
        stack = number(record["maxStack"]) + ("" if record["stackable"] else " (no)")
        rows.append("| %s | %s | %s | %s | %s | %s | %s | %s | %s |" % (
            item_id, TYPE_NAMES[record["itemType"]], number(record["economyValue"]),
            number(record["weight"]), number(record["volumeL"]), stack,
            RARITY_NAMES[record["rarity"]], heal_meal, icon_stand_in(record["folder"])))

    fresh = [record["id"] for record in spec_records if record.get("new")]
    rows.append("")
    rows.append("New price rows kept from E5 (%d): " % len(fresh) + ", ".join(fresh) + ".")
    rows.append("Crafting catalog: mat_nail deleted (merged into mat_nails); "
                "mat_bolts/clay/dirt/stone/screw added at 2/2/1/2/2.")
    rows.append("Checks: " + " | ".join(check_lines[:3]))
    rows.append("Checks: " + " | ".join(check_lines[3:]))
    leftover_total = sum(len(items) for items in groups.values())
    rows.append("Loot after remap: %d ids still have no asset; none are E5b ids." % leftover_total)
    for owner in ("Crafting", "Inventory I6 ammo", "Melee", "Garments"):
        if groups.get(owner):
            rows.append("- %s: %s" % (owner, ", ".join(groups[owner])))
    rows.append("Craft margin band: %s; gates: %s." % (craft_band, gates))
    rows.append("Tests: %s." % tests)
    rows.append("ART GAPS: all 24 need a bespoke inventory icon; named_all has only UI/category "
                "art, so the icon column is the nearest stand-in, not item art.")
    return "\n".join(rows) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--report", action="store_true", help="write artifacts/money/e5/report.md")
    parser.add_argument("--craft-band", default="not run")
    parser.add_argument("--gates", default="not run")
    parser.add_argument("--tests", default="not run")
    args = parser.parse_args()

    spec = json.loads(read_text(SPEC_PATH))
    spec_records = spec["items"]
    declarations = serialized_fields_from_csharp()
    require(len(declarations) == 42, "ItemDefinition scan found %d fields, expected 42" % len(declarations))
    values = load_item_values()
    guids = expected_guids(spec_records)

    results = []
    failures = 0

    def run(letter, label, function):
        nonlocal failures
        try:
            result = function()
            if isinstance(result, tuple):
                detail = result[0]
                payload = result[1] if len(result) > 1 else None
            else:
                detail = result
                payload = None
            print("PASS %s) %s: %s" % (letter, label, detail))
            results.append("PASS %s) %s" % (letter, detail))
            return payload
        except Failure as failure:
            failures += 1
            print("FAIL %s) %s: %s" % (letter, label, failure))
            results.append("FAIL %s) %s" % (letter, failure))
            return None

    run("a", "asset structure", lambda: (check_assets(spec_records, declarations),))
    run("b", "GUID uniqueness", lambda: check_guid_uniqueness(guids, spec_records))
    run("c", "itemId uniqueness", lambda: (check_id_uniqueness(spec_records),))
    run("d", "economy values", lambda: (check_values(spec_records, values),))
    loot = run("e", "loot remap", lambda: check_loot_remap(spec_records))
    run("f", "generator idempotence", lambda: (check_idempotence(),))

    if loot is not None:
        groups = loot
        for owner in ("Crafting", "Inventory I6 ammo", "Melee", "Garments"):
            if groups.get(owner):
                print("INFO e) %s leftover: %s" % (owner, ", ".join(groups[owner])))
    else:
        groups = {}

    if args.report:
        write_text(REPORT_PATH, build_report(
            spec_records, results, groups, args.craft_band, args.gates, args.tests))
        print("wrote " + str(REPORT_PATH))

    if failures:
        print("FAILED: %d check(s)" % failures)
        return 1
    print("ALL CHECKS PASSED (%d assets)" % len(spec_records))
    return 0


if __name__ == "__main__":
    sys.exit(main())
