#if UNITY_EDITOR
// UmaWeaponRepair.Register.cs
// ItemSaveRegistry registration and the post-run verification.
//
// REGISTER REUSES UmaRegisterStage's MECHANISM, not its code path. That stage does three things: index UMA
// slot/overlay/recipe assets, persist the indexer, and add the item to ItemSaveRegistry. A weapon carries
// no UMA assets at all - it attaches to a socket that EquipmentSystem resolves through the humanoid Avatar -
// so only the third applies, and it is reproduced here rather than invoked, because invoking the stage would
// drag in EvilAddAsset/ForceSave on Assets/UMA/ for no reason.
//
// ItemSaveRegistry matters because a missing entry does not error: the save system resolves items by itemId
// and an unregistered item simply loads back as null. That is a silent data loss, which is why it is checked
// rather than assumed.
//
// VERIFY READS AND NEVER WRITES. It re-loads the finished item from disk and states plainly what is and is
// not in place; the result never drives a move or a delete.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using Zombera.Data;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        private static void RegisterItem(ItemDefinition item, StringBuilder builder)
        {
            if (item == null)
                return;

            var guids = AssetDatabase.FindAssets("t:ItemSaveRegistry");
            if (guids == null || guids.Length == 0)
            {
                builder.AppendLine("  register: NOTE no ItemSaveRegistry asset in the project; item is not " +
                                   "registered for saves.");
                return;
            }

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(path);
                if (registry == null)
                    continue;

                registry.items ??= new List<ItemDefinition>();

                var existing = registry.items.Find(entry => entry != null && entry.itemId == item.itemId);
                if (existing != null && existing != item)
                {
                    // Two assets claiming one itemId is a content bug: Initialize() keeps the first and only
                    // warns. Surface it rather than letting the pipeline quietly add a third.
                    builder.AppendLine("  register: WARNING itemId '" + item.itemId + "' is already held by '" +
                                       existing.name + "' (" + AssetDatabase.GetAssetPath(existing) + ").");
                }

                if (existing == null)
                {
                    registry.items.Add(item);
                    EditorUtility.SetDirty(registry);
                    UmaScopedSave.Save(registry);
                    builder.AppendLine("  register: added to ItemSaveRegistry (" + path + "), entries=" +
                                       registry.items.Count);
                }
                else
                {
                    builder.AppendLine("  register: already in ItemSaveRegistry (" + path + ").");
                }

                return;
            }
        }

        /// <summary>Re-reads the finished item from disk and reports what is actually in place.</summary>
        private static void VerifyItem(WeaponRepairPlan plan, StringBuilder builder)
        {
            builder.AppendLine("  -- verify --");
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.TargetItemDefinitionPath);
            if (item == null)
            {
                builder.AppendLine("     itemDefinition " + plan.TargetItemDefinitionPath + " : MISSING");
                return;
            }

            var icon = AssetDatabase.LoadAssetAtPath<global::UnityEngine.Sprite>(plan.TargetIconPath);
            var weapon = AssetDatabase.LoadAssetAtPath<WeaponData>(plan.TargetWeaponDataPath);

            builder.AppendLine("     itemDefinition " + plan.TargetItemDefinitionPath + " : OK itemId=" +
                               item.itemId + " type=" + (int)item.itemType);
            builder.AppendLine("     weaponData     " + plan.TargetWeaponDataPath + " : " +
                               (weapon == null
                                   ? "MISSING"
                                   : "OK id=" + weapon.weaponId + " category=" + weapon.weaponCategory +
                                     " profile=" + weapon.animationProfileId));
            builder.AppendLine("     icon           " + plan.TargetIconPath + " : " +
                               (icon == null ? "MISSING" : "OK"));
            builder.AppendLine("     wired          equippedWeaponData=" + Wired(item.equippedWeaponData) +
                               " inventoryIcon=" + Wired(item.inventoryIcon) + " equippedVisualPrefab=" +
                               Wired(item.equippedVisualPrefab));
            AppendRemainingFlatFiles(plan, builder);
        }

        // ReferenceEquals bypasses UnityEngine.Object's `== null`, which is true for a destroyed or unloadable
        // object - the fake null a broken serialized reference produces. Comparing through the overload is
        // what lets this line tell a dangling reference from a wired one, which is its whole job here.
        private static string Wired(object reference)
        {
            var missing = reference is global::UnityEngine.Object unity ? unity == null : reference == null;
            return missing ? "NULL" : "set";
        }

        /// <summary>
        ///     What is still sitting in the old flat folder afterwards. Reported, never removed - an empty
        ///     folder and a stranded file are both for a human to decide on, and this tool has no delete path.
        /// </summary>
        private static void AppendRemainingFlatFiles(WeaponRepairPlan plan, StringBuilder builder)
        {
            if (!WeaponRepairAssets.FolderExists(plan.FlatFolder))
            {
                builder.AppendLine("     flatFolder     " + plan.FlatFolder + " : gone");
                return;
            }

            var remaining = EnumerateFlatFolderFiles(plan.FlatFolder);
            var stragglers = new List<string>();
            for (var i = 0; i < remaining.Count; i++)
            {
                if (!IsAccountedFor(plan, remaining[i]))
                    stragglers.Add(remaining[i]);
            }

            builder.AppendLine("     flatFolder     " + plan.FlatFolder + " : " + stragglers.Count +
                               " file(s) still there (reported, never deleted)");
            for (var i = 0; i < stragglers.Count; i++)
                builder.AppendLine("       left: " + stragglers[i]);
        }

        private static bool IsAccountedFor(WeaponRepairPlan plan, string path)
        {
            return string.Equals(path, plan.Entry.ItemDefinitionPath, System.StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.Entry.ExistingWeaponDataPath,
                       System.StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.TargetItemDefinitionPath, System.StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.TargetWeaponDataPath, System.StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(path, plan.TargetIconPath, System.StringComparison.OrdinalIgnoreCase);
        }
    }
}
#endif
