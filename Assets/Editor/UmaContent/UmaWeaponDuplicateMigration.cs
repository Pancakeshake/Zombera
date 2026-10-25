#if UNITY_EDITOR
// UmaWeaponDuplicateMigration.cs
// One-off migration: de-duplicate the five weapons whose ItemDefinition exists three times.
//
// THE WORKLIST IS HARDCODED ON PURPOSE. This is a migration, not general tooling - and the evidence for it
// came from a specific measurement, not from a rule:
//
//   UmaItemAuditAll found 5 groups of 3, and in EVERY group the copy at
//   01_Game/05_Combat/Weapons/<Item>/<Item>.asset had three referrers INCLUDING ItemSaveRegistry and
//   World 1.unity, while the 02_Shared/ScriptableObjects/Items/** copies had one or two and NEVER
//   ItemSaveRegistry.
//
//   A general rule ("keep the 01_Game copy") would be right for these five and would silently do the wrong
//   thing the first time content is authored somewhere else. The survivor is named per item instead.
//
// ItemSaveRegistry and PlayerSpawner reference all three copies of everything because
// ItemsCatalogBuildTool.LoadAllItemDefinitions() SWEEPS rather than curates - so their counts prove nothing
// on their own. What discriminates is the scene reference and the registry, and both point the same way.

