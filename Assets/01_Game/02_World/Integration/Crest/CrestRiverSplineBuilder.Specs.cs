using System.Collections.Generic;
using Crest;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Builds the root specifications river splines should satisfy, so the water can be RECONCILED in place
    /// instead of destroyed and recreated.
    /// </summary>
    /// <remarks>
    ///     This produces exactly the same points, ordering and settings that <c>SpawnRiverSystem</c> used to
    ///     create directly - it just hands them out as data so
    ///     <see cref="CrestInlandWaterReconciler" /> can reuse an existing root when one matches.
    /// </remarks>
    public static partial class CrestRiverSplineBuilder
    {
        /// <summary>
        ///     Root specs for every in-scope river run, named <c>Run_XX_&lt;runId&gt;</c>.
        /// </summary>
        /// <remarks>
        ///     One root PER RUN rather than one container per logical river. A logical river split by city-pad
        ///     protection becomes several runs, and a per-run root lets each be reconciled independently - so a
        ///     pad moving costs one run's rebuild, not the whole river's. Names use the ordered index so they are
        ///     stable across rebuilds.
        /// </remarks>
        internal static List<CrestInlandWaterReconciler.RootSpec> BuildRiverSpecs(
            HydrologyPlan plan,
            InlandWaterFootprintPlan footprint,
            WorldBuildScope scope,
            WorldWaterProfile water,
            OceanWaveSpectrum spectrum,
            float seaLevelWorldY)
        {
            var specs = new List<CrestInlandWaterReconciler.RootSpec>();
            if (plan?.Rivers == null || footprint == null)
                return specs;

            var settings = ResolveSettings(water, spectrum);
            var preset = ResolvePreset(water);
            for (var r = 0; r < plan.Rivers.Length; r++)
            {
                var river = plan.Rivers[r];
                if (river == null)
                    continue;
                if (!footprint.TryGetRiverRuns(river.StableId, out var runs) || runs == null || runs.Count == 0)
                    continue;

                var ordered = OrderRunsByIndex(runs);
                for (var i = 0; i < ordered.Count; i++)
                {
                    var feature = ordered[i];
                    if (!IsFeatureInScope(feature, scope))
                        continue;
                    if (feature.Points == null || feature.Points.Count < 2)
                        continue;

                    var positions = BuildOrderedPositions(feature, river, seaLevelWorldY);
                    if (positions == null || positions.Count < 2)
                        continue;

                    var stacks = new CrestInlandSplineFactory.SplineStackSettings(
                        preset,
                        Mathf.Clamp(
                            preset.PointFlowVelocity,
                            Mathf.Min(settings.MinimumFlowVelocity, settings.MaximumFlowVelocity),
                            Mathf.Max(settings.MinimumFlowVelocity, settings.MaximumFlowVelocity)),
                        feature.Closed,
                        settings.Spectrum,
                        // RadiusMultiplier 1, so the root's authored radius IS the width. The footprint width is
                        // authored to match it: a ribbon wider than its trench spreads over undug ground.
                        uniformSplineRadius: true);

                    specs.Add(new CrestInlandWaterReconciler.RootSpec(
                        RunRootName(i, feature.StableId), positions, stacks));
                }
            }

            return specs;
        }

        /// <summary>Stable root name for one run. Index is the ordered position, not a filtered counter.</summary>
        private static string RunRootName(int orderedIndex, ulong runStableId) =>
            $"Run_{orderedIndex:00}_{runStableId}";
    }
}
