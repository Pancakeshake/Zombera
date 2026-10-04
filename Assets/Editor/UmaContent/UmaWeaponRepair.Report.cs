#if UNITY_EDITOR
// UmaWeaponRepair.Report.cs
// The report sections. Every one of these is a pure StringBuilder append off a plan that was built by
// reading the AssetDatabase - no section writes anything, which is what makes Report() a real dry run
// rather than a "dry run" that quietly creates a folder on the way past.

using System;
using System.Text;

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

        private static void AppendOutcomeSection(StringBuilder builder, WeaponRepairPlan plan)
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
                builder.AppendLine("  ALREADY REPAIRED - " + plan.TargetItemDefinitionPath + " and " +
                                   plan.TargetIconPath + " both exist. The job would do nothing.");
                return;
            }

            if (plan.AlreadyRepaired)
            {
                builder.AppendLine("  ALREADY REPAIRED (target Data + Icons exist) - the job would only capture " +
                                   "the icon. A second ItemDefinition still exists at " +
                                   plan.ResolvedItemDefinitionPath + " and is reported, never deleted.");
                return;
            }

            if (plan.Collisions.Count > 0)
            {
                builder.AppendLine("  WOULD REFUSE - destination collision(s) above must be resolved by hand.");
                return;
            }

            builder.AppendLine("  WOULD REPAIR: " + plan.Actions.Count + " action(s), " +
                               plan.LeftBehind.Count + " file(s) left alone. Re-run the same item through " +
                               "QueueRepair(\"" + plan.Entry.ItemName + "\") to apply.");
        }
    }
}
#endif
