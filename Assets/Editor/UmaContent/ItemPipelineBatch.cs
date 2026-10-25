#if UNITY_EDITOR
// ItemPipelineBatch.cs
// The Item Pipeline: one inbox of models in, many finished items out.
//
// WHAT IT ADDS OVER THE SINGLE-ITEM RUNNER: nothing in the way of stages - it runs exactly the same stage
// closure through exactly the same registry. What it adds is BATCHING: it runs many items inside ONE job
// and keeps going after a failure, so one bad garment cannot hide the nine good ones behind it.
//
// THE CATEGORY COMES FROM A PRESET, NOT FROM A FOLDER NAME. Each candidate carries an UmaPipelinePreset
// chosen in the window, and the job receives the candidates themselves rather than re-scanning - a re-scan
// inside the job would find the same files but lose the operator's choices.
//
// WHY ONE JOB AND NOT N: EditorJobQueue.TryBegin REFUSES a second job rather than queueing it behind the
// first. Looping QueueClothing/QueueWeapon per item would therefore run the first item and silently refuse
// every other one.
//
// Reports to artifacts/item-pipeline/last-run.txt, plus a machine-readable per-stage summary the window
// reads to show a duration and a failure count per step.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UnityEditor;

namespace Zombera.Editor
{
    /// <summary>The batch front door: run every preset-assigned item in an inbox inside one editor job.</summary>
    public static class ItemPipelineBatch
    {
        /// <summary>Job name, shared with the window so the UI can tell its own job from another tool's.</summary>
        public const string JobName = "item-pipeline-batch";

        public const string ReportRelativePath = "artifacts/item-pipeline/last-run.txt";

        /// <summary>
        ///     Per-stage totals from the last live run, one line per stage: <c>stage|ms|ok|failed|firstError</c>.
        ///     Written to disk rather than held in memory because a live run causes a domain reload, so any
        ///     static would be gone by the time the window repaints.
        /// </summary>
        public const string StageSummaryRelativePath = "artifacts/item-pipeline/stages.txt";

        private const char SummarySeparator = '|';

        /// <summary>One stage's aggregate across every item in the last batch run.</summary>
        public sealed class StageStep
        {
            public UmaContentStageId Stage;
            public long Milliseconds;
            public int Ok;
            public int Failed;
            public string FirstError;
        }

