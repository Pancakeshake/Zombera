// Writes and describes the M1/M1b ItemDefinition assets. Layout, field order and .meta shape are copied
// from snapshot 462802f38 (SledgeHammer.asset / Katana.asset, Recipe_Bandage.asset.meta); the six
// Inventory I3/I4 fields are inserted where Inventory's ItemDefinition declares them.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class ItemAssetDocument
    {
        public CraftingItem Item;
        public string Folder;
        public string ItemId;
        public string Guid;
        public string AssetPath;
        public string AssetDiskPath;
        public string MetaDiskPath;
        public string AssetText;
        public string MetaText;

        public bool IsDoctored;
    }

    public static class ItemAssetFormat
    {
        public const string ExpectedScriptGuid = "a7a7462b9d53ed343bd875e4f4092af1";

        public static string GuidForItem(string itemId)
        {
            return ItemFolders.Md5Hex("zombera.crafting.item." + itemId);
        }

        public static List<ItemAssetDocument> BuildDocuments(CraftingItemTable table, string scriptGuid)
        {
            var documents = new List<ItemAssetDocument>(table.Items.Count);
            for (var i = 0; i < table.Items.Count; i++)
            {
                var item = table.Items[i];
                var folder = ItemFolders.For(item.Folder);
                var guid = GuidForItem(item.ItemId);
                var fileName = item.ItemId + ".asset";
                var disk = Path.Combine(folder.DiskDir, fileName);
                documents.Add(new ItemAssetDocument
                {
                    Item = item,
                    Folder = folder.Name,
                    ItemId = item.ItemId,
                    Guid = guid,
                    AssetPath = folder.RelativeDir + "/" + fileName,
                    AssetDiskPath = disk,
                    MetaDiskPath = disk + ".meta",
                    AssetText = BuildYaml(item, scriptGuid),
                    MetaText = BuildMeta(guid)
                });
            }

            return documents;
        }

        public static string BuildYaml(CraftingItem item, string scriptGuid)
        {
            var lines = new List<string>
            {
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
                "  m_Script: {fileID: 11500000, guid: " + scriptGuid + ", type: 3}",
                "  m_Name: " + item.ItemId,
                "  m_EditorClassIdentifier: Zombera.Gameplay::Zombera.Inventory.ItemDefinition"
            };

            Add(lines, "itemId", item.ItemId);
            Add(lines, "displayName", item.DisplayName);
            Add(lines, "description", item.Description);
            Add(lines, "inventoryIcon", "{fileID: 0}");
            Add(lines, "equippedVisualPrefab", "{fileID: 0}");
            Add(lines, "equippedVisualLocalPosition", "{x: 0, y: 0, z: 0}");
            Add(lines, "equippedVisualLocalEulerAngles", "{x: 0, y: 0, z: 0}");
            Add(lines, "equippedVisualLocalScale", "{x: 1, y: 1, z: 1}");
            Add(lines, "hiddenBodyParts", "[]");
            Add(lines, "worldPickupPrefab", "{fileID: 0}");
            Add(lines, "equippedWeaponData", "{fileID: 0}");
            Add(lines, "equippedArmorData", "{fileID: 0}");
            Add(lines, "enforceSpecificEquipSlot", "0");
            Add(lines, "forcedEquipSlot", "1");
            Add(lines, "appearanceWardrobeRecipe", "{fileID: 0}");
            Add(lines, "appearanceWardrobeRecipeName", "");
            Add(lines, "appearanceWardrobeSlotOverride", "");
            Add(lines, "itemType", item.ItemType.ToString(CultureInfo.InvariantCulture));
            Add(lines, "weight", Float(item.Weight));
            Add(lines, "stackable", item.Stackable ? "1" : "0");
            Add(lines, "maxStack", item.MaxStack.ToString(CultureInfo.InvariantCulture));
            Add(lines, "maxDurability", item.MaxDurability.ToString(CultureInfo.InvariantCulture));
            Add(lines, "volumeL", Float(item.VolumeL));
            Add(lines, "toolTier", item.ToolTier.ToString(CultureInfo.InvariantCulture));
            Add(lines, "carryBonusKg", Float(item.CarryBonusKg));
            Add(lines, "recipeBaseName", item.RecipeBaseName);
            Add(lines, "equipSlotHint", EquipSlotHintValue(item.EquipSlotHint).ToString(CultureInfo.InvariantCulture));
            Add(lines, "healAmount", Float(item.HealAmount));
            Add(lines, "mealQuality", Float(item.MealQuality));
            Add(lines, "economyValue", item.EconomyValue.ToString(CultureInfo.InvariantCulture));
            Add(lines, "rarity", RarityValue(item.Rarity).ToString(CultureInfo.InvariantCulture));
            lines.Add("  tags:");
            for (var i = 0; i < item.Tags.Count; i++)
            {
                lines.Add("  - " + item.Tags[i]);
            }

            Add(lines, "statBonuses", "[]");
            Add(lines, "slotOffsets", "[]");
            Add(lines, "muzzleLocalPosition", "{x: 0, y: 0, z: 0}");
            Add(lines, "muzzleLocalEulerAngles", "{x: 0, y: 0, z: 0}");
            Add(lines, "additionalVisualPieces", "[]");
            Add(lines, "sheathedSlot", "0");
            Add(lines, "sheathedLocalPosition", "{x: 0, y: 0, z: 0}");
            Add(lines, "sheathedLocalEulerAngles", "{x: 0, y: 0, z: 0}");
            Add(lines, "canBeSheathed", "0");
            Add(lines, "isSheath", "0");

            return string.Join("\n", lines) + "\n";
        }

        public static string BuildMeta(string guid)
        {
            return string.Join("\n", new[]
            {
                "fileFormatVersion: 2",
                "guid: " + guid,
                "NativeFormatImporter:",
                "  externalObjects: {}",
                "  mainObjectFileID: 11400000",
                "  userData: ",
                "  assetBundleName: ",
                "  assetBundleVariant: "
            }) + "\n";
        }

        public static string BuildFolderMeta(string guid)
        {
            return string.Join("\n", new[]
            {
                "fileFormatVersion: 2",
                "guid: " + guid,
                "folderAsset: yes",
                "DefaultImporter:",
                "  externalObjects: {}",
                "  userData: ",
                "  assetBundleName: ",
                "  assetBundleVariant: "
            }) + "\n";
        }

        public static int RarityValue(string rarity)
        {
            return string.Equals(rarity, "Uncommon", StringComparison.Ordinal) ? 1 : 0;
        }

        public static int EquipSlotHintValue(string hint)
        {
            // Inventory's EquipSlotHint: None=0, Primary=1, Secondary=2, Holster=3, Melee=4, Tool=5, Garment=6.
            return string.Equals(hint, "None", StringComparison.Ordinal) ? 0 : -1;
        }

        public static string Float(float value)
        {
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static void Add(List<string> lines, string field, string value)
        {
            lines.Add("  " + field + ": " + value);
        }
    }
}
