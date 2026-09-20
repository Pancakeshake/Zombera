using System.Collections.Generic;
using Crest;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Generates direct <c>WaterBodies/River_&lt;id&gt;</c> Crest roots from the shared inland water
    /// footprint: no <c>RiverSystem</c>, <c>Centerlines</c>, clip-mesh or inland <c>WaterBody</c>
    /// wrapper. Controls are already ordered upstream-to-mouth and height-enforced by the
    /// footprint, so a positive flow velocity always pushes water downstream.
    /// </summary>
    public static partial class CrestRiverSplineBuilder
    {
        // Authored Crest river values live on the bound WorldWaterProfile (its RiverPreset); the static
        // RiverDefault is only the fallback when no profile is supplied, and the flow window needs a fallback
        // here because it is not part of the spline preset.
        internal const float DefaultMinimumFlowVelocity = 0.75f;
        internal const float DefaultMaximumFlowVelocity = 4f;

        /// <summary>Optional Crest presentation tuning for spawned river splines.</summary>
        public readonly struct RiverSplineSettings
        {
            /// <summary>Overrides the inland river wave spectrum when set.</summary>
            public readonly OceanWaveSpectrum Spectrum;

            /// <summary>Flow window the authored per-point velocity is clamped into.</summary>
            public readonly float MinimumFlowVelocity;
            public readonly float MaximumFlowVelocity;

            public RiverSplineSettings(
                OceanWaveSpectrum spectrum = null,
                float minimumFlowVelocity = DefaultMinimumFlowVelocity,
                float maximumFlowVelocity = DefaultMaximumFlowVelocity)
            {
                Spectrum = spectrum;
                MinimumFlowVelocity = minimumFlowVelocity;
                MaximumFlowVelocity = maximumFlowVelocity;
            }
        }

        /// <summary>Resolves the river preset from the profile, falling back to the authored defaults.</summary>
        internal static WorldWaterProfile.CrestSplinePreset ResolvePreset(WorldWaterProfile water) =>
            water != null ? water.RiverPreset : WorldWaterProfile.CrestSplinePreset.RiverDefault;

        internal static RiverSplineSettings ResolveSettings(WorldWaterProfile water, OceanWaveSpectrum spectrum) =>
            new(
                spectrum,
                water != null ? water.RiverMinimumFlowSpeedMetersPerSecond : DefaultMinimumFlowVelocity,
                water != null ? water.RiverMaximumFlowSpeedMetersPerSecond : DefaultMaximumFlowVelocity);

        /// <summary>
        ///     The authored per-point flow velocity, clamped into the configured window.
        /// </summary>
        /// <remarks>
        ///     A ZERO-LENGTH window means "not configured", NOT "no flow". <c>new RiverSplineSettings()</c>
        ///     zero-initialises the struct rather than running the constructor with its optional-parameter
        ///     defaults - a C# struct rule, because an all-optional-parameter constructor is not a parameterless
        ///     one - so a caller that default-constructs the settings carries a 0..0 window. Clamping into it
        ///     silently zeroed every point's flow, which is how an authored 2 m/s preset produced motionless
        ///     water. A null profile is a different case again: it resolves to a real 0.75..4 window.
        /// </remarks>
        internal static float ResolvePointFlowVelocity(
            float authoredVelocity,
            in RiverSplineSettings settings)
        {
            var low = Mathf.Min(settings.MinimumFlowVelocity, settings.MaximumFlowVelocity);
            var high = Mathf.Max(settings.MinimumFlowVelocity, settings.MaximumFlowVelocity);
            if (high <= 0f)
                return Mathf.Max(0f, authoredVelocity);
            return Mathf.Clamp(authoredVelocity, low, high);
        }

        /// <summary>
        ///     Spawns one root per logical river, containing one ordered child spline per physical run.
        ///     Returns how many roots were built.
        ///     <para>
        ///     A logical river split by city-pad protection becomes several footprint runs, each with its own
        ///     derived run id while run 0 keeps the source id. This used to look up
        ///     <c>TryGetFeature(river.StableId)</c> once per logical river, which can only ever return ONE
        ///     feature per id - so every run after the first was unreachable and never rendered (measured:
        ///     1,748 m of 18,088 m centreline drawn, and 2 of 12 rivers drawing nothing at all).
        ///     </para>
        /// </summary>
        public static int SpawnRivers(
            Transform parent,
            HydrologyPlan plan,
            InlandWaterFootprintPlan footprint,
            WorldBuildScope scope,
            WorldWaterProfile water,
            OceanWaveSpectrum spectrum,
            float seaLevelWorldY,
            List<GameObject> roots = null)
        {
            if (parent == null || plan?.Rivers == null || footprint == null)
                return 0;

            var settings = ResolveSettings(water, spectrum);
            var preset = ResolvePreset(water);
            var spawned = 0;
            for (var i = 0; i < plan.Rivers.Length; i++)
            {
                var river = plan.Rivers[i];
                if (river == null)
                    continue;

                var root = SpawnLogicalRiver(
                    parent, footprint, river, preset, settings, seaLevelWorldY, scope);
                if (root == null)
                    continue;

                spawned++;
                roots?.Add(root);
            }

            return spawned;
        }

        /// <summary>
        ///     Builds one logical river root with a child spline per valid run. Returns null — with a
        ///     diagnostic naming the river and the reason — when no run is renderable, so an empty logical
        ///     root is never created.
        /// </summary>
        private static GameObject SpawnLogicalRiver(
            Transform parent,
            InlandWaterFootprintPlan footprint,
            RiverPolyline river,
            WorldWaterProfile.CrestSplinePreset preset,
            RiverSplineSettings settings,
            float seaLevelWorldY,
            WorldBuildScope scope)
        {
            if (!footprint.TryGetRiverRuns(river.StableId, out var runs) || runs == null || runs.Count == 0)
            {
                Debug.LogWarning(
                    "[CrestRiverSplineBuilder] omitted river " + river.StableId +
                    ": the footprint holds no run for it (fully filtered, or not a river run).");
                return null;
            }

            var container = new GameObject($"River_{river.StableId}");
            container.transform.SetParent(parent, false);
            var built = 0;
            var ordered = OrderRunsByIndex(runs);
            for (var i = 0; i < ordered.Count; i++)
            {
                var run = ordered[i];
                if (!IsFeatureInScope(run, scope))
                {
                    Debug.LogWarning(
                        "[CrestRiverSplineBuilder] omitted run " + run.StableId + " of river " +
                        river.StableId + ": outside the build scope.");
                    continue;
                }

                var child = SpawnRiverSystem(
                    container.transform,
                    run,
                    river,
                    preset,
                    settings,
                    seaLevelWorldY,
                    $"Run_{run.RunIndex:00}_{run.StableId}");
                if (child == null)
                {
                    Debug.LogWarning(
                        "[CrestRiverSplineBuilder] omitted run " + run.StableId + " of river " +
                        river.StableId + ": the run has fewer than two usable points.");
                    continue;
                }

                built++;
            }

            if (built > 0)
                return container;

            Debug.LogWarning(
                "[CrestRiverSplineBuilder] omitted river " + river.StableId +
                ": all " + runs.Count + " of its runs were unrenderable.");
            Object.DestroyImmediate(container);
            return null;
        }

        /// <summary>
        ///     Runs in upstream-to-mouth order. Sorted by the footprint's own <c>RunIndex</c> rather than
        ///     trusting insertion order, so the child order cannot drift with candidate acceptance order.
        /// </summary>
        private static List<InlandWaterFootprintPlan.Feature> OrderRunsByIndex(
            List<InlandWaterFootprintPlan.Feature> runs)
        {
            var ordered = new List<InlandWaterFootprintPlan.Feature>(runs);
            ordered.Sort((a, b) => a.RunIndex.CompareTo(b.RunIndex));
            return ordered;
        }

        /// <summary>Builds a single river root from a footprint feature.</summary>
        public static GameObject SpawnRiverSystem(
            Transform parent,
            InlandWaterFootprintPlan.Feature feature,
            RiverPolyline river,
            WorldWaterProfile.CrestSplinePreset preset,
            RiverSplineSettings settings,
            float seaLevelWorldY,
            string nameOverride = null)
        {
            if (feature?.Points == null || feature.Points.Count < 2)
                return null;

            var positions = BuildOrderedPositions(feature, river, seaLevelWorldY);
            var stacks = new CrestInlandSplineFactory.SplineStackSettings(
                preset,
                ResolvePointFlowVelocity(preset.PointFlowVelocity, settings),
                feature.Closed,
                settings.Spectrum,
                // ONE authored width: the multiplier is 1 at every control, so radius * multiplier reproduces the
                // preset radius exactly along the whole course, mouth included. The carve is held to the same
                // single width, so the ribbon cannot spread over undug ground.
                uniformSplineRadius: true);

            var root = CrestInlandSplineFactory.Build(
                parent,
                string.IsNullOrEmpty(nameOverride) ? $"River_{feature.StableId}" : nameOverride,
                positions,
                stacks);
            return root;
        }

        /// <summary>
        /// Applies the ocean mouth to the actual rendered sea level and keeps the sampled free
        /// surface non-increasing downstream. Falls back to the previous point (never literal zero)
        /// when the preserved surface is unavailable.
        /// </summary>
        internal static List<InlandWaterFootprintPlan.Point> BuildOrderedPositions(
            InlandWaterFootprintPlan.Feature feature,
            RiverPolyline river,
            float seaLevelWorldY)
        {
            var points = new List<InlandWaterFootprintPlan.Point>(feature.Points.Count);
            for (var i = 0; i < feature.Points.Count; i++)
            {
                var clone = feature.Points[i].Clone();
                if (float.IsNaN(clone.SurfaceWorldY) || float.IsInfinity(clone.SurfaceWorldY))
                    clone.SurfaceWorldY = points.Count > 0 ? points[points.Count - 1].SurfaceWorldY : seaLevelWorldY;
                points.Add(clone);
            }

            if (river != null && river.HasOceanMouth && IsMouthRun(feature))
                points[points.Count - 1].SurfaceWorldY = seaLevelWorldY;
            for (var i = points.Count - 2; i >= 0; i--)
                points[i].SurfaceWorldY = Mathf.Max(points[i].SurfaceWorldY, points[i + 1].SurfaceWorldY);

            return points;
        }

        /// <summary>
        ///     True when this run is the downstream-most run of its logical river, i.e. the one that actually
        ///     reaches the sea.
        ///     <para>
        ///     Only that run may be clamped to sea level. A pad-split river's earlier runs end at a protected
        ///     boundary inland, and dragging their last control down to the ocean would slope the whole
        ///     reach into the ground. A feature that is not a split run (a lake, or a single-run river)
        ///     reports <c>RunCount</c> 0 and keeps the previous behaviour.
        ///     </para>
        /// </summary>
        public static bool IsMouthRun(InlandWaterFootprintPlan.Feature feature)
        {
            if (feature == null || !feature.IsRiverRun || feature.RunCount <= 0)
                return true;
            return feature.RunIndex == feature.RunCount - 1;
        }

        internal static bool IsFeatureInScope(
            InlandWaterFootprintPlan.Feature feature,
            WorldBuildScope scope)
        {
            if (feature?.Points == null || feature.Points.Count == 0)
                return false;
            return HydrologySurfaceScopeUtility.IntersectsPolyline(
                scope,
                CrestInlandSplineFactory.BuildScopePolyline(feature.Points),
                CrestInlandSplineFactory.ResolveMaxHalfWidth(feature.Points));
        }

        /// <summary>True when a river polyline reaches the build scope (used before the plan exists).</summary>
        public static bool IsRiverInScope(RiverPolyline river, WorldBuildScope scope)
        {
            if (river?.PointsXZ == null || river.PointsXZ.Length == 0)
                return false;
            return HydrologySurfaceScopeUtility.IntersectsPolyline(
                scope,
                river.PointsXZ,
                HydrologyPolylineSampler.ResolveMaxWidthMeters(river) * 0.5f);
        }
    }
}