        /// <summary>
        ///     MCP/console entry point. Applies ONE preset to every model found in the inbox and queues a
        ///     single job. Explicit by construction: the preset names the category, so nothing is inferred
        ///     from the folder layout and the call cannot build a SlotDataAsset for a rifle.
        /// </summary>
        public static string QueueBatchForPreset(
            string inboxRoot,
            string presetName,
            string sourceRace = "HumanMale",
            string targetStage = "Verify",
            bool dryRun = false)
        {
            // Validate the run options FIRST, so a typo in the stage or race is reported before anything
            // else is looked up and the message names the thing the caller actually got wrong.
            if (!TryResolveRunOptions(sourceRace, targetStage, out _, out var optionError))
                return optionError;

            UmaPipelinePreset preset = null;
            var presets = UmaPipelinePresetLibrary.LoadAll();
            for (var i = 0; i < presets.Count; i++)
            {
                if (string.Equals(presets[i].name, presetName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(presets[i].DisplayName, presetName, StringComparison.OrdinalIgnoreCase))
                {
                    preset = presets[i];
                    break;
                }
            }

            if (preset == null)
            {
                return "refused: no preset named '" + presetName + "'. Known: " +
                       (presets.Count == 0
                           ? "(none - create them with the window's Create Default Presets button)"
                           : string.Join(", ", DescribePresetNames(presets)));
            }

            if (!preset.IsValid(out var presetError))
                return "refused: preset '" + presetName + "' is invalid: " + presetError;

            var candidates = ItemPipelineDiscovery.Scan(inboxRoot, out var discoveryReport);
            if (candidates.Count == 0)
            {
                // The scan report is the only place a missing or empty inbox is explained. For a non-empty
                // inbox the per-candidate refusals are already reported by RunBatch's items section.
                return "refused: " + discoveryReport.Trim();
            }

            for (var i = 0; i < candidates.Count; i++)
                candidates[i].AttachPreset(preset);

            return QueueCandidates(inboxRoot, candidates, sourceRace, targetStage, dryRun);
        }

        /// <summary>
        ///     The window's entry point, and the MCP/console one for a run that needs per-item colour variants.
        ///     The candidates already carry their own presets and variants, so this does not re-scan and does
        ///     not re-assign anything.
        /// </summary>
        public static string QueueCandidates(
            string inboxRoot,
            List<ItemPipelineCandidate> candidates,
            string sourceRace,
            string targetStage,
            bool dryRun)
        {
            if (!TryResolveRunOptions(sourceRace, targetStage, out var target, out var optionError))
                return optionError;

            var runnable = CountRunnable(candidates);
            if (runnable == 0)
            {
                var builder = new StringBuilder(
                    "refused: no runnable items - every model needs a valid preset.");
                for (var i = 0; i < candidates.Count; i++)
                    builder.Append("\n  ").Append(candidates[i].Describe());
                return builder.ToString();
            }

            var captured = new List<ItemPipelineCandidate>(candidates);
            return EditorJobQueue.TryBegin(
                JobName,
                () => RunBatch(inboxRoot, captured, sourceRace, target, dryRun),
                out var error)
                ? "queued: " + runnable + " item(s) using per-item presets in "
                  + (dryRun ? "dry-run" : "live") + " mode"
                : "refused: " + error;
        }

        private static bool TryResolveRunOptions(
            string sourceRace,
            string targetStage,
            out UmaContentStageId target,
            out string error)
        {
            error = null;

            if (!Enum.TryParse(targetStage, ignoreCase: true, out target))
            {
                error = "refused: unknown target stage '" + targetStage + "'. Known: " +
                        string.Join(", ", Enum.GetNames(typeof(UmaContentStageId)));
                return false;
            }

            if (Array.IndexOf(UmaContentPipelineRegistry.PlayableRaces, sourceRace) < 0)
            {
                error = "refused: unknown sourceRace '" + sourceRace + "'. Known: " +
                        string.Join(", ", UmaContentPipelineRegistry.PlayableRaces);
                return false;
            }

            return true;
        }

        private static List<string> DescribePresetNames(List<UmaPipelinePreset> presets)
        {
            var names = new List<string>(presets.Count);
            for (var i = 0; i < presets.Count; i++)
                names.Add(presets[i].name);
            return names;
        }

        /// <summary>Reads the last batch report. Returns an explanatory line rather than null when absent.</summary>
        public static string LastReport() => ReadTextFile(ReportRelativePath,
            "(no run yet - " + ReportRelativePath + " does not exist)");

        /// <summary>
        ///     Per-stage totals from the last live run, in registry order. Empty when no live run has happened
        ///     since the summary was last written - a dry run writes nothing, because nothing executed.
        /// </summary>
        public static List<StageStep> ReadStageSummary()
        {
            var steps = new List<StageStep>();
            var text = ReadTextFile(StageSummaryRelativePath, string.Empty);
            if (string.IsNullOrEmpty(text))
                return steps;

            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0)
                    continue;

                var parts = line.Split(SummarySeparator);
                if (parts.Length < 4)
                    continue;

                if (!Enum.TryParse(parts[0], out UmaContentStageId stage))
                    continue;

                long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms);
                int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ok);
                int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var failed);

                steps.Add(new StageStep
                {
                    Stage = stage,
                    Milliseconds = ms,
                    Ok = ok,
                    Failed = failed,
                    FirstError = parts.Length > 4 ? parts[4] : string.Empty
                });
            }

            return steps;
        }

        private static string ReadTextFile(string projectRelativePath, string missing)
        {
            try
            {
                var path = UmaFolderUtility.ToAbsolute(projectRelativePath);
                return File.Exists(path) ? File.ReadAllText(path) : missing;
            }
            catch (Exception exception)
            {
                return "(could not read " + projectRelativePath + ": " + exception.Message + ")";
            }
        }

        private static EditorJobResult RunBatch(
            string inboxRoot,
            List<ItemPipelineCandidate> candidates,
            string sourceRace,
            UmaContentStageId target,
            bool dryRun)
        {
            var report = new StringBuilder();
            report.AppendLine("=== Item Pipeline ===");

            // REFUSE IN PLAY MODE, WITH A REASON.
            //
            // The pipeline builds SlotDataAssets, and UMA's builder saves a temporary skinned prefab on the
            // way (`PrefabUtility.SaveAsPrefabAsset`). In play mode that fails, and the failure surfaces as
            // `CreateSlotData returned null` - which names neither play mode nor the asset operation, and
            // reads like a broken model. Measured: the same run succeeds untouched once play mode is exited.
            if (UnityEditor.EditorApplication.isPlayingOrWillChangePlaymode)
            {
                report.AppendLine("REFUSED: the editor is in play mode.");
                report.AppendLine();
                report.AppendLine("The pipeline writes SlotDataAssets, and UMA's slot builder saves a temporary");
                report.AppendLine("skinned prefab while doing it. Play mode blocks that, and UMA reports it as");
                report.AppendLine("'CreateSlotData returned null' - which looks like a broken model and is not.");
                report.AppendLine("Exit play mode and run again; nothing has been changed.");

                UmaContentPipelineRunner.WriteReport(ReportRelativePath, report.ToString());
                return EditorJobResult.Failure("refused: the editor is in play mode.", report.ToString());
            }

            report.AppendLine("inbox=" + ItemPipelineDiscovery.ResolveRoot(inboxRoot));
            report.AppendLine("sourceRace=" + sourceRace);
            report.AppendLine("target=" + target);
            report.AppendLine("routing=per-item preset (the inbox folder name is not read as a category)");
            report.AppendLine("mode=" + (dryRun
                ? "dry-run (plan only - no stage executes, nothing under Assets/ is written)"
                : "live"));
            report.AppendLine();
            report.AppendLine("--- items ---");
            for (var i = 0; i < candidates.Count; i++)
                report.AppendLine("  " + candidates[i].Describe());

            // The registry is validated ONCE for the batch. RunOneItem validates again per item, which is
            // deliberate - it is the single-item path's guarantee and must not depend on a caller - but a
            // broken mapping should stop the whole batch here rather than be rediscovered per item.
            if (!UmaContentPipelineRegistry.Validate(out var mappingReport))
            {
                report.AppendLine();
                report.AppendLine("WARDROBE MAPPING INVALID - refusing to run any item:");
                report.AppendLine(mappingReport);
                UmaContentPipelineRunner.WriteReport(ReportRelativePath, report.ToString());
                return EditorJobResult.Failure("wardrobe slot mapping is invalid.", report.ToString());
            }

            var tally = new BatchTally();
            var plan = new StringBuilder();
            var itemReports = new StringBuilder();
            var steps = new Dictionary<UmaContentStageId, StageStep>();

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!candidate.IsRunnable)
                {
                    tally.Refused++;
                    continue;
                }

                if (dryRun)
                {
                    // One item's plan must not take the plan - or the report - down with it.
                    try
                    {
                        AppendPlannedItem(candidate, target, plan, tally);
                    }
                    catch (Exception exception)
                    {
                        tally.Failed++;
                        plan.AppendLine("FAILED  " + candidate.Category + "/" + candidate.ItemName +
                                        "  -- unhandled " + exception.GetType().Name + ": " +
                                        exception.Message);
                    }

                    continue;
                }

                // ONE ITEM'S THROW MUST NOT END THE BATCH OR LOSE THE REPORT.
                //
                // RunOneItem guards each stage, but the work around it - the variant build, the stale sweep,
                // this item's report block - is unguarded, and the report is written after this loop.
                // EditorJobQueue's catch only turns an escaping throw into a job error, so an unguarded throw
                // discarded every item already run. The item is counted at the end of the block, once, so a
                // throw cannot count it twice.
                ItemRunResult result = null;
                try
                {
                    result = UmaContentPipelineRunner.RunOneItem(
                        candidate.Kind, candidate.ModelPath, candidate.Category,
                        candidate.ItemName, sourceRace, target);

                    Accumulate(result, steps);

                    if (result.Ok)
                        BuildVariants(candidate, result, sourceRace, itemReports, tally);

                    // SWEEP STALE OUTPUT - AFTER the build, never before it.
                    //
                    // Running it first meant deleting every asset so the run could rebuild from scratch, which
                    // changes their GUIDs and breaks every reference to them. MEASURED: Data/T-shirt.asset came
                    // back with an empty itemId, a null recipe and default field values, so equipping silently did
                    // nothing. Overwriting in place is correct; only assets the current inputs no longer want may
                    // be deleted, which is what this does now.
                    var stale = UmaItemPrune.RemoveStale(
                        result.ItemFolder, candidate.ItemName, VariantNamesOf(candidate));

                    itemReports.AppendLine();
                    itemReports.AppendLine("--- " + candidate.Category + "/" + candidate.ItemName + " : " +
                                           (result.Ok ? "OK" : "FAILED") + " ---");
                    itemReports.AppendLine("preset=" + (candidate.Preset != null
                        ? candidate.Preset.DisplayName
                        : "(none)"));
                    itemReports.AppendLine("model=" + candidate.ModelPath);
                    itemReports.AppendLine(result.Ok ? result.Summary : "error=" + result.Error);
                    itemReports.AppendLine(result.Report);

                    if (stale.DeletedCount > 0)
                    {
                        itemReports.AppendLine("swept " + stale.DeletedCount + " stale asset(s):");
                        for (var p = 0; p < stale.Deleted.Count; p++)
                            itemReports.AppendLine("  " + stale.Deleted[p]);
                    }

                    if (result.Ok)
                        tally.Ok++;
                    else
                        tally.Failed++;
                }
                catch (Exception exception)
                {
                    tally.Failed++;
                    itemReports.AppendLine();
                    itemReports.AppendLine("--- " + candidate.Category + "/" + candidate.ItemName +
                                           " : FAILED (unhandled exception) ---");
                    itemReports.AppendLine("preset=" + (candidate.Preset != null
                        ? candidate.Preset.DisplayName
                        : "(none)"));
                    itemReports.AppendLine("model=" + candidate.ModelPath);
                    if (result != null)
                    {
                        itemReports.AppendLine(result.Ok ? result.Summary : "error=" + result.Error);
                        itemReports.AppendLine(result.Report);
                    }

                    itemReports.AppendLine("error=unhandled " + exception);
                }
            }

            tally.Total = candidates.Count;

            report.AppendLine();
            report.AppendLine("--- plan ---");
            report.Append(dryRun ? plan.ToString() : "(live run - see the per-item results below)");

            report.AppendLine();
            report.AppendLine("--- stages ---");
            report.Append(dryRun
                ? "(dry run: no stage executed, so there are no timings)"
                : DescribeSteps(steps));

            report.AppendLine();
            report.AppendLine("--- results ---");
            report.Append(dryRun ? "(dry run: no stage executed)" : itemReports.ToString());

            report.AppendLine();
            report.AppendLine("--- stage order ---");
            report.AppendLine(UmaContentPipelineRegistry.DescribePipeline());

            report.AppendLine();
            report.AppendLine("--- summary ---");
            report.AppendLine(tally.Describe());

            UmaContentPipelineRunner.WriteReport(ReportRelativePath, report.ToString());

            // A dry run writes no summary, so the window keeps showing the last REAL run's timings rather
            // than replacing them with zeros that would read as "instant".
            if (!dryRun)
                UmaContentPipelineRunner.WriteReport(StageSummaryRelativePath, SerialiseSteps(steps));

            return tally.ToJobResult(report);
        }

        /// <summary>The variant names a run was given, for the stale sweep to keep.</summary>
        private static List<string> VariantNamesOf(ItemPipelineCandidate candidate)
        {
            var names = new List<string>();
            var variants = candidate.Variants;
            if (variants == null) return names;

            for (var i = 0; i < variants.Count; i++)
                if (variants[i] != null && !string.IsNullOrEmpty(variants[i].Name))
                    names.Add(variants[i].Name);

            return names;
        }

        /// <summary>
        ///     Builds the colour variants declared for an item, which becomes their SHAPE.
        ///     <para>
        ///     This runs AFTER the item's own run because a variant consumes what that run produced: the same
        ///     <c>SlotDataAsset</c>, the same overlay. Nothing is duplicated - see
        ///     <see cref="UmaVariantFactory" /> for the costs.
        ///     </para>
        ///     <para>
        ///     A variant that fails does NOT fail the item: the shape is still good and usable, and reporting
        ///     it per variant is more useful than collapsing the whole item.
        ///     </para>
        /// </summary>
        private static void BuildVariants(
            ItemPipelineCandidate candidate,
            ItemRunResult result,
            string sourceRace,
            StringBuilder itemReports,
            BatchTally tally)
        {
            var variants = candidate.Variants;
            if (variants == null || variants.Count == 0)
                return;

            var umaFolder = result.ItemFolder + "/" +
                            UmaContentPipelineRegistry.UmaSubfolderName(candidate.ItemName);
            var slot = FindSharedSlot(umaFolder);
            if (slot == null)
            {
                itemReports.AppendLine("variants: FAILED - no single SlotDataAsset in " + umaFolder +
                                       " to share");
                tally.VariantsFailed += variants.Count;
                return;
            }

            itemReports.AppendLine("variants: " + variants.Count + " declared, sharing " +
                                   AssetDatabase.GetAssetPath(slot));

            for (var i = 0; i < variants.Count; i++)
            {
                var variant = variants[i];
                var created = UmaVariantFactory.Create(
                    result.ItemFolder, candidate.ItemName, variant.Name, variant.Colour,
                    sourceRace, candidate.Category, slot);

                if (!created.Ok)
                {
                    itemReports.AppendLine("  '" + variant.Name + "' FAILED: " + created.Error);
                    tally.VariantsFailed++;
                    continue;
                }

                tally.Variants++;
                itemReports.AppendLine("  '" + variant.Name + "' (" + variant + ") -> " + created.ItemPath);
                for (var n = 0; n < created.Notes.Count; n++)
                    itemReports.AppendLine("      " + created.Notes[n]);
            }
        }

        /// <summary>
        ///     The one <see cref="SlotDataAsset" /> in an item's UMA folder. Found by folder rather than by
        ///     reconstructing <c>UMASlotProcessingUtil.CreateSlotData</c>'s filename, which this batch used to
        ///     duplicate: a naming change there would have degraded every variant to "no slot to share" with
        ///     no error. Null when the folder holds none or more than one, so the caller reports the folder
        ///     instead of guessing.
        /// </summary>
        private static SlotDataAsset FindSharedSlot(string umaFolder)
        {
            if (!AssetDatabase.IsValidFolder(umaFolder))
                return null;

            var guids = AssetDatabase.FindAssets("t:SlotDataAsset", new[] { umaFolder });
            SlotDataAsset found = null;
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var directory = Path.GetDirectoryName(path);
                if (directory == null ||
                    !string.Equals(directory.Replace('\\', '/'), umaFolder, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (found != null)
                    return null;

                found = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(path);
            }

            return found;
        }

        /// <summary>
        ///     Folds one item's timings into the batch totals. A stage can run once per item, so a step's
        ///     duration is the sum across items and its failure count is how many items died there.
        /// </summary>
        private static void Accumulate(ItemRunResult result, Dictionary<UmaContentStageId, StageStep> steps)
        {
            for (var i = 0; i < result.Timings.Count; i++)
            {
                var timing = result.Timings[i];
                if (!steps.TryGetValue(timing.Stage, out var step))
                {
                    step = new StageStep { Stage = timing.Stage };
                    steps[timing.Stage] = step;
                }

                step.Milliseconds += timing.Milliseconds;

                if (timing.Ok)
                {
                    step.Ok++;
                }
                else
                {
                    step.Failed++;
                    if (string.IsNullOrEmpty(step.FirstError))
                        step.FirstError = timing.Message ?? string.Empty;
                }
            }
        }

        private static string DescribeSteps(Dictionary<UmaContentStageId, StageStep> steps)
        {
            var builder = new StringBuilder();
            var descriptors = UmaContentPipelineRegistry.Stages;

            // Registry order, not dictionary order, so the report reads as a pipeline.
            for (var i = 0; i < descriptors.Count; i++)
            {
                if (!steps.TryGetValue(descriptors[i].Id, out var step))
                    continue;

                builder.AppendLine("  " + descriptors[i].Id.ToString().PadRight(20)
                                   + (step.Milliseconds + " ms").PadLeft(10)
                                   + "   ok=" + step.Ok + " failed=" + step.Failed
                                   + (string.IsNullOrEmpty(step.FirstError)
                                       ? string.Empty
                                       : "   first=" + step.FirstError));
            }

            return builder.Length == 0 ? "(no stages ran)\n" : builder.ToString();
        }

        private static string SerialiseSteps(Dictionary<UmaContentStageId, StageStep> steps)
        {
            var builder = new StringBuilder();
            var descriptors = UmaContentPipelineRegistry.Stages;

            for (var i = 0; i < descriptors.Count; i++)
            {
                if (!steps.TryGetValue(descriptors[i].Id, out var step))
                    continue;

                var error = (step.FirstError ?? string.Empty).Replace('\n', ' ').Replace('\r', ' ');
                builder.Append(step.Stage).Append(SummarySeparator)
                    .Append(step.Milliseconds.ToString(CultureInfo.InvariantCulture)).Append(SummarySeparator)
                    .Append(step.Ok.ToString(CultureInfo.InvariantCulture)).Append(SummarySeparator)
                    .Append(step.Failed.ToString(CultureInfo.InvariantCulture)).Append(SummarySeparator)
                    .Append(error).Append('\n');
            }

            return builder.ToString();
        }

        /// <summary>
        ///     Dry-run one item: resolve the closure the registry WOULD run and report it, without executing
        ///     anything. This is the whole point of dry-run - it proves the routing (preset to family to
        ///     stage order) before a single asset is written.
        /// </summary>
        private static void AppendPlannedItem(
            ItemPipelineCandidate candidate,
            UmaContentStageId target,
            StringBuilder plan,
            BatchTally tally)
        {
            var closure = UmaContentPipelineRegistry.ResolvePrerequisiteClosure(
                target, candidate.Kind, out var problem);

            var subject = candidate.Category + "/" + candidate.ItemName;

            if (!string.IsNullOrEmpty(problem))
            {
                tally.Failed++;
                plan.AppendLine("FAILED  " + subject + "  -- " + problem);
                return;
            }

            tally.Ok++;
            plan.AppendLine("PLAN    " + candidate.Kind + "  " + subject
                            + "  (" + closure.Count + " stage(s))");
            plan.AppendLine("        preset=" + (candidate.Preset != null
                ? candidate.Preset.DisplayName
                : "(none)"));
            plan.AppendLine("        model=" + candidate.ModelPath);
            plan.AppendLine("        " + string.Join(" -> ", closure));
        }

        private static int CountRunnable(List<ItemPipelineCandidate> candidates)
        {
            var count = 0;
            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].IsRunnable)
                    count++;
            }

            return count;
        }

        /// <summary>Per-batch counters, so the summary line and the job result cannot disagree.</summary>
        private sealed class BatchTally
        {
            public int Total;
            public int Ok;
            public int Failed;
            public int Refused;
            public int Variants;
            public int VariantsFailed;

            public string Describe()
            {
                return "items=" + Total + " ok=" + Ok + " failed=" + Failed + " refused=" + Refused +
                       (Variants + VariantsFailed > 0
                           ? " variants=" + Variants + " variantFailures=" + VariantsFailed
                           : string.Empty);
            }

            public EditorJobResult ToJobResult(StringBuilder report)
            {
                if (Failed > 0)
                    return EditorJobResult.Failure(Failed + " of " + Total + " item(s) failed.", report.ToString());

                // A COLOUR THE OPERATOR ASKED FOR AND DID NOT GET IS A FAILED RUN. `variantFailures` in Describe
                // is free text that nothing parses, so a batch whose variants all failed returned Success and a
                // caller reading the job status saw a clean run with every requested colour missing. The ITEM is
                // still good - only the variant is not - so the message names the variants, not the items.
                if (VariantsFailed > 0)
                    return EditorJobResult.Failure(
                        VariantsFailed + " of " + (Variants + VariantsFailed) + " colour variant(s) failed.",
                        report.ToString());

                // Nothing runnable and nothing failed means the inbox held only refusals. That is a failure
                // of the run even though no stage reported one - the operator asked for work and got none.
                if (Ok == 0)
                    return EditorJobResult.Failure("no runnable items in the inbox.", report.ToString());

                return EditorJobResult.Success(Describe() + "\n" + report);
            }
        }
    }
}
#endif
