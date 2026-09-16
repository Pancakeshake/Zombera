using System.Collections.Generic;
using Crest;
using Crest.Spline;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Builds the authored Crest inland root stack directly under a folder:
    /// an open, centred <see cref="Spline"/>, <see cref="RegisterHeightInput"/>,
    /// <see cref="RegisterFlowInput"/> and <see cref="ShapeFFT"/>, plus one
    /// <see cref="SplinePoint"/> child per footprint control point carrying
    /// <see cref="SplinePointData"/>, <see cref="SplinePointDataWaves"/> and
    /// <see cref="SplinePointDataFlow"/>.
    /// <para>
    /// Every setting comes from <see cref="WorldWaterProfile"/> so runtime generation never
    /// depends on the development scene, and the width comes from the shared footprint so the
    /// ribbon and the carved hole cannot disagree.
    /// </para>
    /// </summary>
    internal static class CrestInlandSplineFactory
    {
        internal const string SplinePointName = "SplinePoint";

        /// <summary>One named Crest spline preset, resolved from the water profile.</summary>
        internal readonly struct SplineStackSettings
        {
            public readonly float SplineRadius;
            public readonly int SplineSubdivisions;
            public readonly float HeightRadius;
            public readonly int HeightSubdivisions;
            public readonly int WaveResolution;
            public readonly float WaveTurbulence;
            public readonly float PointWaveWeight;
            public readonly float PointFlowVelocity;
            public readonly bool Closed;
            public readonly OceanWaveSpectrum Spectrum;

            /// <summary>
            ///     Overrides the preset's spline radius for this stack, in metres; 0 keeps the preset's.
            ///     <para>
            ///     Currently unused by rivers: the radius is a WIDTH (the water surface Y is a level constant),
            ///     so it is authored once per water profile and RadiusMultiplier scales each point against it.
            ///     Kept for callers that need a one-off radius without a second preset.
            ///     </para>
            /// </summary>
            public readonly float SplineRadiusOverrideMeters;

            /// <summary>
            ///     Forces every spline point's <c>RadiusMultiplier</c> to 1, so the spline's own
            ///     <see cref="SplineRadius"/> IS the rendered width.
            ///     <para>
            ///     Rivers use this: one authored width per water profile, uniform along the river, with the root
            ///     radius as the single source of truth. The alternative (multiplier = footprintWidth / radius)
            ///     pins <c>radius * multiplier</c> to the per-point footprint width, which makes the authored
            ///     radius inert and lets a river's width vary from 7 m at a headwater to 108 m at its mouth.
            ///     </para>
            ///     <para>
            ///     WARNING: with this set, the plan's footprint width must MATCH the radius or the water no
            ///     longer sits in its bed - a 40 m ribbon over an 8 m trench spreads across undug ground and the
            ///     rising banks bury it. See HydrologyProfile.minRiverWidthMeters.
            ///     </para>
            /// </summary>
            public readonly bool UniformSplineRadius;

            public SplineStackSettings(
                WorldWaterProfile.CrestSplinePreset preset,
                float pointFlowVelocity,
                bool closed,
                OceanWaveSpectrum spectrum,
                float splineRadiusOverrideMeters = 0f,
                bool uniformSplineRadius = false)
            {
                SplineRadius = splineRadiusOverrideMeters > 0f
                    ? Mathf.Max(0.01f, splineRadiusOverrideMeters)
                    : Mathf.Max(0.01f, preset.SplineRadius);
                SplineSubdivisions = Mathf.Max(1, preset.SplineSubdivisions);
                // HEIGHT RADIUS IS A WIDTH TOO - it decides how far from the spine the river's level surface is
                // carried. The preset's authored relationship to the spline radius is honoured, scaled with it so
                // an override keeps the two in proportion.
                var scale = preset.SplineRadius > 0.01f ? SplineRadius / preset.SplineRadius : 1f;
                HeightRadius = Mathf.Max(0f, preset.HeightRadius) * scale;
                HeightSubdivisions = Mathf.Max(1, preset.HeightSubdivisions);
                WaveResolution = Mathf.Max(1, preset.WaveResolution);
                WaveTurbulence = Mathf.Clamp01(preset.WaveTurbulence);
                PointWaveWeight = Mathf.Max(0f, preset.PointWaveWeight);
                PointFlowVelocity = Mathf.Max(0f, pointFlowVelocity);
                Closed = closed;
                Spectrum = spectrum;
                SplineRadiusOverrideMeters = splineRadiusOverrideMeters;
                UniformSplineRadius = uniformSplineRadius;
            }
        }

        internal static GameObject Build(
            Transform parent,
            string name,
            IReadOnlyList<InlandWaterFootprintPlan.Point> points,
            in SplineStackSettings settings)
        {
            if (parent == null || points == null || points.Count < 2)
                return null;

            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            var spline = root.AddComponent<Spline>();
            spline._offset = Spline.Offset.Center;
            spline._closed = settings.Closed;
            spline.Radius = settings.SplineRadius;
            spline.Subdivisions = settings.SplineSubdivisions;

            var heightInput = root.AddComponent<RegisterHeightInput>();
            heightInput.OverrideSplineSettings = true;
            heightInput.Radius = settings.HeightRadius;
            heightInput.Subdivisions = settings.HeightSubdivisions;
            var flowInput = root.AddComponent<RegisterFlowInput>();
            var waves = root.AddComponent<ShapeFFT>();
            waves._blendMode = ShapeWaves.ShapeBlendMode.Blend;
            waves._weight = 1f;
            waves._resolution = settings.WaveResolution;
            waves._windTurbulence = settings.WaveTurbulence;
            if (settings.Spectrum != null)
                waves._spectrum = settings.Spectrum;

            for (var i = 0; i < points.Count; i++)
                AddPoint(root.transform, points[i], settings);

            spline.UpdateSpline();
            CrestOceanConfigurator.EnableEditModeLodInput(heightInput);
            CrestOceanConfigurator.EnableEditModeLodInput(flowInput);
            CrestOceanConfigurator.EnableEditModeLodInput(waves);
            return root;
        }

        /// <summary>Adds one authored spline point; the radius multiplier is derived from the footprint width.</summary>
        private static void AddPoint(
            Transform parent,
            InlandWaterFootprintPlan.Point point,
            in SplineStackSettings settings)
        {
            var instance = new GameObject(SplinePointName);
            instance.transform.SetParent(parent, false);
            instance.transform.position = new Vector3(
                point.CenterXZ.x, point.SurfaceWorldY, point.CenterXZ.y);
            instance.AddComponent<SplinePoint>();
            instance.AddComponent<SplinePointData>().RadiusMultiplier = settings.UniformSplineRadius
                ? 1f
                : InlandWaterFootprintPlan.ResolveRadiusMultiplier(
                    point.TargetWetWidthMeters, settings.SplineRadius);
            instance.AddComponent<SplinePointDataFlow>().FlowVelocity = settings.PointFlowVelocity;
            instance.AddComponent<SplinePointDataWaves>().Weight = settings.PointWaveWeight;
        }

        /// <summary>Copies footprint centres into the flat XZ array scope helpers expect.</summary>
        internal static Vector2[] BuildScopePolyline(IReadOnlyList<InlandWaterFootprintPlan.Point> points)
        {
            var polyline = new Vector2[points.Count];
            for (var i = 0; i < points.Count; i++)
                polyline[i] = points[i].CenterXZ;
            return polyline;
        }

        internal static float ResolveMaxHalfWidth(IReadOnlyList<InlandWaterFootprintPlan.Point> points)
        {
            var max = 0.5f;
            for (var i = 0; i < points.Count; i++)
                max = Mathf.Max(max, points[i].TargetWetHalfWidthMeters);
            return max;
        }
    }
}
