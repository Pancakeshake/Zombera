#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UMA;
using UnityEditor;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    /// <summary>
    ///     Removes pipeline-owned assets that the CURRENT inputs would not produce - stale recipes, items,
    ///     armour and icons left behind by a renamed or deleted variant.
    ///     <para>
    ///     <b>It runs AFTER the build, and that ordering is the whole design.</b> The first version ran BEFORE
    ///     it and deleted everything so the run could rebuild from scratch. That changes the GUID of every
    ///     asset it deletes, which breaks every reference to them - and it broke the item itself: measured,
    ///     `Data/T-shirt.asset` came back with an empty `itemId`, a null recipe and default field values, so
    ///     equipping did nothing. Overwriting in place is the correct behaviour; only assets that are genuinely
    ///     no longer wanted may be deleted.
    ///     </para>
    ///     <para>
    ///     <b>What it must never touch is the other half of the design.</b> Only four known generated places,
    ///     and inside them only files belonging to this item:
    ///     </para>
    ///     <list type="bullet">
    ///         <item><c>UMA_&lt;Item&gt;/</c> - slot, overlay, recipes</item>
    ///         <item><c>Data/</c> - ItemDefinition and ArmorData</item>
    ///         <item><c>Icons/</c> - rendered icons</item>
    ///         <item><c>Material/Generated/</c> - generated masks, and ONLY that subfolder</item>
    ///     </list>
    ///     <para>
    ///     It never touches <c>Material/*.png</c> directly, because that is where the ARTIST puts authored
    ///     textures (§18) and an authored albedo, normal or emission map is unrecoverable if deleted. It never
    ///     touches <c>Model/</c> or the inbox source, and never reaches outside the item folder.
    ///     </para>
    /// </summary>
    public static class UmaItemPrune
    {
        /// <summary>What a sweep removed, for the run report.</summary>
        public sealed class Report
        {
            /// <summary>Deleted asset paths, followed by any indented de-registration notes.</summary>
            public readonly List<string> Deleted = new List<string>();

            /// <summary>
            ///     ASSETS that actually left the project. A de-registration note is kept in <see cref="Deleted" />
            ///     so the operator still sees it, but it deleted no file, so it must not inflate the sweep tally.
            /// </summary>
            public int DeletedCount { get; private set; }

            public void RecordDeletion(string path)
            {
                Deleted.Add(path);
                DeletedCount++;
            }
        }

        /// <summary>
        ///     Deletes this item's stale assets, keeping exactly the names the run should have produced.
        ///     <paramref name="variantNames" /> is the variant list the run was given, so a variant that was
        ///     removed from the declaration has its recipe, item, armour and icon swept.
        /// </summary>
        public static Report RemoveStale(string itemFolder, string itemName,
            IReadOnlyList<string> variantNames)
        {
            var report = new Report();
            if (string.IsNullOrEmpty(itemFolder) || string.IsNullOrEmpty(itemName))
                return report;

            var keepData = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keepUma = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keepIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            keepData.Add(itemName);
            keepData.Add(itemName + "_Armor");

            // THE WEAPON BRANCH WRITES THIS AND NOTHING KEPT IT, so a weapon item deleted its own tuning
            // asset on every run: BuildWeaponItem created Data/<Item>_WeaponData.asset, then this sweep ran
            // 11 lines later, matched it via BelongsToItem, found it absent from keepData and deleted it.
            // Measured on the first weapon batch ever run: all 14 weapons came back with a null
            // equippedWeaponData and 14 WeaponData assets gone. Garments never hit it because their Data
            // outputs are <Item> and <Item>_Armor, which were already listed - a weapon-shaped hole in a
            // clothing-shaped allow-list.
            keepData.Add(itemName + "_WeaponData");

            keepUma.Add(itemName + "_slot");
            keepUma.Add(itemName + "_Overlay");
            keepUma.Add(itemName + "_Recipe");
            keepIcons.Add(itemName);

            if (variantNames != null)
            {
                for (var i = 0; i < variantNames.Count; i++)
                {
                    var variant = itemName + "_" + variantNames[i];
                    keepData.Add(variant);
                    keepData.Add(variant + "_Armor");
                    keepUma.Add(variant + "_Recipe");
                    keepIcons.Add(variant);
                }
            }

            Sweep(itemFolder + "/UMA_" + itemName, itemName, keepUma, report);
            Sweep(itemFolder + "/Data", itemName, keepData, report);
            Sweep(itemFolder + "/Icons", itemName, keepIcons, report);
            SweepGenerated(itemFolder, itemName, report);

            if (report.DeletedCount > 0)
                AssetDatabase.Refresh();

            return report;
        }

        private static void Sweep(string folder, string itemName, HashSet<string> keep, Report report)
        {
            if (!AssetDatabase.IsValidFolder(folder))
                return;

            foreach (var guid in AssetDatabase.FindAssets("t:Object", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var directory = Path.GetDirectoryName(path);
                if (directory == null) continue;

                // FindAssets recurses; only the folder itself is ours to sweep.
                if (!string.Equals(directory.Replace('\\', '/'), folder, StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = Path.GetFileNameWithoutExtension(path);
                if (!BelongsToItem(name, itemName)) continue;
                if (keep.Contains(name)) continue;

                // NOT UMA'S WORKING FILES. `CreateSlotData` builds a temporary skinned prefab
                // (`<Item>_TempSkinned.prefab`) inside the item's UMA folder and reads the slot's bones back
                // out of it. It looks exactly like an output - it is named after the item and lives in a folder
                // this class owns - but it is an INTERMEDIATE, and deleting it between runs is what broke the
                // next BuildSlot with `NullReferenceException at UMAMeshData.FindRoot`, because the prefab
                // UMA then re-saved at that path came back with an all-null bone array.
                if (IsUmaWorkingFile(name)) continue;

                // An item leaving the project must leave the SAVE REGISTRY too, or it lingers as an entry that
                // resolves to null - which does not error, it just silently loads nothing.
                // ORDER: the delete is attempted FIRST and the registry is edited only once it succeeded. The other
                // way round, a failed delete (a read-only file, an asset held open by an import) left a live
                // definition that the save system could no longer resolve.
                var definition = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
                var itemId = definition != null ? definition.itemId : null;

                if (!AssetDatabase.DeleteAsset(path))
                    continue;

                report.RecordDeletion(path);
                Deregister(itemId, report);
            }
        }

        /// <summary>
        ///     Files UMA writes and manages itself while BUILDING a slot. They are not pipeline output and must
        ///     survive between runs.
        /// </summary>
        private static bool IsUmaWorkingFile(string assetName)
        {
            return assetName.EndsWith("_TempSkinned", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     Generated textures are named per channel AND per tint mode, so the set changes when a material
        ///     stops being tinted. Anything belonging to this item that is not a current generated name is
        ///     stale by definition, since nothing in this folder is authored.
        /// </summary>
        private static void SweepGenerated(string itemFolder, string itemName, Report report)
        {
            var folder = itemFolder + "/Material/Generated";
            if (!AssetDatabase.IsValidFolder(folder))
                return;

            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var suffixes = new[] { "_Albedo_Mask", "_Albedo_Flat", "_Normal_Flat", "_Metallic_Flat" };
            for (var i = 0; i < suffixes.Length; i++)
                keep.Add(itemName + suffixes[i]);

            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var directory = Path.GetDirectoryName(path);
                if (directory == null) continue;
                if (!string.Equals(directory.Replace('\\', '/'), folder, StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = Path.GetFileNameWithoutExtension(path);
                if (!BelongsToItem(name, itemName)) continue;
                if (keep.Contains(name)) continue;

                if (AssetDatabase.DeleteAsset(path))
                    report.RecordDeletion(path);
            }
        }

        /// <summary>
        ///     The item itself, or one of its variants. <c>T-shirt</c> matches <c>T-shirt_Red</c> and does NOT
        ///     match <c>T-Shirt1</c>, so a neighbouring item with a longer name can never be swallowed.
        /// </summary>
        public static bool BelongsToItem(string assetName, string itemName)
        {
            if (string.Equals(assetName, itemName, StringComparison.OrdinalIgnoreCase))
                return true;

            return assetName.StartsWith(itemName + "_", StringComparison.OrdinalIgnoreCase);
        }

        private static void Deregister(string itemId, Report report)
        {
            if (string.IsNullOrEmpty(itemId))
                return;

            var guids = AssetDatabase.FindAssets("t:ItemSaveRegistry");
            for (var i = 0; i < guids.Length; i++)
            {
                var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(
                    AssetDatabase.GUIDToAssetPath(guids[i]));
                if (registry == null || registry.items == null) continue;

                var removed = registry.items.RemoveAll(item => item == null || item.itemId == itemId);
                if (removed <= 0) continue;

                EditorUtility.SetDirty(registry);
                // SetDirty alone leaves the removal in memory only, and the Refresh at the end of RemoveStale
                // does not persist dirty objects - it would return on the next domain reload.
                UmaScopedSave.Save(registry);
                report.Deleted.Add("  (deregistered '" + itemId + "' from " + registry.name + ")");
            }
        }
    }
}
#endif
