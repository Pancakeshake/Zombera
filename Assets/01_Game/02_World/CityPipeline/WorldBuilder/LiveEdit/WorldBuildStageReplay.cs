using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Zombera.World.CityPipeline.WorldBuilder.LiveEdit;
using Zombera.World.CityPipeline.WorldBuilder.Stages;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Runs the REAL world-build pipeline up to a chosen stage, so a live edit produces exactly what a build
    /// would.
    /// <para>
    /// THIS IS NOT A SIMULATION. It runs the same stages, in the same registry order, selected by the same
    /// <see cref="WorldBuildStageRegistry.ResolvePrerequisiteClosure"/>, through the same
    /// <see cref="WorldBuildPipelineRunner"/>, with the same
    /// <c>includeMissingPrerequisites: false</c> call the hub uses. The ONLY stage it skips is
    /// <see cref="WorldBuildStageId.ResetGeneratedWorld"/>, which exists to destroy and reallocate the terrain
    /// that already exists - that is the 24.5 s a live edit must not pay, and skipping it changes nothing the
    /// later stages read.
    /// </para>
    /// <para>
    /// WHY IT RE-DERIVES INSTEAD OF RESTORING. An earlier version restored a snapshot of the terrain heights and
    /// resumed from a midpoint. That was WRONG, and not subtly: the hydrology plan's polylines are edited IN
    /// PLACE by ribbon repair, city-pad target heights are mutated by the carve, and neither is a terrain height.
    /// A height-only snapshot therefore resumed against a partly stale artifact set, which is why that version
    /// needed workarounds (a forced re-solve, a single-pass carve, an ocean-skip) to paper over the divergence.
    /// Every one of those workarounds is gone. The state a stage reads is now produced by running the stages
    /// that produce it, which is the only way to be identical to a build without deep-copying every artifact.
    /// </para>
    /// <para>
    /// THE COST OF THAT IS THE POINT. This is slower than a fake fast path, and it is the baseline speed work
    /// should be measured against - optimising a path that does not match the pipeline optimises nothing.
    /// </para>
    /// </summary>
    public static class WorldBuildStageReplay
    {
        /// <summary>Per-stage timings from the last run, in the order the stages ran.</summary>
        public static readonly List<string> LastRunLog = new(24);

        /// <summary>Total wall-clock of the last run, in milliseconds.</summary>
        public static long LastRunMs { get; private set; }

        /// <summary>Total stages run in the last run.</summary>
        public static int LastStageCount => LastRunLog.Count;

        /// <summary>
        ///     Every registered stage, in pipeline order. The editor offers this for both ends of a section so the
        ///     pickers mirror the registry exactly rather than a hand-curated subset - a curated list silently
        ///     hides stages, and hiding a stage is indistinguishable from that stage not existing.
        /// </summary>
        public static readonly WorldBuildStageId[] AllStages = BuildAllStages();

        private static WorldBuildStageId[] BuildAllStages()
        {
            var stages = WorldBuildStageRegistry.Default.Stages;
            var ids = new WorldBuildStageId[stages.Count];
            for (var i = 0; i < stages.Count; i++)
                ids[i] = stages[i].Id;
            return ids;
        }

        /// <summary>
        ///     Runs a SECTION of the pipeline, from <paramref name="from"/> through <paramref name="to"/>.
        ///     <para>
        ///     Two paths, and the difference is stated rather than hidden:
        ///     </para>
        ///     <list type="bullet">
        ///     <item><description>
        ///         <b>Snapshot path</b> - when a boundary exists before <paramref name="from"/> and the artifacts
        ///         are still the ones that boundary produced, the mutable state is restored and ONLY the section
        ///         runs. Established by having run the pipeline through that boundary in this session without an
        ///         intervening artifact clear.
        ///     </description></item>
        ///     <item><description>
        ///         <b>Rebuild path</b> - otherwise the artifact bag is cleared exactly as a build clears it and the
        ///         pipeline runs from the first stage after the reset. This is the slow, always-correct fallback,
        ///         and it is what a cold start uses.
        ///     </description></item>
        ///     </list>
        ///     <para>
        ///     A snapshot is only equivalent to a build while the artifacts it sits on top of are still the ones
        ///     its prefix produced. Running a section from a boundary that a DIFFERENT section has since moved the
        ///     artifacts past would resume against mismatched state, so the snapshot path is refused unless the
        ///     boundary still matches - and the equivalence harness checks the result either way.
        ///     </para>
        /// </summary>
        public static ReplayResult Run(
            WorldBuildContext context,
            WorldBuildStageId from,
            WorldBuildStageId to,
            bool reBakeTerrains)
        {
            LastRunLog.Clear();
            LastRunMs = 0L;

            if (context?.Artifacts == null || context.Profile == null)
                return ReplayResult.Failed("replay unavailable: no live build context");

            var registry = WorldBuildStageRegistry.Default;
            var runner = new WorldBuildPipelineRunner(registry);
            var notes = new StringBuilder();

            var start = from;
            if (from == WorldBuildStageId.ResetGeneratedWorld)
            {
                // Asking for the reset IS asking for a full build, and that is allowed - it is simply the one
                // selection with nothing to save, because the reset's whole job is the teardown this tool exists
                // to avoid. No snapshot and no artifact clear: the reset stage performs both itself, so the
                // section runs exactly the pipeline rather than a cleared approximation of it.
                //
                // A section that ENDS at the reset is called out separately: it tears the world down and rebuilds
                // nothing, which is a legitimate thing to want and a very easy thing to do by accident.
                notes.Append(to == WorldBuildStageId.ResetGeneratedWorld
                    ? "(reset ONLY - this tears the world down and rebuilds nothing) "
                    : "(full pipeline including the reset - this is a real rebuild) ");
            }
            else
            {
                if (SectionRunsTheCarve(registry, from, to) &&
                    IndexOf(registry, WorldBuildStageId.SolveHydrology) < IndexOf(registry, start))
                {
                    // MEASURED, not assumed: ribbon repair mutates the plan's river polylines IN PLACE, so a
                    // carve resumed against a plan a previous carve already repaired starts from edited geometry.
                    // A carve-only section restored after a build's carve failed two uphill-overshoot gates at
                    // 0.53 m and 0.52 m against a 0.50 m limit, while the identical settings re-solved from
                    // scratch passed. SolveHydrology rebuilds the network from the field, so any section that runs
                    // the carve includes it. Cost: ~1.9 s. It is the difference between a section that is
                    // equivalent and one that merely looks close.
                    start = WorldBuildStageId.SolveHydrology;
                    notes.Append("(widened to SolveHydrology: a carve needs a pristine river network) ");
                }

                // A boundary snapshot is only usable when one exists BEFORE the start. When it does not - a cold
                // start, or a boundary captured for a different world - the artifacts are cleared exactly as a
                // build clears them and the run begins at the first stage after the reset. That fallback is
                // slower and always correct, and the run line reports which path was taken.
                if (!TryRestoreBoundary(context, start, notes))
                {
                    if (!TryClearForRebuild(context, runner, notes, out var clearError))
                        return ReplayResult.Failed("replay unavailable: " + clearError);

                    start = WorldBuildStageId.EnsureWorldBuilderStack;
                }
            }

            if (!TryResolvePlan(registry, start, to, out var plan, out var planError))
                return ReplayResult.Failed("replay refused: " + planError);

            RecoverTerrains(context, notes);

            // Let the reset skip tearing the water down when this section reaches the stage that clears and
            // rebuilds it anyway. Measured: destroying the generated Crest water costs 1.6-19.5 s, so paying it
            // twice in one run is the largest avoidable cost in the pipeline. Set on every run, so a section that
            // does NOT reach the water stages still tears it down and "reset" keeps meaning reset.
            context.Options.DeferWaterTeardownToWaterStages = PlanContainsOceanStage(plan);

            var watch = Stopwatch.StartNew();
            for (var i = 0; i < plan.Count; i++)
            {
                var id = plan[i];
                var stageWatch = Stopwatch.StartNew();
                var status = RunOne(runner, context, id);
                stageWatch.Stop();
                // Numbered with the same pipeline position the editor's pickers show, so a stage in this log and a
                // stage in the dropdown are the same number rather than a name the reader has to match by eye.
                LastRunLog.Add(StageNumber(id) + ". " + id + "=" +
                               stageWatch.ElapsedMilliseconds + "ms " + status +
                             WorldBuildStageBudgetGate.LogSuffix(runner, id));

                if (status != "ok")
                    return ReplayResult.Failed("replay FAILED at " + id + " after " + watch.ElapsedMilliseconds + "ms: " +
                                               LastStageMessages(runner, id));
            }

            var runMs = watch.ElapsedMilliseconds;
            var baked = BakeIfPipelineWouldHave(to, context, reBakeTerrains);

            watch.Stop();
            LastRunMs = watch.ElapsedMilliseconds;

            var changed = FieldChecksum(context.Artifacts.Landforms);
            return ReplayResult.Succeeded(
                "pipeline " + start + "→" + to + (notes.Length > 0 ? " " + notes : string.Empty) +
                " stages=" + plan.Count +
                " run=" + runMs + "ms" +
                (baked >= 0 ? " bake=" + (watch.ElapsedMilliseconds - runMs) + "ms baked=" + baked : string.Empty) +
                " terrainSum=" + changed.ToString("F1"));
        }

        /// <summary>
        ///     True when the section would run <c>CarveWaterFeatures</c>, and therefore needs the river network
        ///     rebuilt before it starts rather than inherited from a previous carve's repairs.
        /// </summary>
        private static bool SectionRunsTheCarve(
            WorldBuildStageRegistry registry,
            WorldBuildStageId from,
            WorldBuildStageId to)
        {
            var carve = IndexOf(registry, WorldBuildStageId.CarveWaterFeatures);
            if (carve < 0 || carve < IndexOf(registry, from) || carve > IndexOf(registry, to))
                return false;

            return registry.ResolvePrerequisiteClosure(to).Contains(WorldBuildStageId.CarveWaterFeatures);
        }

        /// <summary>
        ///     Restores the boundary preceding <paramref name="from"/> when one exists. Returns false when the
        ///     caller must instead clear and rebuild.
        /// </summary>
        private static bool TryRestoreBoundary(
            WorldBuildContext context,
            WorldBuildStageId from,
            StringBuilder notes)
        {
            if (from == WorldBuildStageId.EnsureWorldBuilderStack)
                return false;

            if (!PipelineSnapshotStore.TryFindPreceding(from, out var boundary, out _))
                return false;

            if (!PipelineSnapshotStore.TryRestore(boundary, context, out var restoreError))
            {
                notes.Append("(snapshot after ").Append(boundary).Append(" unusable: ")
                    .Append(restoreError).Append(") ");
                return false;
            }

            notes.Append("(section: restored after ").Append(boundary).Append(") ");
            return true;
        }

        /// <summary>
        ///     Reproduces what a build does before its first stage, minus the terrain destruction: the artifact
        ///     bag is emptied, then the stack is provisioned.
        ///     <para>
        ///     The CLEAR is the important half and was missing for a long time. Stages read artifacts an earlier
        ///     stage may not have produced yet, and they behave differently on null than on stale data - so a
        ///     re-run that skipped the clear diverged from a build AND was non-deterministic, because which stale
        ///     artifacts survived depended on which ranges had run before. See
        ///     <c>ResetGeneratedWorldStage.ClearArtifactsForReplay</c> for the measured case.
        ///     </para>
        /// </summary>
        private static bool TryClearForRebuild(
            WorldBuildContext context,
            WorldBuildPipelineRunner runner,
            StringBuilder notes,
            out string error)
        {
            error = null;

            ResetGeneratedWorldStage.ClearArtifactsForReplay(context.Artifacts, WorldResetMode.ContentOnly);

            var planStatus = RunOne(runner, context, WorldBuildStageId.EnsureWorldBuilderStack);
            if (planStatus != "ok")
            {
                error = "EnsureWorldBuilderStack failed (" + planStatus + ")";
                return false;
            }

            notes.Append("(artifacts cleared, rebuilding from the start) ");
            return true;
        }

        /// <summary>
        ///     Ensures the scene terrains are registered in the tile catalog. Every terrain write resolves its
        ///     terrains through the catalog, so an empty catalog would make the run report success while nothing
        ///     on screen moved - and <c>AllocateTerrainGrid</c> would allocate a SECOND set of 144 terrains on top
        ///     of the first.
        /// </summary>
        private static void RecoverTerrains(WorldBuildContext context, StringBuilder notes)
        {
            var adopted = TerrainAdoption.Adopt(context, out var adoptError);
            if (adopted > 0)
                notes.Append("(adopted ").Append(adopted).Append(" terrain(s)) ");
            else if (!string.IsNullOrEmpty(adoptError))
                notes.Append("(terrain adoption: ").Append(adoptError).Append(") ");
        }

        /// <summary>
        ///     A cheap order-sensitive checksum of the terrain. This is what makes a run's result comparable: two
        ///     configurations that should be identical must produce the same number, and a number that drifts is
        ///     the first sign a "live edit" has stopped matching the pipeline.
        /// </summary>
        public static double FieldChecksum(LandformField field)
        {
            var heights = field?.WorldHeights;
            if (heights == null || heights.Length == 0)
                return 0d;

            double total = 0d;
            for (var i = 0; i < heights.Length; i++)
                total += heights[i] * (1d + (i & 7) * 0.125d);
            return total;
        }

        // ---------------------------------------------------------------- recovery

        /// <summary>
        ///     Reproduces what a build does before its first stage, minus the terrain destruction: the artifact
        ///     bag is emptied, then the plan and the terrain registration are put back.
        ///     <para>
        ///     The CLEAR is the important half and was missing for a long time. Stages read artifacts an earlier
        ///     stage may not have produced yet, and they behave differently on null than on stale data - so a
        ///     re-run that skipped the clear diverged from a build AND was non-deterministic, because which stale
        ///     artifacts survived depended on which ranges had run before. See
        ///     <c>ResetGeneratedWorldStage.ClearArtifactsForReplay</c> for the measured case.
        ///     </para>
        /// </summary>
        private static bool TryRecover(
            WorldBuildContext context,
            WorldBuildPipelineRunner runner,
            StringBuilder notes,
            out string error)
        {
            error = null;

            // Plan is deliberately KEPT: a reset only clears it in TerrainAndContent mode, and rebuilding it is
            // not what this is testing. It is re-derived below by its own stage either way.
            ResetGeneratedWorldStage.ClearArtifactsForReplay(context.Artifacts, WorldResetMode.ContentOnly);

            var planStatus = RunOne(runner, context, WorldBuildStageId.EnsureWorldBuilderStack);
            if (planStatus != "ok")
            {
                error = "EnsureWorldBuilderStack failed (" + planStatus + ")";
                return false;
            }

            notes.Append("(artifacts cleared) ");

            var validateStatus = RunOne(runner, context, WorldBuildStageId.ValidateWorldProfile);
            if (validateStatus != "ok")
            {
                error = "ValidateWorldProfile failed (" + validateStatus + ")";
                return false;
            }

            var adopted = TerrainAdoption.Adopt(context, out var adoptError);
            if (adopted > 0)
                notes.Append("(adopted ").Append(adopted).Append(" terrain(s)) ");
            else if (!string.IsNullOrEmpty(adoptError))
                notes.Append("(terrain adoption: ").Append(adoptError).Append(") ");

            return true;
        }

        // ---------------------------------------------------------------- planning

        /// <summary>
        ///     The ordered stage list for the section: everything <paramref name="to"/> needs, restricted to the
        ///     stages at or after <paramref name="from"/>.
        ///     <para>
        ///     Selection is the registry's own prerequisite closure - the same call the hub's
        ///     <c>prerequisitesOnly</c> mode makes - so stages that merely SIT between the endpoints are skipped
        ///     by the pipeline's own definition of "needed", not by a shortcut invented here. <c>from</c> itself is
        ///     always included: a section that silently dropped its own start would not be the section asked for.
        ///     </para>
        /// </summary>
        private static bool TryResolvePlan(
            WorldBuildStageRegistry registry,
            WorldBuildStageId from,
            WorldBuildStageId to,
            out List<WorldBuildStageId> plan,
            out string error)
        {
            plan = new List<WorldBuildStageId>(24);
            error = null;

            var fromIndex = IndexOf(registry, from);
            var toIndex = IndexOf(registry, to);
            if (fromIndex < 0 || toIndex < 0)
            {
                error = "unknown stage in section " + from + "→" + to;
                return false;
            }

            if (fromIndex > toIndex)
            {
                error = from + " comes after " + to + " in the registry; the section is empty";
                return false;
            }

            var closure = registry.ResolvePrerequisiteClosure(to);
            closure.Add(from);
            for (var i = fromIndex; i <= toIndex; i++)
            {
                var id = registry.Stages[i].Id;
                if (closure.Contains(id))
                    plan.Add(id);
            }

            if (plan.Count == 0)
            {
                error = "the section " + from + "→" + to + " resolved to no runnable stages";
                return false;
            }

            return true;
        }

        /// <summary>
        ///     The 1-based position of a stage in the pipeline - the number the editor's pickers, its run log and
        ///     its section templates all display. Defined once, here, so those three cannot drift apart.
        /// </summary>
        public static int StageNumber(WorldBuildStageId id) => IndexOf(WorldBuildStageRegistry.Default, id) + 1;

        /// <summary>
        ///     The stage at a 1-based pipeline position, used to resolve a stored template back to its stage.
        ///     Returns false for a number outside the registry, so a template saved against a different registry
        ///     is reported rather than silently clamped onto the wrong stage.
        /// </summary>
        public static bool TryStageAt(int number, out WorldBuildStageId id)
        {
            id = default;
            var stages = WorldBuildStageRegistry.Default.Stages;
            if (number < 1 || number > stages.Count)
                return false;
            id = stages[number - 1].Id;
            return true;
        }

        private static int IndexOf(WorldBuildStageRegistry registry, WorldBuildStageId id)
        {
            for (var i = 0; i < registry.Stages.Count; i++)
            {
                if (registry.Stages[i].Id == id)
                    return i;
            }

            return -1;
        }

        /// <summary>
        ///     True when the section will run the stage that clears and rebuilds the ocean. Only then may the
        ///     reset skip its own water teardown.
        /// </summary>
        private static bool PlanContainsOceanStage(List<WorldBuildStageId> plan)
        {
            for (var i = 0; i < plan.Count; i++)
            {
                if (plan[i] == WorldBuildStageId.BuildOceanSurfaces)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     The stage immediately before <paramref name="id"/> in registry order, or <paramref name="id"/>
        ///     itself when it is first. This is the boundary a section starting at <paramref name="id"/> needs
        ///     restored.
        /// </summary>
        private static WorldBuildStageId PreviousStage(WorldBuildStageRegistry registry, WorldBuildStageId id)
        {
            var index = IndexOf(registry, id);
            return index > 0 ? registry.Stages[index - 1].Id : id;
        }

        // ---------------------------------------------------------------- execution

        /// <summary>
        ///     Runs one stage and reports its status word. Prerequisite checking is OFF because the plan already
        ///     contains exactly the stages that must run, in order; the check reads records this runner has not
        ///     yet accumulated for the earlier stages of the same run.
        /// </summary>
        private static string RunOne(
            WorldBuildPipelineRunner runner,
            WorldBuildContext context,
            WorldBuildStageId id)
        {
            try
            {
                var run = runner.RunStage(context, id, includeMissingPrerequisites: false);
                while (run.MoveNext())
                {
                    // Drained synchronously: a live run completes inside one editor job rather than yielding to
                    // the editor's frame loop, so it cannot interleave with a second run.
                }
            }
            catch (Exception exception)
            {
                return "failed: " + exception.GetType().Name + ": " + exception.Message;
            }

            if (runner.Records.TryGetValue(id, out var record) &&
                record.Status == WorldBuildStageStatus.Failed)
                return "failed";

            return "ok";
        }

        /// <summary>
        ///     Bakes the terrain with the pipeline's OWN bake call when the range stopped short of the stage that
        ///     normally performs it, so a landform or erosion edit is visible without also running the carve.
        /// </summary>
        /// <returns>Terrain count baked, or -1 when no bake was needed.</returns>
        private static int BakeIfPipelineWouldHave(
            WorldBuildStageId to,
            WorldBuildContext context,
            bool reBakeTerrains)
        {
            if (!reBakeTerrains)
                return -1;
            if (IndexOf(WorldBuildStageRegistry.Default, to) >=
                IndexOf(WorldBuildStageRegistry.Default, WorldBuildStageId.CarveWaterFeatures))
                return -1;

            var catalog = context.WorldBuilder?.TileCatalog;
            var grid = context.Profile?.TerrainGrid;
            if (catalog == null || grid == null)
                return -1;

            var tiles = new List<WorldTileCoord>(160);
            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, tiles);

            var detailSeed = 0;
            if (context.Artifacts.Plan?.SubsystemSeeds != null &&
                context.Artifacts.Plan.SubsystemSeeds.TryGetValue(
                    WorldSubsystemSeeds.Landforms, out var seed))
                detailSeed = seed ^ unchecked((int)0xC4A7E001);

            LandformHeightmapBaker.BakeScopedTiles(
                context.Artifacts.Landforms,
                grid,
                context.Profile.Hydrology,
                catalog,
                tiles,
                detailSeed,
                applyDetailNoise: false);

            return tiles.Count;
        }

        private static string LastStageMessages(WorldBuildPipelineRunner runner, WorldBuildStageId id)
        {
            if (!runner.Records.TryGetValue(id, out var record) || record.Messages.Count == 0)
                return "no messages";

            var builder = new StringBuilder();
            for (var i = 0; i < record.Messages.Count; i++)
            {
                if (i > 0)
                    builder.Append("; ");
                builder.Append(record.Messages[i]);
            }

            return builder.ToString();
        }
    }
}
