#if UNITY_EDITOR
// UmaWeaponRepair.cs
// Idempotent repair of the nine broken weapon items: consolidates a flat model/material/texture folder
// into the canonical <Weapons>/<Category>/<Item>/ layout, ensures a WeaponData exists and is wired,
// moves or renders the inventory icon, registers the item for saves, and verifies the result.
//
// REPORT AND REPAIR BOTH GO THROUGH THE SAME PLANNER. Report() prints the plan that the job applies, so a
// dry run cannot disagree with what the repair does. Report() is PURE: it creates no folder, moves no
// file and marks nothing dirty.
//
// REAL WORK ONLY EVER HAPPENS INSIDE EditorJobQueue - see QueueRepair's remarks.
//
// FOUR RULES THIS TOOL WILL NOT BREAK, each of which cost this project an asset once already:
//   1. AssetDatabase.MoveAsset ONLY. File.Move inside Assets/ reimports with a NEW GUID and silently
//      breaks every reference to the asset. The single exception is a moved asset's .meta SIDECAR, which
//      is not itself an asset - and even that lives in UmaWeaponRepair.Assets.cs with a destination guard.
//   2. NEVER DELETE ANYTHING. There is no delete path in this tool, and that is a feature. Debris and
//      duplicates are reported for a human to decide on.
//   3. THE NAME GUARD (UmaWeaponRepair.Sort.cs). A file only moves if its own name says it belongs to this
//      item, or it is a known shared texture name sitting in this item's OWN flat folder. A previous
//      migration renamed 50_Cal_Wrapper.asset - a DIFFERENT item that merely shared a folder - onto
//      Data/50_Cal.asset, where it collided with the real 50_Cal and was destroyed. Anything ambiguous is
//      left alone and reported.
//   4. REFUSE ON COLLISION. An occupied destination aborts the whole item, because overwriting is
//      indistinguishable from deleting.
//
// NOTHING UNDER Assets/UMA/ IS EVER TOUCHED. Weapons carry no UMA assets at all - they attach to a socket
// resolved through the humanoid Avatar - so UMAAssetIndexer.ForceSave() is deliberately NOT called here.
//
// PUBLIC ENTRY POINTS take and return only strings, because the MCP reflector cannot serialize an `out`
// parameter: Report, ReportAll, ReportDuplicates, ReportTuning, QueueRepair, QueueRepairAll.
//
// Files: UmaWeaponRepair.cs (entry points) | .Plan.cs (worklist + tuning table) | .Planner.cs (decisions)
//        .Sort.cs (name guard) | .Report.cs (dry-run text) | .Run.cs (the job) | .Assets.cs (move primitive)

using System;
using System.Text;
using UnityEditor;

namespace Zombera.Editor
{
    /// <summary>Consolidates and repairs the broken weapon items. Dry-run first, always.</summary>
    public static partial class UmaWeaponRepair
    {
        /// <summary>
        ///     Human-readable plan for one item. Written for someone deciding whether to run the repair:
        ///     what exists now, what will be created, what will be moved where, what will NOT be moved, and
        ///     anything that blocks the repair.
        /// </summary>
        public static string Report(string itemName)
        {
            var entry = FindEntry(itemName);
            if (entry == null)
                return "NOT ON WORKLIST: '" + itemName + "'. Known items: " + KnownItemNames();

            var plan = BuildPlan(entry);
            var builder = new StringBuilder();

            builder.AppendLine("=== UmaWeaponRepair DRY RUN - nothing will be written ===");
            builder.AppendLine("item         : " + entry.ItemName);
            builder.AppendLine("category     : " + entry.Category + " (WeaponCategory " + plan.CategoryValue + ")" +
                               (plan.CategoryValue < 0 ? "  <-- UNKNOWN CATEGORY" : string.Empty));
            builder.AppendLine("target root  : " + plan.TargetRoot);
            builder.AppendLine("flat folder  : " + plan.FlatFolder);

            AppendSourceSection(builder, plan);
            AppendDataSection(builder, plan);
            AppendActionsSection(builder, plan);
            var itemDefinitionRewrites = AppendItemDefinitionSection(builder, plan);
            AppendSharedMoveSection(builder, plan);
            AppendCollisionsSection(builder, plan);
            AppendLeftBehindSection(builder, plan);
            AppendDuplicatesSection(builder, plan);
            AppendOutcomeSection(builder, plan, itemDefinitionRewrites);

            return builder.ToString();
        }

        /// <summary>Dry run across the whole worklist. Pure - writes nothing.</summary>
        public static string ReportAll() => ReportAll(verbose: true);

