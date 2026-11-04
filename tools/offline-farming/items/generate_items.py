#!/usr/bin/env python3
"""Generate the eighteen farming item assets and their folder metas.

Every asset is written from the food_canned.asset template, so the serialized field set and
field order cannot drift. GUIDs are deterministic:

    asset  = md5("zombera.farming.item:" + itemId)
    folder = md5("zombera.farming.folder:" + worktree-relative folder path)

Python 3, standard library only.
"""
from __future__ import annotations

import hashlib
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]
ITEMS_ROOT = ROOT / "Assets" / "02_Shared" / "ScriptableObjects" / "Items"
FARMING_ROOT = ITEMS_ROOT / "Farming"
TEMPLATE = ITEMS_ROOT / "Consumables" / "Food" / "food_canned.asset"

ITEM_GUID_SEED = "zombera.farming.item:"
FOLDER_GUID_SEED = "zombera.farming.folder:"

ITEM_TYPE_FOOD = 1
ITEM_TYPE_MATERIAL = 6

SEEDS = "Seeds"
CROPS = "Crops"
MEALS = "Meals"
FEED = "Feed"

# The single source of truth for every generated asset. Descriptions are intentionally plain and
# in the same one-line voice as the existing food items; Money Trade re-prices these later.
TABLE = [
    # -- Seeds -------------------------------------------------------------------------------
    {
        "folder": SEEDS,
        "id": "seed_potato",
        "item_type": ITEM_TYPE_MATERIAL,
        "weight": 0.02,
        "max_stack": 20,
        "volume_l": 0.05,
        "tags": ["seed", "potato"],
        "economy": 100,
        "display": "Potato seed",
        "description": "A knobbly seed potato with a few pale eyes.",
    },
    {
        "folder": SEEDS,
        "id": "seed_carrot",
        "item_type": ITEM_TYPE_MATERIAL,
        "weight": 0.02,
        "max_stack": 20,
        "volume_l": 0.05,
        "tags": ["seed", "carrot"],
        "economy": 100,
        "display": "Carrot seed",
        "description": "A pinch of tiny carrot seeds in a paper packet.",
    },
    {
        "folder": SEEDS,
        "id": "seed_corn",
        "item_type": ITEM_TYPE_MATERIAL,
        "weight": 0.02,
        "max_stack": 20,
        "volume_l": 0.05,
        "tags": ["seed", "corn"],
        "economy": 100,
        "display": "Corn seed",
        "description": "A handful of dried corn kernels kept for planting.",
    },
    {
        "folder": SEEDS,
        "id": "seed_tomato",
        "item_type": ITEM_TYPE_MATERIAL,
        "weight": 0.02,
        "max_stack": 20,
        "volume_l": 0.05,
        "tags": ["seed", "tomato"],
        "economy": 100,
        "display": "Tomato seed",
        "description": "Small flat tomato seeds scraped from a ripe fruit.",
    },
    # -- Crops -------------------------------------------------------------------------------
    {
        "folder": CROPS,
        "id": "crop_potato",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.3,
        "max_stack": 10,
        "volume_l": 0.4,
        "tags": ["vegetable", "potato"],
        "economy": 80,
        "display": "Potato",
        "description": "A firm potato dug fresh from the plot.",
    },
    {
        "folder": CROPS,
        "id": "crop_carrot",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.3,
        "max_stack": 10,
        "volume_l": 0.4,
        "tags": ["vegetable", "carrot"],
        "economy": 80,
        "display": "Carrot",
        "description": "A crisp orange carrot with its green top cut off.",
    },
    {
        "folder": CROPS,
        "id": "crop_corn",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.3,
        "max_stack": 10,
        "volume_l": 0.4,
        "tags": ["vegetable", "corn"],
        "economy": 80,
        "display": "Corn",
        "description": "A cob of sweet corn still wrapped in its husk.",
    },
    {
        "folder": CROPS,
        "id": "crop_tomato",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.3,
        "max_stack": 10,
        "volume_l": 0.4,
        "tags": ["vegetable", "tomato"],
        "economy": 80,
        "display": "Tomato",
        "description": "A ripe tomato, soft and warm from the sun.",
    },
    # -- Meals -------------------------------------------------------------------------------
    {
        "folder": MEALS,
        "id": "food_roast_potato",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.4,
        "max_stack": 5,
        "volume_l": 0.5,
        "tags": ["food"],
        "economy": 240,
        "display": "Roast potato",
        "description": "A potato roasted over the fire until the skin splits.",
    },
    {
        "folder": MEALS,
        "id": "food_vegetable_soup",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.4,
        "max_stack": 5,
        "volume_l": 0.5,
        "tags": ["food"],
        "economy": 240,
        "display": "Vegetable soup",
        "description": "A thin soup of garden vegetables and clean water.",
    },
    {
        "folder": MEALS,
        "id": "food_corn_bread",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.4,
        "max_stack": 5,
        "volume_l": 0.5,
        "tags": ["food"],
        "economy": 240,
        "display": "Corn bread",
        "description": "A dense loaf baked from ground corn.",
    },
    {
        "folder": MEALS,
        "id": "food_tomato_stew",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.4,
        "max_stack": 5,
        "volume_l": 0.5,
        "tags": ["food"],
        "economy": 240,
        "display": "Tomato stew",
        "description": "A slow-cooked stew of tomatoes and whatever else was left.",
    },
    {
        "folder": MEALS,
        "id": "food_cooked_meat",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.4,
        "max_stack": 5,
        "volume_l": 0.5,
        "tags": ["food"],
        "economy": 240,
        "display": "Cooked meat",
        "description": "A slab of meat cooked through over an open flame.",
    },
    {
        "folder": MEALS,
        "id": "food_egg",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.06,
        "max_stack": 12,
        "volume_l": 0.08,
        "tags": ["food"],
        "economy": 40,
        "display": "Egg",
        "description": "A fresh egg from the coop, still warm.",
    },
    {
        "folder": MEALS,
        "id": "food_milk",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 1.03,
        "max_stack": 4,
        "volume_l": 1.0,
        "tags": ["food"],
        "economy": 120,
        "display": "Milk (1 L)",
        "description": "A litre of fresh milk in a stoppered bottle.",
    },
    # Crafting's stew recipe already names this id, so keep it even though it is a meal.
    {
        "folder": MEALS,
        "id": "food_canned_stew",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 0.4,
        "max_stack": 5,
        "volume_l": 0.5,
        "tags": ["food"],
        "economy": 300,
        "display": "Canned stew",
        "description": "A tin of stew, eaten cold or warmed if there is a fire.",
    },
    {
        "folder": MEALS,
        "id": "food_purified_water",
        "item_type": ITEM_TYPE_FOOD,
        "weight": 1.0,
        "max_stack": 10,
        "volume_l": 1.0,
        "tags": ["food", "water"],
        "economy": 180,
        "display": "Purified water",
        "description": "A bottle of water boiled clear of grit and sickness.",
    },
    # -- Feed --------------------------------------------------------------------------------
    # A Material, not a food: it must never appear in foods.json or the needs system would eat it.
    {
        "folder": FEED,
        "id": "mat_animal_feed",
        "item_type": ITEM_TYPE_MATERIAL,
        "weight": 1.0,
        "max_stack": 20,
        "volume_l": 1.0,
        "tags": ["feed"],
        "economy": 60,
        "display": "Animal feed",
        "description": "A sack of grain and scraps for livestock.",
    },
]

