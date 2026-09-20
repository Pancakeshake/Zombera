using System.Collections.Generic;
using Crest;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Generates direct <c>WaterBodies/Lake_&lt;id&gt;</c> Crest roots from the footprint's lake
    /// medial spine. Every control point shares one constant surface height, while the per-point
    /// width follows the measured cross-section, so a lake reproduces varying widths without ever
    /// rendering a step.
    /// </summary>
    /// <remarks>
    ///     Lakes deliberately keep the PER-POINT radius multiplier (unlike rivers, which render one authored
    ///     width): a lake's width IS its cross-section, so flattening it to a single radius would erase the
    ///     outline. <see cref="BuildLakeSpecs" /> is the entry point the renderer uses.
    /// </remarks>
    public static class CrestLakeSplineBuilder
    {
        internal static WorldWaterProfile.CrestSplinePreset ResolvePreset(WorldWaterProfile water) =>
            water != null ? water.LakePreset : WorldWaterProfile.CrestSplinePreset.LakeDefault;

        /// <summary>
        ///     Root specs for every in-scope lake, named <c>Lake_&lt;stableId&gt;</c>.
        /// </summary>
        /// <remarks>
        ///     The renderer reconciles these TOGETHER with the river specs. Building lakes straight into the
        ///     water folder and then reconciling a river-only spec list made every freshly built lake root look
        ///     unwanted, so reconciliation deleted it in the same build that created it - the most expensive
        ///     possible way to do nothing, since a destroy is what dominated this stage historically.
        /// </remarks>
        internal static List<CrestInlandWaterReconciler.RootSpec> BuildLakeSpecs(
            HydrologyPlan plan,
            InlandWaterFootprintPlan footprint,
            WorldBuildScope scope,
            WorldWaterProfile water,
            OceanWaveSpectrum spectrum,
            float seaLevelWorldY)
        {
            var specs = new List<CrestInlandWaterReconciler.RootSpec>();
            if (plan?.Lakes == null || footprint == null)
                return specs;

            var preset = ResolvePreset(water);
            var tolerance = water != null
                ? water.CrestLakeSeaLevelToleranceMeters
                : LakeCrestPlacementUtility.DefaultSeaLevelToleranceMeters;
            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var lake = plan.Lakes[i];
                if (!CrestLakeWaterBodyPlacementUtility.TryBuildPlacement(
                        lake, seaLevelWorldY, tolerance, scope, out var placement))
                    continue;
                if (!footprint.TryGetFeature(lake.StableId, out var feature))
                    continue;

                var spec = BuildLakeSpec(feature, placement, preset, spectrum);
                if (spec.HasValue)
                    specs.Add(spec.Value);
            }

            return specs;
        }

        /// <summary>
        ///     Spawns one Crest root per in-scope lake directly into <paramref name="parent" />.
        /// </summary>
        /// <remarks>
        ///     Kept for callers that own their folder outright (tests, and any future isolated preview). The
        ///     renderer does NOT use it: it reconciles river and lake specs in one pass, because this method
        ///     creates roots that a river-only reconciliation would immediately delete.
        /// </remarks>
        public static int SpawnLakes(
            Transform parent,
            HydrologyPlan plan,
            InlandWaterFootprintPlan footprint,
            WorldBuildScope scope,
            WorldWaterProfile water,
            OceanWaveSpectrum spectrum,
            float seaLevelWorldY,
            List<GameObject> roots = null)
        {
            if (parent == null || plan?.Lakes == null || footprint == null)
                return 0;

            var preset = ResolvePreset(water);
            var tolerance = water != null
                ? water.CrestLakeSeaLevelToleranceMeters
                : LakeCrestPlacementUtility.DefaultSeaLevelToleranceMeters;
            var spawned = 0;
            for (var i = 0; i < plan.Lakes.Length; i++)
            {
                var lake = plan.Lakes[i];
                if (!CrestLakeWaterBodyPlacementUtility.TryBuildPlacement(
                        lake, seaLevelWorldY, tolerance, scope, out var placement))
                    continue;
                if (!footprint.TryGetFeature(lake.StableId, out var feature))
                    continue;

                var root = SpawnLakeSystem(parent, feature, placement, preset, spectrum);
                if (root == null)
                    continue;
                spawned++;
                roots?.Add(root);
            }

            return spawned;
        }

        /// <summary>Builds a single lake root: one constant surface height, varying widths.</summary>
        public static GameObject SpawnLakeSystem(
            Transform parent,
            InlandWaterFootprintPlan.Feature feature,
            CrestLakeWaterBodyPlacementUtility.LakePlacement placement,
            WorldWaterProfile.CrestSplinePreset preset,
            OceanWaveSpectrum spectrum)
        {
            var spec = BuildLakeSpec(feature, placement, preset, spectrum);
            if (!spec.HasValue)
                return null;

            var value = spec.Value;
            return CrestInlandSplineFactory.Build(parent, value.Name, value.Points, value.Settings);
        }

        /// <summary>
        ///     The single definition of a lake root's contents, shared by the spec list and the direct spawn so
        ///     the two cannot drift.
        /// </summary>
        private static CrestInlandWaterReconciler.RootSpec? BuildLakeSpec(
            InlandWaterFootprintPlan.Feature feature,
            CrestLakeWaterBodyPlacementUtility.LakePlacement placement,
            WorldWaterProfile.CrestSplinePreset preset,
            OceanWaveSpectrum spectrum)
        {
            if (feature?.Points == null || feature.Points.Count < 2)
                return null;

            var points = new List<InlandWaterFootprintPlan.Point>(feature.Points.Count);
            for (var i = 0; i < feature.Points.Count; i++)
            {
                var clone = feature.Points[i].Clone();
                clone.SurfaceWorldY = placement.SurfaceWorldY;
                points.Add(clone);
            }

            var stacks = new CrestInlandSplineFactory.SplineStackSettings(
                preset,
                preset.PointFlowVelocity,
                feature.Closed,
                spectrum);
            return new CrestInlandWaterReconciler.RootSpec(
                $"Lake_{placement.StableId}", points, stacks);
        }
    }
}