        /// <summary>
        ///     The whole worklist, with the per-item detail switchable so all nine can be checked at a glance.
        ///     The parameter also exists for a mechanical reason: <c>reflection-method-call</c> passes an
        ///     explicit parameter list, so a zero-parameter method cannot be invoked through it.
        /// </summary>
        /// <param name="verbose">True for the full plan per item; false for a one-line-per-item summary.</param>
        public static string ReportAll(bool verbose)
        {
            var builder = new StringBuilder();
            builder.AppendLine("=== UmaWeaponRepair.ReportAll - " + Worklist.Length +
                               " item(s), DRY RUN, nothing will be written ===");
            builder.AppendLine();
            builder.AppendLine(TuningTableSelfCheck());
            builder.AppendLine();

            if (!verbose)
            {
                builder.AppendLine("item                     cat      acts create move stamp icon sort  coll  left  dup  outcome");
                for (var i = 0; i < Worklist.Length; i++)
                    builder.AppendLine(SummarisePlan(BuildPlan(Worklist[i])));

                return builder.ToString();
            }

            for (var i = 0; i < Worklist.Length; i++)
            {
                builder.AppendLine(Report(Worklist[i].ItemName));
                builder.AppendLine();
            }

            return builder.ToString();
        }

        /// <summary>One summary line for a plan, so the whole worklist can be scanned at once.</summary>
        private static string SummarisePlan(WeaponRepairPlan plan)
        {
            var outcome = plan.BlockerPresent
                ? "BLOCKED: " + plan.Blocked
                : plan.AlreadyRepaired ? "ALREADY REPAIRED"
                : plan.Collisions.Count > 0 ? "WOULD REFUSE"
                : "WOULD REPAIR";

            return plan.Entry.ItemName.PadRight(24) + " " +
                   plan.Category.PadRight(8) + " " +
                   plan.Actions.Count.ToString().PadLeft(4) + " " +
                   Count(plan, WeaponRepairActionKind.CreateWeaponData).ToString().PadLeft(6) + " " +
                   Count(plan, WeaponRepairActionKind.MoveWeaponData).ToString().PadLeft(4) + " " +
                   Count(plan, WeaponRepairActionKind.StampWeaponData).ToString().PadLeft(5) + " " +
                   Count(plan, WeaponRepairActionKind.MoveExistingIcon).ToString().PadLeft(4) + " " +
                   Count(plan, WeaponRepairActionKind.SortFile).ToString().PadLeft(4) + " " +
                   plan.Collisions.Count.ToString().PadLeft(5) + " " +
                   plan.LeftBehind.Count.ToString().PadLeft(5) + " " +
                   plan.Duplicates.Count.ToString().PadLeft(4) + "  " +
                   outcome;
        }

        private static int Count(WeaponRepairPlan plan, WeaponRepairActionKind kind)
        {
            var total = 0;
            for (var i = 0; i < plan.Actions.Count; i++)
            {
                if (plan.Actions[i].Kind == kind)
                    total++;
            }

            return total;
        }

        /// <summary>Prints the PLACEHOLDER tuning table applied to every WeaponData this tool creates.</summary>
        public static string ReportTuning() => TuningTableSelfCheck() + "\n" + TuningTableReport();

        /// <summary>
        ///     Every duplicate <c>ItemDefinition</c> found across the whole worklist, as one report. Read-only.
        ///     Separate from <see cref="ReportAll" /> because duplicate resolution is a human decision on its
        ///     own schedule - this is the sheet to work from, and nothing here touches a duplicate.
        /// </summary>
        public static string ReportDuplicates()
        {
            var builder = new StringBuilder();
            builder.AppendLine("=== UmaWeaponRepair.ReportDuplicates - READ ONLY, nothing is written ===");
            builder.AppendLine();

            var total = 0;
            for (var i = 0; i < Worklist.Length; i++)
            {
                var plan = BuildPlan(Worklist[i]);
                if (plan.Duplicates.Count == 0)
                    continue;

                builder.AppendLine("item " + Worklist[i].ItemName + " (" + Worklist[i].Category + ")");
                for (var d = 0; d < plan.Duplicates.Count; d++)
                {
                    builder.AppendLine("  " + plan.Duplicates[d].Path);
                    builder.AppendLine("      " + plan.Duplicates[d].Note);
                }

                builder.AppendLine();
                total += plan.Duplicates.Count;
            }

            builder.AppendLine(total == 0
                ? "No duplicates found."
                : total + " duplicate reference(s). None were, or will be, touched by this tool.");

            return builder.ToString();
        }

