#if UNITY_EDITOR
// UmaWeaponRepair.Report.cs
// The report sections. Every one of these is a pure StringBuilder append off a plan that was built by
// reading the AssetDatabase - no section writes anything, which is what makes Report() a real dry run
// rather than a "dry run" that quietly creates a folder on the way past.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        private static void AppendSourceSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            builder.AppendLine();
            builder.AppendLine("-- source ItemDefinition --");
            builder.AppendLine("  declared : " + plan.Entry.ItemDefinitionPath);

            if (plan.ResolvedItemDefinitionPath == null)
            {
                builder.AppendLine("  resolved : NOT FOUND");
                return;
            }

            builder.AppendLine("  resolved : " + plan.ResolvedItemDefinitionPath +
                               (string.Equals(plan.ResolvedItemDefinitionPath, plan.Entry.ItemDefinitionPath,
                                   StringComparison.OrdinalIgnoreCase)
                                   ? string.Empty
                                   : "   (declared path did not resolve; found here instead)"));
            builder.AppendLine("  itemId   : " + plan.ResolvedItemId);
            builder.AppendLine("  display  : " + plan.ResolvedDisplayName);
        }

        private static void AppendDataSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            builder.AppendLine();
            builder.AppendLine("-- equippedWeaponData --");

            if (plan.Actions.Exists(a => a.Kind == WeaponRepairActionKind.MoveWeaponData))
            {
                builder.AppendLine("  resolves : yes -> " + plan.ResolvedWeaponDataPath);
                builder.AppendLine("  plan     : MOVE it into Data/ (do NOT recreate - the GUID is referenced)");

                var stamp = FindAction(plan, WeaponRepairActionKind.StampWeaponData);
                if (stamp != null)
                    builder.AppendLine("  category : " + stamp.Reason);

                return;
            }

            if (plan.Actions.Exists(a => a.Kind == WeaponRepairActionKind.CreateWeaponData))
            {
                builder.AppendLine("  resolves : NO (" + (plan.WeaponDataReferenceIsDangling
                    ? "dangling GUID - the asset does not exist anywhere"
                    : "null reference") + ")");
                builder.AppendLine("  WEAPON DATA MISSING -> will create " + plan.TargetWeaponDataPath);
                return;
            }

            if (plan.ResolvedWeaponDataPath != null)
                builder.AppendLine("  resolves : yes -> " + plan.ResolvedWeaponDataPath + " (already in place)");
            else
                builder.AppendLine("  resolves : (not inspected - the item could not be resolved)");
        }

        private static void AppendActionsSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            builder.AppendLine();
            builder.AppendLine("-- planned actions (" + plan.Actions.Count + ") --");

            if (plan.Actions.Count == 0)
            {
                builder.AppendLine("  (none - nothing to consolidate)");
                return;
            }

            for (var i = 0; i < plan.Actions.Count; i++)
            {
                var action = plan.Actions[i];
                if (action.Kind == WeaponRepairActionKind.CreateWeaponData)
                {
                    builder.AppendLine("  CREATE  " + action.Destination);
                    builder.AppendLine("            " + action.Reason);
                    continue;
                }

                if (action.Kind == WeaponRepairActionKind.StampWeaponData)
                {
                    builder.AppendLine("  STAMP   " + action.Destination);
                    builder.AppendLine("            " + action.Reason);
                    continue;
                }

                builder.AppendLine("  MOVE    " + action.Source);
                builder.AppendLine("       -> " + action.Destination);
                builder.AppendLine("            " + action.Reason);
            }
        }

        /// <summary>
        ///     The <c>ItemDefinition</c> rewrites <see cref="StampItemDefinition" /> performs AFTER the action
        ///     list - <c>itemId</c>, <c>displayName</c>, <c>itemType</c>, the equip-slot pair and
        ///     <c>equippedWeaponData</c>. They are not plan actions, so without this section the dry run never
        ///     said they happen. Only fields whose value would actually change are printed.
        /// </summary>
        /// <returns>The number of fields the stamp would rewrite; 0 when it would change nothing.</returns>
        private static int AppendItemDefinitionSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            if (!WouldStampItemDefinition(plan))
                return 0;

            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.ResolvedItemDefinitionPath);
            if (item == null)
                return 0;

            var lines = DescribeItemDefinitionRewrites(plan, item);

            builder.AppendLine();
            builder.AppendLine("-- ItemDefinition field rewrites (" + lines.Count +
                               ", applied after the actions above) --");

            if (lines.Count == 0)
            {
                builder.AppendLine("  (none - every definitional field already matches)");
                return 0;
            }

            for (var i = 0; i < lines.Count; i++)
                builder.AppendLine("  " + lines[i]);

            return lines.Count;
        }

        /// <summary>
        ///     One line per field <see cref="StampItemDefinition" /> would change on the resolved
        ///     <c>ItemDefinition</c>, in the same order the method writes them. Empty when it would change none.
        /// </summary>
        private static List<string> DescribeItemDefinitionRewrites(WeaponRepairPlan plan, ItemDefinition item)
        {
            var lines = new List<string>();
            var expectedId = "weapon_" + plan.Entry.ItemName.ToLowerInvariant();
            var expectedDisplayName = ChooseDisplayName(plan, item);
            var weaponDataWillBeAtTarget = WeaponRepairAssets.Exists(plan.TargetWeaponDataPath) ||
                                           plan.Actions.Exists(a =>
                                               a.Kind == WeaponRepairActionKind.CreateWeaponData ||
                                               a.Kind == WeaponRepairActionKind.MoveWeaponData);
            var currentWeaponData = item.equippedWeaponData != null
                ? AssetDatabase.GetAssetPath(item.equippedWeaponData)
                : "(null)";

            if (!string.Equals(item.itemId, expectedId, StringComparison.Ordinal))
                lines.Add("itemId            : " + (string.IsNullOrEmpty(item.itemId) ? "(empty)" : item.itemId) +
                          " -> " + expectedId);

            if (!string.Equals(item.displayName, expectedDisplayName, StringComparison.Ordinal))
                lines.Add("displayName       : " +
                          (string.IsNullOrEmpty(item.displayName) ? "(empty)" : item.displayName) + " -> " +
                          expectedDisplayName);

            if (item.itemType != ItemType.Weapon)
                lines.Add("itemType          : " + item.itemType + " -> " + ItemType.Weapon);

            if (!item.enforceSpecificEquipSlot)
                lines.Add("enforceSpecificEquipSlot : false -> true");

            if (item.forcedEquipSlot != EquipmentSlot.PrimaryWeapon)
                lines.Add("forcedEquipSlot   : " + item.forcedEquipSlot + " -> " + EquipmentSlot.PrimaryWeapon);

            if (weaponDataWillBeAtTarget &&
                !string.Equals(currentWeaponData, plan.TargetWeaponDataPath, StringComparison.OrdinalIgnoreCase))
            {
                lines.Add("equippedWeaponData: " + currentWeaponData + " -> " + plan.TargetWeaponDataPath);
            }

            return lines;
        }

        /// <summary>
        ///     Mirrors <see cref="ApplyPlan" />: the stamp runs only on the full-repair path, so the dry run must
        ///     not advertise it for a blocked, refused, already-repaired or icon-only item.
        /// </summary>
        private static bool WouldStampItemDefinition(WeaponRepairPlan plan)
        {
            if (plan.BlockerPresent || plan.Collisions.Count > 0)
                return false;

            return !(plan.AlreadyRepaired && plan.RepairedByTargetRoot) && !NeedsIconOnlyRecovery(plan);
        }

        /// <summary>The first action of a kind, or null - lets the report surface one plan detail inline.</summary>
        private static WeaponRepairAction FindAction(WeaponRepairPlan plan, WeaponRepairActionKind kind)
        {
            for (var i = 0; i < plan.Actions.Count; i++)
            {
                if (plan.Actions[i].Kind == kind)
                    return plan.Actions[i];
            }

            return null;
        }

        private static void AppendCollisionsSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            builder.AppendLine();
            builder.AppendLine("-- collisions (" + plan.Collisions.Count + ") --");

            if (plan.Collisions.Count == 0)
            {
                builder.AppendLine("  (none - every destination is free)");
                return;
            }

            for (var i = 0; i < plan.Collisions.Count; i++)
                builder.AppendLine("  REFUSING: " + plan.Collisions[i]);

            builder.AppendLine("  A collision is FATAL for this item. Nothing is overwritten, ever.");
        }

        /// <summary>
        ///     Notes about a file the plan moves that is ALSO referenced by a different item, so the move
        ///     happens exactly once and its GUID survives for every referrer.
        /// </summary>
        private static void AppendSharedMoveSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            if (string.IsNullOrEmpty(plan.Entry.SharedMoveNote))
                return;

            builder.AppendLine();
            builder.AppendLine("-- shared assets moved exactly once --");
            builder.AppendLine("  " + plan.Entry.SharedMoveNote);
        }

        private static void AppendLeftBehindSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            builder.AppendLine();
            builder.AppendLine("-- left in place, NOT moved (" + plan.LeftBehind.Count + ") --");

            if (plan.LeftBehind.Count == 0)
            {
                builder.AppendLine("  (none - every file in the flat folder is accounted for)");
                return;
            }

            for (var i = 0; i < plan.LeftBehind.Count; i++)
            {
                builder.AppendLine("  " + plan.LeftBehind[i].Path);
                builder.AppendLine("      " + plan.LeftBehind[i].Note);
            }
        }

        private static void AppendDuplicatesSection(StringBuilder builder, WeaponRepairPlan plan)
        {
            if (plan.Duplicates.Count == 0)
                return;

            builder.AppendLine();
            builder.AppendLine("-- known duplicates (" + plan.Duplicates.Count + ") - REPORTED, NOT TOUCHED --");
            for (var i = 0; i < plan.Duplicates.Count; i++)
            {
                builder.AppendLine("  " + plan.Duplicates[i].Path);
                builder.AppendLine("      " + plan.Duplicates[i].Note);
            }

            builder.AppendLine("  Resolving a duplicate is a content decision - which asset is canonical, and " +
                               "what points at the other. This tool does not make it.");
        }

        private static void AppendOutcomeSection(
            StringBuilder builder,
            WeaponRepairPlan plan,
            int itemDefinitionRewrites)
        {
            builder.AppendLine();
            builder.AppendLine("-- outcome --");

            if (plan.BlockerPresent)
            {
                builder.AppendLine("  BLOCKED: " + plan.Blocked);
                return;
            }

            if (plan.AlreadyRepaired && plan.RepairedByTargetRoot)
            {
                builder.AppendLine("  ALREADY REPAIRED - " + plan.TargetItemDefinitionPath + ", " +
                                   plan.TargetWeaponDataPath + " and " + plan.TargetIconPath +
                                   " all exist. The job would do nothing.");
                return;
            }

            if (NeedsIconOnlyRecovery(plan))
            {
                builder.AppendLine("  PARTIAL - " + plan.TargetItemDefinitionPath + " and " +
                                   plan.TargetWeaponDataPath + " exist but " + plan.TargetIconPath +
                                   " does not; the job would capture the icon only.");
                return;
            }

            if (plan.Collisions.Count > 0)
            {
                builder.AppendLine("  WOULD REFUSE - destination collision(s) above must be resolved by hand.");
                return;
            }

            builder.AppendLine("  WOULD REPAIR: " + plan.Actions.Count + " action(s)" +
                               (itemDefinitionRewrites > 0
                                   ? " plus " + itemDefinitionRewrites + " ItemDefinition field rewrite(s)"
                                   : string.Empty) +
                               ", " + plan.LeftBehind.Count + " file(s) left alone. Re-run the same item through " +
                               "QueueRepair(\"" + plan.Entry.ItemName + "\") to apply.");
        }
    }
}
#endif
