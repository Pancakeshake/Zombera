#!/usr/bin/env python3
"""Generate consumable/valuable ItemDefinition assets from item-assets.json.

Every GUID is fixed and deterministic:
  asset  = md5("zombera.economy.item:"   + itemId)
  folder = md5("zombera.economy.folder:" + path relative to .../Items)

Re-running writes byte-identical LF output. --out-root lets the offline checker
generate into a scratch folder outside Assets for the idempotence proof.
Authoring is append-only: assets this spec does not name are left untouched
(Inventory I6 owns the extra Ammo assets in the same Consumables tree).
"""
import argparse
import hashlib
import json
import sys
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parents[3]
SPEC_PATH = Path(__file__).resolve().parent / "item-assets.json"
RELATIVE_ASSETS = Path("Assets") / "02_Shared" / "ScriptableObjects" / "Items" / "Consumables"

SCRIPT_GUID = "a7a7462b9d53ed343bd875e4f4092af1"
SCRIPT_CLASS = "Zombera.Runtime::Zombera.Inventory.ItemDefinition"
FOLDERS = ("Food", "Medical", "Ammo", "Currency", "Valuables")

ASSET_HEADER = "\n".join((
    "%YAML 1.1",
    "%TAG !u! tag:unity3d.com,2011:",
    "--- !u!114 &11400000",
    "MonoBehaviour:",
    "  m_ObjectHideFlags: 0",
    "  m_CorrespondingSourceObject: {fileID: 0}",
    "  m_PrefabInstance: {fileID: 0}",
    "  m_PrefabAsset: {fileID: 0}",
    "  m_GameObject: {fileID: 0}",
    "  m_Enabled: 1",
    "  m_EditorHideFlags: 0",
    "  m_Script: {fileID: 11500000, guid: " + SCRIPT_GUID + ", type: 3}",
))

ASSET_META = """fileFormatVersion: 2
guid: %s
NativeFormatImporter:
  externalObjects: {}
  mainObjectFileID: 11400000
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

FOLDER_META = """fileFormatVersion: 2
guid: %s
folderAsset: yes
DefaultImporter:
  externalObjects: {}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def md5_hex(text):
    return hashlib.md5(text.encode("utf-8")).hexdigest()


def item_guid(item_id):
    return md5_hex("zombera.economy.item:" + item_id)


def folder_guid(relative_folder):
    return md5_hex("zombera.economy.folder:" + relative_folder)


def number(value):
    """Unity-style float/int scalar: 1 -> '1', 0.4 -> '0.4', 0.005 -> '0.005'."""
    if float(value) == int(float(value)):
        return str(int(float(value)))
    return ("%.6f" % float(value)).rstrip("0").rstrip(".")


def write_text(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)


def asset_text(record):
    tags = record["tags"]
    tag_block = (["  tags:"] + ["  - " + tag for tag in tags]) if tags else ["  tags: []"]
    lines = [
        ASSET_HEADER,
        "  m_Name: " + record["id"],
        "  m_EditorClassIdentifier: " + SCRIPT_CLASS,
        "  itemId: " + record["id"],
        "  displayName: " + record["displayName"],
        "  description: " + record["description"],
        "  inventoryIcon: {fileID: 0}",
        "  equippedVisualPrefab: {fileID: 0}",
        "  equippedVisualLocalPosition: {x: 0, y: 0, z: 0}",
        "  equippedVisualLocalEulerAngles: {x: 0, y: 0, z: 0}",
        "  equippedVisualLocalScale: {x: 1, y: 1, z: 1}",
        "  hiddenBodyParts: []",
        "  worldPickupPrefab: {fileID: 0}",
        "  equippedWeaponData: {fileID: 0}",
        "  equippedArmorData: {fileID: 0}",
        "  enforceSpecificEquipSlot: 0",
        "  forcedEquipSlot: 1",
        "  appearanceWardrobeRecipe: {fileID: 0}",
        "  appearanceWardrobeRecipeName: ",
        "  appearanceWardrobeSlotOverride: ",
        "  itemType: " + number(record["itemType"]),
        "  weight: " + number(record["weight"]),
        "  stackable: " + ("1" if record["stackable"] else "0"),
        "  maxStack: " + number(record["maxStack"]),
        "  maxDurability: " + number(record.get("maxDurability", 0)),
        "  volumeL: " + number(record["volumeL"]),
        "  toolTier: " + number(record.get("toolTier", 0)),
        "  carryBonusKg: " + number(record.get("carryBonusKg", 0)),
        "  recipeBaseName: " + record.get("recipeBaseName", ""),
        "  equipSlotHint: " + number(record.get("equipSlotHint", 0)),
        "  healAmount: " + number(record["healAmount"]),
        "  mealQuality: " + number(record["mealQuality"]),
        "  economyValue: " + number(record["economyValue"]),
        "  rarity: " + number(record["rarity"]),
    ] + tag_block + [
        "  statBonuses: []",
        "  slotOffsets: []",
        "  muzzleLocalPosition: {x: 0, y: 0, z: 0}",
        "  muzzleLocalEulerAngles: {x: 0, y: 0, z: 0}",
        "  additionalVisualPieces: []",
        "  sheathedSlot: 0",
        "  sheathedLocalPosition: {x: 0, y: 0, z: 0}",
        "  sheathedLocalEulerAngles: {x: 0, y: 0, z: 0}",
        "  canBeSheathed: 0",
        "  isSheath: 0",
    ]
    return "\n".join(lines) + "\n"


def load_spec():
    spec = json.loads(SPEC_PATH.read_text(encoding="utf-8"))
    records = spec["items"]
    seen = set()
    for record in records:
        item_id = record["id"]
        if item_id in seen:
            raise SystemExit("duplicate id in spec: " + item_id)
        seen.add(item_id)
        if record["folder"] not in FOLDERS:
            raise SystemExit("bad folder for %s: %s" % (item_id, record["folder"]))
    return records


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--out-root",
        default=None,
        help="Folder that contains the project's Assets/ directory (default: this worktree).",
    )
    args = parser.parse_args()

    records = load_spec()
    assets_root = (Path(args.out_root) if args.out_root else REPO_ROOT) / RELATIVE_ASSETS

    write_text(assets_root.parent / "Consumables.meta", FOLDER_META % folder_guid("Consumables"))
    for folder in FOLDERS:
        write_text(assets_root / (folder + ".meta"),
                   FOLDER_META % folder_guid("Consumables/" + folder))

    for record in records:
        folder_path = assets_root / record["folder"]
        write_text(folder_path / (record["id"] + ".asset"), asset_text(record))
        write_text(folder_path / (record["id"] + ".asset.meta"),
                   ASSET_META % item_guid(record["id"]))

    print("generated %d item assets under %s" % (len(records), assets_root))
    return 0


if __name__ == "__main__":
    sys.exit(main())
