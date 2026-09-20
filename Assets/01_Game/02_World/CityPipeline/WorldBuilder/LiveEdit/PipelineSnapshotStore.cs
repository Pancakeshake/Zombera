using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder.LiveEdit
{
    /// <summary>
    /// Captures the pipeline state that stages MUTATE IN PLACE, so a later section of the pipeline can be re-run
    /// from a boundary without redoing the stages before it.
    /// <para>
    /// WHAT IS IN IT, AND WHY IT IS SMALL. A snapshot only needs the state that (a) is mutated in place after the
    /// boundary and (b) is read again by stages after it. Everything else is either replaced wholesale by the
    /// stage that owns it, or is immutable once produced - and re-copying immutable state would add divergence
    /// risk for no benefit. Measured against the code:
    /// </para>
    /// <list type="bullet">
    /// <item><description>
    ///     <b>LandformField heights</b> - stamped by ReserveCityPads, rewritten by ErodeLandforms, dug by
    ///     CarveWaterFeatures. Copied.
    /// </description></item>
    /// <item><description>
    ///     <b>City pad target heights</b> - <c>CarveWaterFeatures</c> raises them via RaiseFloodedPads and never
    ///     lowers them, so without a copy every re-run drifts the pads upward. The pad LIST needs no copy: it is
    ///     produced deterministically by ReserveCityPads from the (immutable) orogen plan, so it is identical
    ///     across runs and only the heights move. Copied as a float array.
    /// </description></item>
    /// <item><description>
    ///     <b>Hydrology footprint plan</b> - a cached, per-run derived object that ribbon repair mutates. It is
    ///     NOT copied; it is discarded on restore, because the stage that needs it rebuilds it from the plan.
    /// </description></item>
    /// <item><description>
    ///     <b>Deliberately NOT copied:</b> the hydrology plan itself (SolveHydrology replaces it via
    ///     <c>SetHydrology</c>; only the footprint drifts), the world plan and orogen plan (immutable once
    ///     produced), biomes and sites (produced by stages outside the terrain/water sections a snapshot is
    ///     offered for). Each omission is a claim, and each is checked by the equivalence harness rather than
    ///     asserted.
    /// </description></item>
    /// </list>
    /// <para>
    /// The snapshot is validated by SIZE, not by trust: a restore into a field of a different shape is refused
    /// rather than partially applied, because a half-restored world is worse than a slow one.
    /// </para>
    /// </summary>
    public static class PipelineSnapshotStore
    {
        private static readonly List<WorldBuildStageId> _order = new(24);
        private static readonly Dictionary<WorldBuildStageId, Snapshot> _byStage = new();
        private static string _status = "no snapshots yet - run the pipeline once";

        private sealed class Snapshot
        {
            public float[] FieldHeights;
            public float[] PadTargetHeights;
            public int FieldWidth;
            public int FieldHeight;
        }

        /// <summary>Human-readable state, for a tool window to show.</summary>
        public static string Status => _status;

        /// <summary>Stages captured this session, in pipeline order.</summary>
        public static IReadOnlyList<WorldBuildStageId> CapturedStages
        {
            get
            {
                SortByPipelineOrder();
                return _order;
            }
        }

        public static bool Has(WorldBuildStageId stageId) => _byStage.ContainsKey(stageId);

        /// <summary>Approximate memory held, in megabytes.</summary>
        public static float MemoryMegabytes
        {
            get
            {
                long cells = 0;
                foreach (var pair in _byStage)
                {
                    cells += pair.Value.FieldHeights?.Length ?? 0;
                    cells += pair.Value.PadTargetHeights?.Length ?? 0;
                }

                return cells * 4f / (1024f * 1024f);
            }
        }

        /// <summary>
        ///     Records the mutable state as it stands after <paramref name="stageId"/> ran. Called once per stage
        ///     from the pipeline runner, so it must be cheap and must never throw: a snapshot failure cannot be
        ///     allowed to fail a world build.
        /// </summary>
        public static void Capture(WorldBuildStageId stageId, WorldBuildContext context)
        {
            try
            {
                var field = context?.Artifacts?.Landforms;
                var heights = field?.WorldHeights;
                if (heights == null || heights.Length == 0)
                    return;

                var snapshot = new Snapshot
                {
                    FieldHeights = Copy(heights),
                    PadTargetHeights = CopyPadHeights(context.Artifacts.CityPads),
                    FieldWidth = field.Width,
                    FieldHeight = field.Height
                };

                if (!_byStage.ContainsKey(stageId))
                    _order.Add(stageId);
                _byStage[stageId] = snapshot;
                _status = "captured " + _order.Count + " boundary(ies), " + MemoryMegabytes.ToString("F1") + " MB";
            }
            catch (Exception exception)
            {
                _status = "capture failed at " + stageId + ": " + exception.Message;
            }
        }

        private static float[] Copy(float[] source)
        {
            if (source == null || source.Length == 0)
                return null;
            var copy = new float[source.Length];
            Array.Copy(source, copy, source.Length);
            return copy;
        }

        private static float[] CopyPadHeights(IReadOnlyList<CityFlattenPad> pads)
        {
            if (pads == null || pads.Count == 0)
                return null;

            var heights = new float[pads.Count];
            for (var i = 0; i < pads.Count; i++)
                heights[i] = pads[i] != null ? pads[i].TargetHeightWorldY : 0f;
            return heights;
        }

        /// <summary>
        ///     The newest captured boundary strictly before <paramref name="stageId"/> IN REGISTRY ORDER. Registry
        ///     order rather than capture order, because captures arrive in whatever range order was run - using
        ///     capture order previously resolved a restore to a LATER stage's state and silently re-ran the carve
        ///     against its own output.
        /// </summary>
        public static bool TryFindPreceding(
            WorldBuildStageId stageId,
            out WorldBuildStageId boundary,
            out int fieldCells)
        {
            boundary = default;
            fieldCells = 0;

            var registry = WorldBuildStageRegistry.Default;
            var targetIndex = RegistryIndexOf(registry, stageId);
            if (targetIndex < 0)
                targetIndex = int.MaxValue;

            var bestIndex = -1;
            foreach (var pair in _byStage)
            {
                var index = RegistryIndexOf(registry, pair.Key);
                if (index < 0 || index >= targetIndex || index <= bestIndex)
                    continue;

                bestIndex = index;
                boundary = pair.Key;
            }

            if (bestIndex < 0)
                return false;

            fieldCells = _byStage[boundary].FieldHeights?.Length ?? 0;
            return true;
        }

        /// <summary>
        ///     Puts the snapshot back: field heights, pad heights, and the derived hydrology footprint discarded so
        ///     the stage that owns it rebuilds it exactly as a build would.
        /// </summary>
        public static bool TryRestore(
            WorldBuildStageId boundary,
            WorldBuildContext context,
            out string error)
        {
            error = null;
            if (!_byStage.TryGetValue(boundary, out var snapshot))
            {
                error = "no snapshot captured after " + boundary;
                return false;
            }

            var field = context?.Artifacts?.Landforms;
            var heights = field?.WorldHeights;
            if (heights == null)
            {
                error = "no landform field is bound to restore into";
                return false;
            }

            if (heights.Length != snapshot.FieldHeights.Length ||
                field.Width != snapshot.FieldWidth || field.Height != snapshot.FieldHeight)
            {
                error = "snapshot after " + boundary + " holds a " + snapshot.FieldWidth + "x" +
                        snapshot.FieldHeight + " field but the bound field is " + field.Width + "x" +
                        field.Height + " - the world was rebuilt at a different size or tier";
                return false;
            }

            Array.Copy(snapshot.FieldHeights, heights, heights.Length);
            RestorePadHeights(context.Artifacts.CityPads, snapshot.PadTargetHeights);

            // The footprint is a per-run derived object that ribbon repair mutates in place. Discarding it makes
            // the carve rebuild it from the restored plan, which is what a build does.
            context.Artifacts.Hydrology?.InvalidateFootprintPlan();

            // Same reasoning for the precision heightmap overlay: it is a pure function of the pre-carve heights
            // and the (now invalidated) footprint, so restoring the field without discarding it would leave the
            // next bake applying a cross-section derived from the previous run's widths and levels.
            context.Artifacts.SetInlandWaterOverlay(null);

            return true;
        }

        private static void RestorePadHeights(IReadOnlyList<CityFlattenPad> pads, float[] heights)
        {
            if (pads == null || heights == null)
                return;

            var count = Mathf.Min(pads.Count, heights.Length);
            for (var i = 0; i < count; i++)
            {
                if (pads[i] != null)
                    pads[i].TargetHeightWorldY = heights[i];
            }
        }

        /// <summary>Forgets every boundary. Use after changing seed, tier or profile version.</summary>
        public static void Clear()
        {
            _order.Clear();
            _byStage.Clear();
            _status = "snapshots cleared";
        }

        private static int RegistryIndexOf(WorldBuildStageRegistry registry, WorldBuildStageId id)
        {
            for (var i = 0; i < registry.Stages.Count; i++)
            {
                if (registry.Stages[i].Id == id)
                    return i;
            }

            return -1;
        }

        private static void SortByPipelineOrder()
        {
            var registry = WorldBuildStageRegistry.Default;
            _order.Sort((left, right) =>
                RegistryIndexOf(registry, left).CompareTo(RegistryIndexOf(registry, right)));
        }
    }
}