        /// <summary>
        ///     Queues the repair for one worklist item and returns IMMEDIATELY.
        ///     <para>
        ///     Everything slow - asset moves, icon rendering, the save registry - happens inside
        ///     <see cref="EditorJobQueue" /> on a later editor update, with no MCP request in flight. That is
        ///     not tidiness: an MCP call that outlives the client timeout is re-queued and re-executed about
        ///     ten times, and this job moves assets. A second job while one is queued is REFUSED by the queue,
        ///     never queued behind it.
        ///     </para>
        ///     <para>
        ///     The job is idempotent. Its first act per item is a guard: when the target root already holds
        ///     <c>Data/&lt;Item&gt;.asset</c>, <c>Data/&lt;Item&gt;_WeaponData.asset</c> and
        ///     <c>Icons/&lt;Item&gt;.png</c> it reports ALREADY REPAIRED and does nothing, so a client retry
        ///     after a domain reload is harmless.
        ///     </para>
        /// </summary>
        public static string QueueRepair(string itemName)
        {
            if (FindEntry(itemName) == null)
                return "refused: '" + itemName + "' is not on the repair worklist. Known: " + KnownItemNames();

            return EditorJobQueue.TryBegin(
                "uma-weapon-repair-" + itemName,
                () => RunRepairJob(itemName, onlyThisItem: true),
                out var error)
                ? "queued: uma-weapon-repair-" + itemName +
                  " (read artifacts/jobs/last-job.txt when it finishes)"
                : "refused: " + error;
        }

        /// <summary>Queues the repair for every worklist item, as one job, sequentially.</summary>
        public static string QueueRepairAll()
        {
            return EditorJobQueue.TryBegin(
                "uma-weapon-repair-all",
                () => RunRepairJob(null, onlyThisItem: false),
                out var error)
                ? "queued: uma-weapon-repair-all (" + Worklist.Length +
                  " item(s); read artifacts/jobs/last-job.txt when it finishes)"
                : "refused: " + error;
        }

        /// <summary>
        ///     Queues a re-RENDER of one item's icon and nothing else.
        ///     <para>
        ///     WHY THIS EXISTS: the repair job's guard keys on <c>Icons/&lt;Item&gt;.png</c> existing, so once
        ///     an icon is written - however badly framed - the item reports ALREADY REPAIRED forever. Without
        ///     an explicit re-render there is no way to fix an icon at all.
        ///     </para>
        ///     <para>
        ///     It renders, rewires <c>inventoryIcon</c>, and touches NOTHING else: no file is moved, no
        ///     <c>itemId</c>, category or balance is rewritten, and no registry entry is changed. It is safe
        ///     on an already-repaired item, and safe to re-run.
        ///     </para>
        /// </summary>
        public static string QueueReicons(string itemName)
        {
            if (FindEntry(itemName) == null)
                return "refused: '" + itemName + "' is not on the repair worklist. Known: " + KnownItemNames();

            return EditorJobQueue.TryBegin(
                "uma-weapon-reicons-" + itemName,
                () => RunReiconJob(itemName, onlyThisItem: true),
                out var error)
                ? "queued: uma-weapon-reicons-" + itemName +
                  " (read artifacts/jobs/last-job.txt when it finishes)"
                : "refused: " + error;
        }

        /// <summary>Queues a re-render of every worklist item's icon, as one job.</summary>
        public static string QueueReiconsAll()
        {
            return EditorJobQueue.TryBegin(
                "uma-weapon-reicons-all",
                () => RunReiconJob(null, onlyThisItem: false),
                out var error)
                ? "queued: uma-weapon-reicons-all (" + Worklist.Length +
                  " item(s); read artifacts/jobs/last-job.txt when it finishes)"
                : "refused: " + error;
        }

        private static string KnownItemNames()
        {
            var names = new string[Worklist.Length];
            for (var i = 0; i < Worklist.Length; i++)
                names[i] = Worklist[i].ItemName;

            return string.Join(", ", names);
        }

        private static WeaponRepairEntry FindEntry(string itemName)
        {
            if (string.IsNullOrWhiteSpace(itemName))
                return null;

            for (var i = 0; i < Worklist.Length; i++)
            {
                if (string.Equals(Worklist[i].ItemName, itemName.Trim(), StringComparison.OrdinalIgnoreCase))
                    return Worklist[i];
            }

            return null;
        }

        // ------------------------------------------------------------------ menu

        [MenuItem("Zombera/Content/Weapons/Repair — Dry Run All", priority = 1110)]
        private static void MenuReportAll() => global::UnityEngine.Debug.Log("[UmaWeaponRepair]\n" + ReportAll());

        [MenuItem("Zombera/Content/Weapons/Repair — Duplicates (Read Only)", priority = 1111)]
        private static void MenuReportDuplicates() =>
            global::UnityEngine.Debug.Log("[UmaWeaponRepair]\n" + ReportDuplicates());

        [MenuItem("Zombera/Content/Weapons/Repair — Queue All", priority = 1112)]
        private static void MenuQueueAll() =>
            global::UnityEngine.Debug.Log("[UmaWeaponRepair] " + QueueRepairAll());
    }
}
#endif