FIELD_LINE = re.compile(r"^  ([A-Za-z_][A-Za-z0-9_]*):")
SCRIPT_GUID = re.compile(r"m_Script:\s*\{fileID:\s*11500000,\s*guid:\s*([0-9a-f]{32}),\s*type:\s*3\}")

FOLDER_META_TEMPLATE = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def md5_hex(text):
    return hashlib.md5(text.encode("utf-8")).hexdigest()


def item_guid(item_id):
    return md5_hex(ITEM_GUID_SEED + item_id)


def folder_guid(folder):
    return md5_hex(FOLDER_GUID_SEED + folder.relative_to(ROOT).as_posix())


def script_guid():
    match = SCRIPT_GUID.search(TEMPLATE.read_text(encoding="utf-8"))
    if not match:
        raise SystemExit("could not read the ItemDefinition script GUID from " + str(TEMPLATE))
    return match.group(1)


def number(value):
    """Format a table number the way the YAML template does (no trailing .0)."""
    if isinstance(value, int):
        return str(value)
    text = ("%g" % value)
    return text


def replace_scalar(lines, key, value):
    prefix = "  " + key + ":"
    for index, line in enumerate(lines):
        if line.startswith(prefix):
            lines[index] = prefix + " " + value
            return
    raise SystemExit("template is missing field '" + key + "'")


def replace_tags(lines, tags):
    start = None
    for index, line in enumerate(lines):
        if line == "  tags:":
            start = index
            break
    if start is None:
        raise SystemExit("template is missing the tags field")

    end = start + 1
    while end < len(lines) and lines[end].startswith("  - "):
        end += 1

    block = ["  tags:"]
    block.extend("  - " + tag for tag in tags)
    lines[start:end] = block


def render_asset(item):
    lines = TEMPLATE.read_text(encoding="utf-8").splitlines()
    replace_scalar(lines, "m_Name", item["id"])
    replace_scalar(lines, "itemId", item["id"])
    replace_scalar(lines, "displayName", item["display"])
    replace_scalar(lines, "description", item["description"])
    replace_scalar(lines, "itemType", str(item["item_type"]))
    replace_scalar(lines, "weight", number(item["weight"]))
    replace_scalar(lines, "maxStack", str(item["max_stack"]))
    replace_scalar(lines, "volumeL", number(item["volume_l"]))
    replace_scalar(lines, "mealQuality", "1")
    replace_scalar(lines, "healAmount", "0")
    replace_scalar(lines, "economyValue", str(item["economy"]))
    replace_tags(lines, item["tags"])
    return "\n".join(lines) + "\n"


def asset_meta_text(guid):
    return (
        "fileFormatVersion: 2\n"
        "guid: " + guid + "\n"
        "NativeFormatImporter:\n"
        "  externalObjects: {}\n"
        "  mainObjectFileID: 11400000\n"
        "  userData: \n"
        "  assetBundleName: \n"
        "  assetBundleVariant: \n"
    )


def write_text(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8", newline="\n")


def folder_meta_path(folder):
    return folder.parent / (folder.name + ".meta")


def write_folder_meta(folder):
    write_text(folder_meta_path(folder), FOLDER_META_TEMPLATE.format(guid=folder_guid(folder)))


def main():
    folders = [FARMING_ROOT]
    for name in (SEEDS, CROPS, MEALS, FEED):
        folders.append(FARMING_ROOT / name)

    for folder in folders:
        folder.mkdir(parents=True, exist_ok=True)
    for folder in folders:
        write_folder_meta(folder)

    for item in TABLE:
        path = FARMING_ROOT / item["folder"] / (item["id"] + ".asset")
        write_text(path, render_asset(item))
        write_text(Path(str(path) + ".meta"), asset_meta_text(item_guid(item["id"])))

    print("generated {0} assets under {1}".format(len(TABLE), FARMING_ROOT.relative_to(ROOT).as_posix()))
    print("folder metas: " + ", ".join(folder.relative_to(ROOT).as_posix() for folder in folders))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
