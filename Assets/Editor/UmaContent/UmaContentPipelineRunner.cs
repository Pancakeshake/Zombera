#if UNITY_EDITOR
// UmaContentPipelineRunner.cs
// Executes a resolved stage closure for one item.
//
// Mirrors WorldBuildPipelineRunner: it resolves the target's HARD PREREQUISITES from the registry and
// runs exactly those, in registry order. It never runs "everything between two endpoints" - clothing and
// weapons share this file but not the DAG, so a range would drag in the other family's stages.
//
// A stage that fails stops the run. Stages are cheap and idempotent, so a re-run after a fix is the
// recovery path - there is no partial-rollback machinery to get wrong.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Runs the UMA content pipeline for one item, on the editor job queue.</summary>
    public static class UmaContentPipelineRunner
    {
        private const string ReportRelativePath = "artifacts/uma-content/last-run.txt";

        private static readonly Dictionary<UmaContentStageId, IUmaContentStage> Implementations =
            new()
            {
                { UmaContentStageId.Ingest, new UmaIngestStage() },
                { UmaContentStageId.ValidateRig, new UmaValidateRigStage() },
                { UmaContentStageId.EnsureFolderLayout, new UmaEnsureFolderLayoutStage() },
                { UmaContentStageId.BuildSlot, new UmaBuildSlotStage() },
                { UmaContentStageId.AlignBindPoses, new UmaAlignBindPosesStage() },
                { UmaContentStageId.BuildOverlay, new UmaBuildOverlayStage() },
                { UmaContentStageId.BuildRecipe, new UmaBuildRecipeStage() },
                { UmaContentStageId.BuildBodyHide, new UmaBuildBodyHideStage() },
                { UmaContentStageId.BuildItem, new UmaBuildItemStage() },
                { UmaContentStageId.BuildWeaponItem, new UmaBuildWeaponItemStage() },
                { UmaContentStageId.PrepMeshSource, new UmaPrepareMeshSourceStage() },
                { UmaContentStageId.DecimateMesh, new UmaDecimateMeshStage() },
                { UmaContentStageId.FitToBody, new UmaFitToBodyStage() },
                { UmaContentStageId.TransferWeights, new UmaTransferWeightsStage() },
                { UmaContentStageId.BuildFittedSlot, new UmaBuildFittedSlotStage() },
                { UmaContentStageId.IconCapture, new UmaIconCaptureStage() },
                { UmaContentStageId.Register, new UmaRegisterStage() },
                { UmaContentStageId.Verify, new UmaVerifyStage() }
            };

        /// <summary>
        ///     MCP/console entry point for a clothing item. <paramref name="sourceRace" /> is the body the mesh
        ///     was fitted to and is the only skeleton its bindposes can match - see
        ///     <see cref="UmaContentContext.SourceRace" />.
        /// </summary>
        public static string QueueClothing(string inboxPath, string wardrobeSlot, string itemName,
            string sourceRace = "HumanMale", string targetStage = "Verify")
        {
            return Queue(UmaContentKind.Clothing, inboxPath, wardrobeSlot, itemName, sourceRace, targetStage);
        }

        /// <summary>MCP/console entry point for a weapon.</summary>
        public static string QueueWeapon(string inboxPath, string weaponCategory, string itemName,
            string sourceRace = "HumanMale", string targetStage = "Verify")
        {
            return Queue(UmaContentKind.Weapon, inboxPath, weaponCategory, itemName, sourceRace, targetStage);
        }

        /// <summary>
        ///     MCP/console entry point for a BARE mesh - Meshy output with no rig, arbitrary scale - which must be
        ///     decimated, fitted to a race body and weighted before it can become a slot.
        ///     <para>
        ///     A rigged input is refused by <c>PrepMeshSource</c> rather than accommodated: two weighting paths for
        ///     one asset is how the stale-weight failure gets reintroduced, so the refusal is the safety property.
        ///     </para>
        ///     <para>
        ///     The default target is <c>Verify</c>. The precondition the old <c>DecimateMesh</c> default named is
        ///     satisfied: FitToBody/TransferWeights/BuildFittedSlot and the shared overlay/recipe/item/register/
        ///     icon stages all exist, so a short default decimated, stopped at stage 3 of 12 and still reported
        ///     success - no fit, no weights, no slot, no recipe, no item. A deliberate partial run names its
        ///     target explicitly.
        ///     </para>
        /// </summary>
        public static string QueueFittedGarment(string inboxPath, string wardrobeSlot, string itemName,
            string sourceRace = "HumanMale", int triangleBudget = 0, string targetStage = "Verify")
        {
            return Queue(UmaContentKind.FittedGarment, inboxPath, wardrobeSlot, itemName, sourceRace, targetStage,
                triangleBudget);
        }

        private static string Queue(
            UmaContentKind kind,
            string inboxPath,
            string category,
            string itemName,
            string sourceRace,
            string targetStage,
            int triangleBudget = 0)
        {
            // REFUSE IN PLAY MODE, with the batch's own message. These doors run the same slot-building stages,
            // and UMA's builder saves a temporary skinned prefab that play mode blocks - surfacing as
            // "CreateSlotData returned null", which reads like a broken model. Refuse before anything under
            // Assets/ is written.
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return "refused: the editor is in play mode.";

            if (!Enum.TryParse<UmaContentStageId>(targetStage, ignoreCase: true, out var target))
            {
                return "refused: unknown target stage '" + targetStage + "'. Known: " +
                       string.Join(", ", Enum.GetNames(typeof(UmaContentStageId)));
            }

            if (Array.IndexOf(UmaContentPipelineRegistry.PlayableRaces, sourceRace) < 0)
            {
                return "refused: unknown sourceRace '" + sourceRace + "'. Known: " +
                       string.Join(", ", UmaContentPipelineRegistry.PlayableRaces);
            }

            var jobName = "uma-content-" + kind.ToString().ToLowerInvariant() + "-" + itemName;
            return EditorJobQueue.TryBegin(
                jobName,
                () => Run(kind, inboxPath, category, itemName, sourceRace, target, triangleBudget),
                out var error)
                ? "queued"
                : "refused: " + error;
        }

        private static EditorJobResult Run(
            UmaContentKind kind,
            string inboxPath,
            string category,
            string itemName,
            string sourceRace,
            UmaContentStageId target,
            int triangleBudget = 0)
        {
            // AND AGAIN AT EXECUTION, because EditorJobQueue holds a job for ~1.5 s before running it: a play
            // mode entered in that window would otherwise reach the stages. Same report and message as
            // ItemPipelineBatch.RunBatch, whose guard exists for exactly this failure.
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                var refused = new StringBuilder();
                refused.AppendLine("REFUSED: the editor is in play mode.");
                refused.AppendLine();
                refused.AppendLine("The pipeline writes SlotDataAssets, and UMA's slot builder saves a temporary");
                refused.AppendLine("skinned prefab while doing it. Play mode blocks that, and UMA reports it as");
                refused.AppendLine("'CreateSlotData returned null' - which looks like a broken model and is not.");
                refused.AppendLine("Exit play mode and run again; nothing has been changed.");

                WriteReport(ReportRelativePath, refused.ToString());
                return EditorJobResult.Failure("refused: the editor is in play mode.", refused.ToString());
            }

            var result = RunOneItem(kind, inboxPath, category, itemName, sourceRace, target, triangleBudget);

            WriteReport(ReportRelativePath, result.Report);

            return result.Ok
                ? EditorJobResult.Success(result.Summary + "\n" + result.Report)
                : EditorJobResult.Failure(result.Error, result.Report);
        }

        /// <summary>
        ///     Runs exactly one item's stage closure and returns the outcome as data.
        ///     <para>
        ///     This is the shared body of both entry points: <see cref="QueueClothing" />/
        ///     <see cref="QueueWeapon" /> wrap it in a one-item job, and the Item Pipeline
        ///     (<see cref="ItemPipelineBatch" />) calls it in a loop inside a single job - because
        ///     <c>EditorJobQueue.TryBegin</c> REFUSES a second job rather than queueing it, so a batch cannot
        ///     be N queued runs.
        ///     </para>
        ///     <para>
        ///     It does NOT write the report file. The caller owns that: a batch writes one combined report,
        ///     and having every item in it clobber <c>last-run.txt</c> would leave only the last item visible.
        ///     </para>
        /// </summary>
        internal static ItemRunResult RunOneItem(
            UmaContentKind kind,
            string inboxPath,
            string category,
            string itemName,
            string sourceRace,
            UmaContentStageId target,
            int triangleBudget = 0)
        {

            // SNAPSHOT THE SCENE SO THE RUN CANNOT LEAVE ANYTHING IN IT. Stages that bind a slot or render an icon have to
            // build a real UMA character, and the cleanup they do (destroying their own temporary root) does not always
            // remove it: UMA reparents the generated avatar out of that root, so it survives as a stray body at scene root
            // named `Dressed_<recipe>`. Measured: repeated runs had accumulated a `Dressed_FittedSlot`, a duplicate
            // `InventoryIconRenderRig`, two `~IconSubject` avatars and three auto-named empties in Clothes Fitting.
            var sceneBefore = UmaSceneSweeper.Capture();

            var result = new ItemRunResult(kind, category, itemName, inboxPath);

            var context = new UmaContentContext(kind, itemName, category, sourceRace)
            {
                InboxSourcePath = inboxPath,
                MeshSourcePath = kind == UmaContentKind.FittedGarment ? inboxPath : null,
                TriangleBudget = triangleBudget
            };

            context.Report.AppendLine("kind=" + kind);
            context.Report.AppendLine("item=" + itemName);
            context.Report.AppendLine("category=" + category);
            context.Report.AppendLine("sourceRace=" + context.SourceRace);
            context.Report.AppendLine("inbox=" + inboxPath);
            context.Report.AppendLine("target=" + target);

            // Fail before touching anything if the mapping itself is broken - this is what makes the
            // Belt-class bug impossible rather than merely fixed.
            if (!UmaContentPipelineRegistry.Validate(out var mappingReport))
            {
                context.Report.AppendLine("WARDROBE MAPPING INVALID - refusing to run:");
                context.Report.AppendLine(mappingReport);
                result.Error = "wardrobe slot mapping is invalid.";
                result.Report = context.Report.ToString();
                return result;
            }

            var closure = UmaContentPipelineRegistry.ResolvePrerequisiteClosure(target, kind, out var problem);
            if (!string.IsNullOrEmpty(problem))
            {
                result.Error = "stage closure: " + problem;
                result.Report = context.Report.ToString();
                return result;
            }

            result.Closure.AddRange(closure);
            context.Report.AppendLine("stages=" + string.Join(" -> ", closure));

            for (var i = 0; i < closure.Count; i++)
            {
                var id = closure[i];
                if (!Implementations.TryGetValue(id, out var stage))
                {
                    context.Fail("stage '" + id + "' has no implementation yet.");
                    break;
                }

                // Timed per stage so the Item Pipeline window can show a duration per step, the way the
                // World Builder hub does. Fully qualified because a `using System.Diagnostics` here would
                // make the unqualified `Debug` below ambiguous with UnityEngine.Debug.
                var watch = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    stage.Execute(context);
                }
                catch (Exception exception)
                {
                    // EditorJobQueue's own catch keeps only the message and drops the stack, so capture
                    // it here where it still names the stage.
                    context.Report.AppendLine("  EXCEPTION in " + id + ": " + exception);
                    context.Fail(id + " threw " + exception.GetType().Name);
                }
                finally
                {
                    watch.Stop();
                }

                result.Timings.Add(new UmaStageTiming(id, watch.ElapsedMilliseconds, !context.Failed,
                    context.Failure));
                result.ExecutedCount++;

                if (context.Failed)
                    break;
            }

            result.ItemFolder = context.ItemFolder;
            result.Error = context.Failure;

            // Whatever the stages added to the scene is temporary by definition: none of them is meant to leave a body
            // behind. Removing it here is what makes a run idempotent on the open scene.
            UmaSceneSweeper.SweepNew(sceneBefore);

            AppendTimings(context, result);
            result.Error = context.Failure;
            result.Report = context.Report.ToString();
            return result;
        }

        /// <summary>
        ///     Appends the per-stage durations, longest first, so "why does a run take this long" is answered by the run
        ///     itself instead of by guessing at whichever stage sounds expensive. The durations were already collected
        ///     for the Item Pipeline window, but a CLI or job run printed only the stage sections - which say what each
        ///     stage DID and nothing about what it cost.
        /// </summary>
        private static void AppendTimings(UmaContentContext context, ItemRunResult result)
        {
            if (result.Timings.Count == 0) return;

            var ordered = new List<UmaStageTiming>(result.Timings);
            ordered.Sort((left, right) => right.Milliseconds.CompareTo(left.Milliseconds));

            long total = 0;
            context.Report.AppendLine();
            context.Report.AppendLine("--- timings (longest first) ---");
            for (var i = 0; i < ordered.Count; i++)
            {
                total += ordered[i].Milliseconds;
                context.Report.AppendLine("  " + ordered[i].Stage.ToString().PadRight(18) +
                                          ordered[i].Milliseconds + " ms");
            }

            context.Report.AppendLine("  " + "TOTAL".PadRight(18) + total + " ms");
        }

        /// <summary>Writes a run report. Shared so the single-item and batch paths cannot drift in encoding.</summary>
        internal static void WriteReport(string projectRelativePath, string text)
        {
            try
            {
                var path = UmaFolderUtility.ToAbsolute(projectRelativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
                File.WriteAllText(path, text ?? string.Empty, new UTF8Encoding(false));
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[UmaContentPipelineRunner] could not write report: " + exception.Message);
            }
        }
    }
}
#endif