using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>De-duplicates the five weapons with three ItemDefinitions each.</summary>
    public static class UmaWeaponDuplicateMigration
    {
        private sealed class Entry
        {
            public string Item;
            public string Category;
            public string Canonical;

            /// <summary>False when the item's own data is contradictory and a human must choose the folder.</summary>
            public bool Consolidate;
            public string Note;
        }

        // The root is NOT restated here. UmaContentPipelineRegistry.WeaponsRoot is the canonical
        // folder-layout constant every other derived path uses, so this worklist cannot drift onto a
        // tree the consolidation and the pipeline stages do not read; it only needs the separator.
        private const string WeaponFolder = UmaContentPipelineRegistry.WeaponsRoot + "/";

        private static readonly Entry[] Worklist =
        {
            new()
            {
                Item = "Fire_Axe", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "Fire_Axe/Fire_Axe.asset"
            },
            new()
            {
                Item = "FryingPan", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "FryingPan/FryingPan.asset"
            },
            new()
            {
                Item = "Pool_cue", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "Pool_cue/Pool_cue.asset"
            },
            new()
            {
                Item = "SledgeHammer", Category = "Melee", Consolidate = true,
                Canonical = WeaponFolder + "SledgeHammer/SledgeHammer.asset"
            },

            // 50_Cal IS DE-DUPLICATED BUT NOT CONSOLIDATED, because its own data contradicts itself and
            // picking a folder would mean picking which half of it to believe:
            //   weaponCategory: 3 (Melee)   vs   animationProfileId: rifle,
            //   effectiveRange: 65, magazineSize: 30, recoilForce: 0.55, baseDamage: 24
            // Everything except weaponCategory is a rifle. This is a pre-existing content bug, and its
            // correct category is a content decision, not something a migration should infer.
            new()
            {
                Item = "50_Cal", Category = "Melee", Consolidate = false,
                Canonical = WeaponFolder + "50_Cal/50_Cal.asset",
                Note = "weaponCategory says Melee but animationProfileId says rifle"
            }
        };

        /// <summary>MCP/console entry point: queues the whole migration as ONE job.</summary>
        public static string QueueRun()
        {
            return EditorJobQueue.TryBegin("uma-weapon-dedupe-migration", Run, out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static EditorJobResult Run()
        {
            var report = new StringBuilder();
            report.AppendLine("weapon duplicate migration: " + Worklist.Length + " item(s)");
            report.AppendLine();

            var deduped = 0;
            var consolidated = 0;
            var deferred = new List<string>();
            var failures = new List<string>();

            for (var i = 0; i < Worklist.Length; i++)
            {
                var entry = Worklist[i];
                report.AppendLine("=== " + entry.Item + " ===");

                // ASK FIRST, AND ASK THE HELPER'S OWN QUESTION. A migration with no duplicate group left has
                // SUCCEEDED, and deciding that from how many assets claim one target path - the public form of
                // the query UmaItemDeduplication itself uses (UmaItemConsolidation.cs:368-374) - needs no
                // parsing of its verdict. An already-applied re-run therefore stays green with deduped=0;
                // making it red would leave the red meaning nothing.
                var collisions = UmaItemConsolidation.GetCollisions(entry.Item, entry.Category, out var categoryError);
                if (!string.IsNullOrEmpty(categoryError))
                {
                    // An empty list used to mean BOTH "no duplicate group" and "the category did not resolve
                    // to a folder this item uses", so a wrong category read as a completed no-op. A
                    // destructive migration must not report that as done: name the category and stop before
                    // touching the item.
                    report.AppendLine("FAILED: " + categoryError);
                    failures.Add(entry.Item + ": " + categoryError);
                    report.AppendLine();
                    continue;
                }

                if (collisions.Count == 0)
                {
                    report.AppendLine("already de-duplicated: no duplicate group left for this item.");
                    if (AssetDatabase.LoadAssetAtPath<Object>(entry.Canonical) == null)
                        report.AppendLine("  note: the worklist canonical does not resolve (" + entry.Canonical +
                                          ") - the survivor has moved, and there is nothing to delete here.");
                }
                else
                {
                    var dedupe = UmaItemDeduplication.RunNow(entry.Item, entry.Category, entry.Canonical);
                    report.AppendLine(dedupe.Details ?? dedupe.Error);
                    if (DeDuplicated(dedupe))
                        deduped++;
                    else if (!dedupe.Ok)
                        failures.Add(entry.Item + " (dedupe): " + dedupe.Error);
                }

                if (!entry.Consolidate)
                {
                    deferred.Add(entry.Item + " - " + entry.Note);
                    report.AppendLine("NOT CONSOLIDATED: " + entry.Note);
                    report.AppendLine();
                    continue;
                }

                var consolidate = UmaItemConsolidation.RunNow(entry.Item, entry.Category, apply: true);
                report.AppendLine(consolidate);
                if (ConsolidationFailed(consolidate))
                    failures.Add(entry.Item + " (consolidate): refused or failed, see the report above");
                else if (ConsolidatedSomething(consolidate))
                    consolidated++;

                report.AppendLine();
            }

            report.AppendLine("deduped=" + deduped + " consolidated=" + consolidated +
                              " deferred=" + deferred.Count + " failed=" + failures.Count);

            if (deferred.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("DEFERRED (needs a content decision, not a migration):");
                for (var i = 0; i < deferred.Count; i++)
                    report.AppendLine("  " + deferred[i]);
            }

            if (failures.Count > 0)
            {
                report.AppendLine();
                report.AppendLine("FAILED items (" + failures.Count + "):");
                for (var i = 0; i < failures.Count; i++)
                    report.AppendLine("  " + failures[i]);
            }

            // A destructive migration must not report Success when an item refused. The counters stay for the
            // human reading the report, but the JOB outcome is what gets alerted on, so it carries the failure.
            return failures.Count == 0
                ? EditorJobResult.Success(report.ToString())
                : EditorJobResult.Failure(
                    failures.Count + " failure(s): " + string.Join("; ", failures),
                    report.ToString());
        }

        /// <summary>
        ///     True only when the de-duplication actually removed an asset.
        ///     <c>UmaItemDeduplication</c> also returns <c>Success</c> for "Nothing to delete for this type"
        ///     (<c>UmaItemDeduplication.cs:127-131</c>), and counting that no-op as a de-duplication is what
        ///     made <c>deduped=</c> read clean on a run that changed nothing. Only the real delete path writes
        ///     the <c>deleted=</c> line (155) before returning Success, so that line is the discriminator.
        /// </summary>
        private static bool DeDuplicated(EditorJobResult result) =>
            result.Ok && result.Details != null && result.Details.Contains("deleted=");

        /// <summary>
        ///     The consolidation helper returns its REPORT, not a result, so a refusal is detected exactly the
        ///     way its own queued entry point detects one: <c>UmaItemConsolidation.cs:79</c>.
        /// </summary>
        private static bool ConsolidationFailed(string report) =>
            report.Contains("FAILED") || report.Contains("REFUSING");

        /// <summary>
        ///     True only when the consolidation actually MOVED something. The verdict is read off the
        ///     report's own summary line (<c>moved=N failed=N</c>, <c>UmaItemConsolidation.cs:634</c>)
        ///     with the same regex the helper's <c>OutcomeHeadline</c> already uses for it (93), anchored
        ///     to the start of a line: the summary is the whole line, so prose elsewhere cannot vote. A
        ///     re-run over an already-consolidated item prints <c>moved=0 failed=0</c>, and counting that
        ///     as a consolidation is the same lie as counting a no-op de-duplication.
        /// </summary>
        private static bool ConsolidatedSomething(string report)
        {
            var counts = System.Text.RegularExpressions.Regex.Match(report, @"(?m)^moved=(\d+) failed=(\d+)");
            return counts.Success && counts.Groups[1].Value != "0" && counts.Groups[2].Value == "0";
        }
    }
}
#endif
