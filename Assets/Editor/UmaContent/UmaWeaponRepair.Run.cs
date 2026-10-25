#if UNITY_EDITOR
// UmaWeaponRepair.Run.cs
// The job: loop the worklist, guard, apply the plan, log.
//
// Each item is planned ONCE per run, but every apply step still re-derives its own preconditions from the
// AssetDatabase rather than trusting that plan's snapshot, and every step is IDEMPOTENT. The first act per
// item is the guard - when the target root already holds Data/<Item>.asset, Data/<Item>_WeaponData.asset and
// Icons/<Item>.png the item is reported ALREADY REPAIRED and nothing is done - so a re-run after a partial
// failure, or a retry after a domain reload, is harmless. An item with no WeaponData is NOT "already
// repaired": it would equip a weapon that fires nothing.
//
// NOTHING IS EVER DELETED. If a step fails the item is left in whatever half-moved state it reached and
// reported; re-running is the recovery path, and the guard makes the already-completed parts no-ops.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        // ------------------------------------------------------------------ job entry

        private static EditorJobResult RunRepairJob(string itemName, bool onlyThisItem)
        {
            var startedUtc = DateTime.UtcNow;
            var builder = new StringBuilder();
            builder.AppendLine("=== UmaWeaponRepair " + (onlyThisItem ? "item=" + itemName : "ALL ITEMS") + " ===");
            builder.AppendLine("startedUtc=" + startedUtc.ToString("o", CultureInfo.InvariantCulture));
            builder.AppendLine(TuningTableSelfCheck());
            builder.AppendLine();

            var entries = onlyThisItem ? OneEntry(itemName) : new List<WeaponRepairEntry>(Worklist);
            var plans = BuildPlans(entries);
            var completed = 0;
            var failed = 0;

            SceneDirtiness.ClearAll();
            PrepareIconSceneIfNeeded(plans, builder);

            for (var i = 0; i < entries.Count; i++)
            {
                try
                {
                    if (ApplyOneItem(plans[i], builder))
                        completed++;
                    else
                        failed++;
                }
                catch (Exception exception)
                {
                    // EditorJobQueue's own catch keeps only the message and drops the stack, so capture it
                    // here where it still names the item.
                    failed++;
                    builder.AppendLine();
                    builder.AppendLine("EXCEPTION on '" + entries[i].ItemName + "': " + exception);
                }
            }

            // The icon rig marks the active scene dirty. Clearing the flag in memory is what keeps a later
            // Test Runner run from offering to save World_Gen.unity - a 1.7 GB scene that must never be
            // written. Nothing is saved and nothing is unloaded.
            SceneDirtiness.ClearAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            builder.AppendLine();
            builder.AppendLine("--- summary ---");
            builder.AppendLine("completed=" + completed + " failed=" + failed + " of " + entries.Count);
            builder.AppendLine("elapsedMs=" + (long)(DateTime.UtcNow - startedUtc).TotalMilliseconds);
            AppendSceneNote(builder);

            var report = builder.ToString();
            WriteRepairLog(entries.Count, completed, failed, report);

            return failed == 0
                ? EditorJobResult.Success(report)
                : EditorJobResult.Failure(failed + " of " + entries.Count + " item(s) did not complete.", report);
        }

        private static List<WeaponRepairEntry> OneEntry(string itemName)
        {
            var entry = FindEntry(itemName);
            return entry == null ? new List<WeaponRepairEntry>() : new List<WeaponRepairEntry> { entry };
        }

        /// <summary>
        ///     Plans every entry ONCE for this run, so the icon pre-pass and the apply loop share one plan instead of
        ///     building it twice. A plan is not cheap: it walks the item's flat folder twice (AddSortActions and
        ///     CollectLeftBehind), so every duplicate plan pays that enumeration again.
        ///     <para>
        ///     SAFE TO CARRY ACROSS THE LOOP because a plan reads only its OWN item's state: TargetRoot and FlatFolder
        ///     are keyed on the item's unique name, and the only whole-project query - ItemDefinitions that share a
        ///     prefab - feeds the REPORTED Duplicates, never an action. Applying an earlier item therefore cannot
        ///     change a later item's plan.
        /// </para>
        /// </summary>
        private static List<WeaponRepairPlan> BuildPlans(List<WeaponRepairEntry> entries)
        {
            var plans = new List<WeaponRepairPlan>(entries.Count);
            for (var i = 0; i < entries.Count; i++) plans.Add(BuildPlan(entries[i]));
            return plans;
        }

        /// <summary>
        ///     Switches to the dedicated icon scene, but ONLY when some item on this run actually needs an icon
        ///     RENDERED. An item that merely moves an existing sprite into Icons/ (50_Cal) must not trigger a
        ///     scene switch - there is no reason to disturb the editor's open scene for a file move.
        /// </summary>
        private static void PrepareIconSceneIfNeeded(List<WeaponRepairPlan> plans, StringBuilder builder)
        {
            if (!AnyItemNeedsRenderedIcon(plans))
                return;

            PrepareIconScene(plans, builder);
        }

        private static bool AnyItemNeedsRenderedIcon(List<WeaponRepairPlan> plans)
        {
            for (var i = 0; i < plans.Count; i++)
            {
                if (NeedsRenderedIcon(plans[i]))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     States plainly, in the run output, that the editor's open scene was switched. A job that changes
        ///     what the user is looking at must say so rather than leave it to be discovered.
        /// </summary>
        private static void AppendSceneNote(StringBuilder builder)
        {
            if (string.IsNullOrEmpty(_iconSceneActiveBefore))
                return;

            builder.AppendLine("NOTE the editor's open scene was CHANGED from '" + _iconSceneActiveBefore +
                               "' to '" + InventoryIconRenderPipelineTool.IconRenderSceneAssetPath +
                               "' so icons rendered against the correct backdrop. Nothing was saved; re-open " +
                               "your scene from the Project window.");
        }

        /// <summary>
        ///     Re-renders icons only. Nothing is moved and no id, category, balance or registry entry is
        ///     touched - the entire body is "render, rewire inventoryIcon, verify". The target item must
        ///     already be repaired; an item that is not gets a clear refusal rather than a half-repair, because
        ///     this entry point deliberately carries none of the consolidation actions.
        /// </summary>
        private static EditorJobResult RunReiconJob(string itemName, bool onlyThisItem)
        {
            var startedUtc = DateTime.UtcNow;
            var builder = new StringBuilder();
            builder.AppendLine("=== UmaWeaponRepair REICON " + (onlyThisItem ? "item=" + itemName : "ALL ITEMS") +
                               " (icons only: nothing moved, no ids rewritten) ===");
            builder.AppendLine("startedUtc=" + startedUtc.ToString("o", CultureInfo.InvariantCulture));
            builder.AppendLine();

            var entries = onlyThisItem ? OneEntry(itemName) : new List<WeaponRepairEntry>(Worklist);
            var plans = BuildPlans(entries);
            var completed = 0;
            var failed = 0;

            SceneDirtiness.ClearAll();
            PrepareIconSceneIfNeeded(plans, builder);

            for (var i = 0; i < entries.Count; i++)
            {
                try
                {
                    if (ReiconOneItem(plans[i], builder))
                        completed++;
                    else
                        failed++;
                }
                catch (Exception exception)
                {
                    failed++;
                    builder.AppendLine();
                    builder.AppendLine("EXCEPTION on '" + entries[i].ItemName + "': " +
                                       DescribeException(exception));
                }
            }

            SceneDirtiness.ClearAll();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            builder.AppendLine();
            builder.AppendLine("--- summary ---");
            builder.AppendLine("reiconed=" + completed + " failed=" + failed + " of " + entries.Count);
            builder.AppendLine("elapsedMs=" + (long)(DateTime.UtcNow - startedUtc).TotalMilliseconds);
            AppendSceneNote(builder);

            var report = builder.ToString();
            WriteRepairLog(entries.Count, completed, failed, report);

            return failed == 0
                ? EditorJobResult.Success(report)
                : EditorJobResult.Failure(failed + " of " + entries.Count + " icon(s) did not re-render.", report);
        }

        private static bool ReiconOneItem(WeaponRepairPlan plan, StringBuilder builder)
        {
            builder.AppendLine();
            builder.AppendLine("ITEM " + plan.Entry.ItemName);

            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.TargetItemDefinitionPath);
            if (item == null)
            {
                builder.AppendLine("  REFUSED: no ItemDefinition at " + plan.TargetItemDefinitionPath +
                                   ". This entry point renders icons ONLY; run QueueRepair(\"" +
                                   plan.Entry.ItemName + "\") first to consolidate the item.");
                return false;
            }

            // The ONE deliberate overwrite in this tool: the rig writes over the very PNG this tool generated
            // at this path. That overwrite is the whole point - the repair guard keys on that file existing,
            // so without it a badly framed icon could never be corrected.
            var rendered = CaptureIconForced(plan, item, builder);
            VerifyItem(plan, builder);
            return rendered;
        }

        private static void WriteRepairLog(int requested, int completed, int failed, string report)
        {
            try
            {
                var path = UmaFolderUtility.ToAbsolute(ReportRelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                var header = "--- " + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) +
                             "  requested=" + requested + " completed=" + completed + " failed=" + failed +
                             " ---" + "\n";

                File.AppendAllText(path, header + report + "\n", new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                global::UnityEngine.Debug.LogWarning("[UmaWeaponRepair] could not append the repair log: " +
                                                     exception.Message);
            }
        }

        // ------------------------------------------------------------------ one item

        /// <summary>Applies the plan for one item. Returns false when the item did not complete.</summary>
        private static bool ApplyOneItem(WeaponRepairPlan plan, StringBuilder builder)
        {
            builder.AppendLine();
            builder.AppendLine("----------------------------------------------------------------");
            builder.AppendLine("ITEM " + plan.Entry.ItemName + "  (category " + plan.Entry.Category + ")");

            return ApplyPlan(plan, builder);
        }

        private static bool ApplyPlan(WeaponRepairPlan plan, StringBuilder builder)
        {
            if (plan.BlockerPresent)
            {
                builder.AppendLine("  BLOCKED: " + plan.Blocked);
                return false;
            }

            if (plan.Collisions.Count > 0)
            {
                AppendCollisionFailure(builder, plan);
                return false;
            }

            if (plan.AlreadyRepaired && plan.RepairedByTargetRoot)
            {
                builder.AppendLine("  ALREADY REPAIRED: " + plan.TargetItemDefinitionPath + ", " +
                                   plan.TargetWeaponDataPath + " and " + plan.TargetIconPath +
                                   " all exist; nothing done.");
                return true;
            }

            // AlreadyRepaired requires the icon, so the state this method's message advertises - consolidated
            // but icon missing - is NOT already repaired and used to fall through to ApplyFullRepair, leaving
            // the recovery branch unreachable. Route that state here explicitly.
            return NeedsIconOnlyRecovery(plan)
                ? FinishPartiallyRepairedItem(plan, builder)
                : ApplyFullRepair(plan, builder);
        }

        /// <summary>
        ///     True when the consolidation half is on disk and ONLY the icon is missing - the one state
        ///     <see cref="FinishPartiallyRepairedItem" /> can recover from. The ItemDefinition must load at the
        ///     target, the WeaponData must be there, nothing else may still be planned (a pending icon MOVE
        ///     must not be skipped in favour of a render), and the icon must be absent.
        /// </summary>
        private static bool NeedsIconOnlyRecovery(WeaponRepairPlan plan) =>
            plan.Actions.Count == 0 &&
            AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.TargetItemDefinitionPath) != null &&
            WeaponRepairAssets.Exists(plan.TargetWeaponDataPath) &&
            !WeaponRepairAssets.Exists(plan.TargetIconPath);

        private static void AppendCollisionFailure(StringBuilder builder, WeaponRepairPlan plan)
        {
            builder.AppendLine("  REFUSING: " + plan.Collisions.Count + " destination(s) already exist. " +
                               "Nothing was moved or overwritten for this item.");
            for (var i = 0; i < plan.Collisions.Count; i++)
                builder.AppendLine("    " + plan.Collisions[i]);
        }

        /// <summary>
        ///     The <c>Data/&lt;Item&gt;.asset</c> is already in place, so the consolidation half is done and
        ///     is not repeated. Only the missing icon is captured - a previous run that consolidated
        ///     successfully but failed at the icon must not need a manual reset to finish.
        /// </summary>
        private static bool FinishPartiallyRepairedItem(WeaponRepairPlan plan, StringBuilder builder)
        {
            builder.AppendLine("  PARTIAL: " + plan.TargetItemDefinitionPath + " exists but " +
                               plan.TargetIconPath + " does not; capturing the icon only.");

            var source = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.TargetItemDefinitionPath);
            if (source == null)
            {
                builder.AppendLine("  FAILED: the target ItemDefinition exists but does not load as an " +
                                   "ItemDefinition.");
                return false;
            }

            var icon = CaptureIcon(plan, source, builder);
            RegisterItem(source, builder);
            VerifyItem(plan, builder);
            return icon;
        }

        private static bool ApplyFullRepair(WeaponRepairPlan plan, StringBuilder builder)
        {
            var source = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.ResolvedItemDefinitionPath);
            if (source == null)
            {
                builder.AppendLine("  FAILED: no ItemDefinition loads at '" +
                                   (plan.ResolvedItemDefinitionPath ?? "(unresolved)") + "'.");
                return false;
            }

            builder.AppendLine("  source ItemDefinition: " + plan.ResolvedItemDefinitionPath + "  itemId=" +
                               plan.ResolvedItemId);
            builder.AppendLine("  applying " + plan.Actions.Count + " action(s), priority order:");

            var actions = SortedForApply(plan.Actions);
            for (var i = 0; i < actions.Count; i++)
            {
                if (!ApplySingleAction(plan, actions[i], builder))
                    return false;
            }

            builder.AppendLine("  actions applied: " + actions.Count);

            // The ItemDefinition may have MOVED, so it is re-loaded from its new location before anything is
            // written to it. The old reference is not merely stale - it is the wrong asset path.
            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(plan.TargetItemDefinitionPath);
            if (item == null)
            {
                builder.AppendLine("  FAILED: the ItemDefinition did not arrive at " +
                                   plan.TargetItemDefinitionPath + ".");
                return false;
            }

            StampItemDefinition(item, plan, source, builder);
            var icon = CaptureIcon(plan, item, builder);
            RegisterItem(item, builder);
            AssetDatabase.SaveAssets();
            VerifyItem(plan, builder);
            return icon;
        }

        /// <summary>Data actions first, then the icon, then the file sort. Deterministic.</summary>
        private static List<WeaponRepairAction> SortedForApply(List<WeaponRepairAction> actions)
        {
            var copy = new List<WeaponRepairAction>(actions);
            copy.Sort(CompareActions);
            return copy;
        }

        private static int CompareActions(WeaponRepairAction left, WeaponRepairAction right)
        {
            var byKind = ((int)left.Kind).CompareTo((int)right.Kind);
            if (byKind != 0)
                return byKind;

            var leftDestination = left.Destination ?? string.Empty;
            var rightDestination = right.Destination ?? string.Empty;
            return string.Compare(leftDestination, rightDestination, StringComparison.OrdinalIgnoreCase);
        }

        private static bool ApplySingleAction(
            WeaponRepairPlan plan,
            WeaponRepairAction action,
            StringBuilder builder)
        {
            switch (action.Kind)
            {
                case WeaponRepairActionKind.MoveItemDefinition:
                    return ApplyItemDefinitionAction(plan, action, builder);

                case WeaponRepairActionKind.MoveWeaponData:
                    return TryMoveAsset(action, "weaponData", builder);

                case WeaponRepairActionKind.CreateWeaponData:
                    return ApplyCreateWeaponData(plan, builder);

                case WeaponRepairActionKind.StampWeaponData:
                    return ApplyStampWeaponData(plan, action, builder);

                case WeaponRepairActionKind.MoveExistingIcon:
                    return TryMoveAsset(action, "icon(moved)", builder);

                case WeaponRepairActionKind.SortFile:
                    return TryMoveAsset(action, "sorted", builder);

                default:
                    builder.AppendLine("  FAILED: unknown action kind " + action.Kind + ".");
                    return false;
            }
        }

        private static bool ApplyItemDefinitionAction(
            WeaponRepairPlan plan,
            WeaponRepairAction action,
            StringBuilder builder)
        {
            if (!TryMoveAsset(action, "itemDefinition", builder))
                return false;

            var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(action.Destination);
            if (item != null)
                return true;

            builder.AppendLine("  FAILED: the ItemDefinition did not load at " + action.Destination + ".");
            return false;
        }

        // ------------------------------------------------------------------ moves

        /// <summary>
        ///     Delegates to the one guarded move primitive. It refuses an occupied destination and verifies
        ///     the GUID survived; see <see cref="WeaponRepairAssets.TryMove" />.
        /// </summary>
        private static bool TryMoveAsset(WeaponRepairAction action, string label, StringBuilder builder) =>
            WeaponRepairAssets.TryMove(action.Source, action.Destination, label, builder);
    }
}
#endif
