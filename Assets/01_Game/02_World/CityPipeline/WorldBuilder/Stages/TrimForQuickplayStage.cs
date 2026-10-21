using System.Collections;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>
    ///     Keeps the city the player spawns in and deletes every other city, prop and outlying terrain tile,
    ///     so Quickplay loads a small map instead of a 12 km world.
    ///
    ///     OPT-IN, AND THE ONLY STAGE IN THE PIPELINE THAT IS. The registry has no notion of an optional
    ///     stage: a registered stage always runs. `readinessCheck` is not a skip - returning a reason marks
    ///     the stage Failed and RunRange aborts the remainder of the run. `WorldBuildStageStatus.SkippedCached`
    ///     exists in the enum but nothing in the project ever assigns it. So the stage is always registered
    ///     and no-ops itself unless asked, which is the shape of DeferWaterTeardownToWaterStages and of the
    ///     seven existing "Skipped (...)" stages.
    ///
    ///     DESTRUCTIVE. It destroys scene objects and terrain tiles. The world is regenerated from its seed,
    ///     so re-running the pipeline restores the full map, but nothing inside this stage can undo it.
    ///
    ///     ENTRY POINT NOTE: it cannot be reached by the standard full run. RunRange filters stages by BYTE
    ///     VALUE, and every existing caller stops at ValidateAndPublish (41), so an id of 48 is skipped even
    ///     though it is registered last. Use WorldPipelineFullRun.QueueQuickplayTrimRun().
    /// </summary>
    public sealed class TrimForQuickplayStage : WorldBuildStageBase
    {
        public TrimForQuickplayStage() : base(WorldBuildStageId.TrimForQuickplay) { }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            context.Cancellation.ThrowIfRequested();

            if (context.Options == null ||
                !(context.Options.TrimForQuickplay || QuickplayTrimRequest.IsPending))
            {
                context.Progress?.Report(Descriptor.Id, 1f, "Skipped (Trim for Quickplay disabled)");
                yield break;
            }

            context.Progress?.Report(Descriptor.Id, 0.1f, "Resolving the spawn city");

            // One frame between the two halves: the delete pass destroys thousands of objects, and yielding
            // first keeps the progress report visible rather than having both land in the same editor tick.
            yield return null;

            var report = QuickplayTrimUtility.Trim(context, context.Options.QuickplayKeepRadiusMeters);

            // Cleared only now, after the trim has actually run - see QuickplayTrimRequest for why this is
            // not consumed when it is read.
            QuickplayTrimRequest.Clear();

            context.Progress?.Report(Descriptor.Id, 1f, report);
            yield break;
        }
    }
}
