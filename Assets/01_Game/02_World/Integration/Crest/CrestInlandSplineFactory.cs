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
            // Build the whole hierarchy INACTIVE, then enable once. Crest rebuilds its spline input data on
            // every change while a spline is active, so adding points to a live root pays that rebuild per
            // point. Measured on this project: creating 283 spline transforms took 197,574 ms, while rendering a
            // full-map depth pass in the SAME stage took 144 ms - a 1,400x gap that object count alone cannot
            // explain. One activation at the end pays the rebuild once.
            root.SetActive(false);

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

            var fingerprint = root.AddComponent<CrestWaterRootFingerprint>();

            CrestOceanConfigurator.EnableEditModeLodInput(heightInput);
            CrestOceanConfigurator.EnableEditModeLodInput(flowInput);
            CrestOceanConfigurator.EnableEditModeLodInput(waves);

            // Activate BEFORE the single UpdateSpline. Crest resolves a spline's points with
            // GetComponentsInChildren<SplinePoint>(includeInactive: false), so an UpdateSpline issued while the
            // root is still inactive builds nothing and leaves the input's mesh null. Building the hierarchy
            // inactive is still right - it stops AddPoint's transform writes from notifying per point - it just
            // has to be followed by activation and then the one explicit rebuild.
            root.SetActive(true);

            // Clearing hasChanged before rebuilding keeps the editor's SplinePoint.Update from firing one
            // OnSplineChange per point on the next editor tick, which would rebuild the mesh once per point.
            ClearPointChangeFlags(root.transform);
            spline.UpdateSpline();
            fingerprint.Store(CrestWaterFingerprints.Compute(name, points, settings));
            return root;
        }

        /// <summary>
        ///     Brings an EXISTING root and its point children up to date with <paramref name="points" />, and
        ///     creates whatever does not exist yet.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     This exists because destroying and rebuilding the generated water every build is what made the
        ///     water stage take minutes. Measured in the editor log: <c>WaterBodies: destroyed folder with 284
        ///     transform(s) in 190615ms</c> against <c>spawnRivers=728ms</c> - deleting the previous build's
        ///     water cost 260x more than building the new water, and the same destroy on 331 objects had cost
        ///     only 24,649 ms earlier in the session. The cost is not proportional to the object count, so it is
        ///     not per-object work in our code: it is the editor bookkeeping <c>DestroyImmediate</c> forces when
        ///     it mutates the scene.
        ///     </para>
        ///     <para>
        ///     Updating in place performs NO scene mutation when the plan has not changed, and since the
        ///     fingerprint gate landed in <see cref="CrestInlandWaterReconciler" /> an unchanged root is not even
        ///     offered to this method - so a repeat build costs zero transform writes instead of a
        ///     destroy-and-recreate cycle. Points are matched by index, which is stable because the footprint
        ///     orders controls deterministically.
        ///     </para>
        /// </remarks>
        internal static GameObject Update(
            GameObject root,
            Transform parent,
            string name,
            IReadOnlyList<InlandWaterFootprintPlan.Point> points,
            in SplineStackSettings settings)
        {
            if (points == null || points.Count < 2)
                return root;

            if (root == null)
                return Build(parent, name, points, settings);

            var spline = root.GetComponent<Spline>();
            if (spline == null)
            {
                // Wrong shape (an older topology, or something else took the name). Replace it rather than
                // updating a spline that is not ours.
                var stale = root;
                DestroyInstance(stale);
                return Build(parent, name, points, settings);
            }

            // The root must stay ACTIVE across this update. Deactivating it looks like the same win Build gets,
            // but on an ALREADY-LIVE root it is actively harmful:
            //  * SplinePoint.OnDisable notifies every IReceiveSplineChangeMessages on the root once PER POINT
            //    (editor-only), so 283 points fire ~850 OnSplineChange -> CreateOrUpdateSplineMesh calls, each
            //    rebuilding against a half-deactivated hierarchy;
            //  * the UpdateSpline below would then resolve ZERO points, because Crest builds its mesh with
            //    GetComponentsInChildren<SplinePoint>(includeInactive: false) - so _splineMesh would be nulled
            //    and Awake, the only other caller of CreateOrUpdateSplineMesh, never runs again on a live root.
            // The per-point editor notifications are suppressed by clearing transform.hasChanged instead, and the
            // single explicit UpdateSpline below pays for exactly one mesh rebuild.
            if (!root.activeSelf)
                root.SetActive(true);

            spline._closed = settings.Closed;
            spline.Radius = settings.SplineRadius;
            spline.Subdivisions = settings.SplineSubdivisions;
            ApplyHeightAndWaveSettings(root, settings);

            // Reuse existing point children; add or remove only the difference.
            var existing = CollectPointChildren(root.transform);
            for (var i = 0; i < points.Count; i++)
            {
                if (i < existing.Count)
                    ApplyPoint(existing[i], points[i], settings);
                else
                    AddPoint(root.transform, points[i], settings);
            }

            for (var i = existing.Count - 1; i >= points.Count; i--)
                DestroyInstance(existing[i].gameObject);

            ClearPointChangeFlags(root.transform);
            spline.UpdateSpline();
            StoreFingerprint(root, name, points, settings);
            return root;
        }

        /// <summary>
        ///     Clears <c>transform.hasChanged</c> on every child so the editor's <c>SplinePoint.Update</c> does not
        ///     fire one <c>OnSplineChange</c> per point on the next editor tick. The single explicit
        ///     <c>UpdateSpline</c> that follows is what rebuilds the spline mesh.
        /// </summary>
        private static void ClearPointChangeFlags(Transform root)
        {
            for (var i = 0; i < root.childCount; i++)
                root.GetChild(i).hasChanged = false;
        }

        /// <summary>
        ///     Records exactly what the root now contains, so a later reconcile can skip it when nothing changed.
        /// </summary>
        private static void StoreFingerprint(
            GameObject root,
            string name,
            IReadOnlyList<InlandWaterFootprintPlan.Point> points,
            in SplineStackSettings settings)
        {
            // A root built before the fingerprint existed (or by an older scheme) simply gains the component here.
            var fingerprint = root.GetComponent<CrestWaterRootFingerprint>();
            if (fingerprint == null)
                fingerprint = root.AddComponent<CrestWaterRootFingerprint>();
            fingerprint.Store(CrestWaterFingerprints.Compute(name, points, settings));
        }

        /// <summary>Point children of a root, in sibling order (which is spline order).</summary>
        private static List<Transform> CollectPointChildren(Transform root)
        {
            var result = new List<Transform>(root.childCount);
            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (child.GetComponent<SplinePoint>() != null)
                    result.Add(child);
            }

            return result;
        }

        /// <summary>Rewrites one existing point in place. Creates no objects.</summary>
        private static void ApplyPoint(
            Transform point,
            InlandWaterFootprintPlan.Point source,
            in SplineStackSettings settings)
        {
            point.position = new Vector3(source.CenterXZ.x, source.SurfaceWorldY, source.CenterXZ.y);

            var data = point.GetComponent<SplinePointData>();
            if (data != null)
            {
                data.RadiusMultiplier = settings.UniformSplineRadius
                    ? 1f
                    : InlandWaterFootprintPlan.ResolveRadiusMultiplier(
                        source.TargetWetWidthMeters, settings.SplineRadius);
            }

            var flow = point.GetComponent<SplinePointDataFlow>();
            if (flow != null)
                flow.FlowVelocity = settings.PointFlowVelocity;

            var waves = point.GetComponent<SplinePointDataWaves>();
            if (waves != null)
                waves.Weight = settings.PointWaveWeight;
        }

        /// <summary>Re-applies the stack-level height input and wave settings to an existing root.</summary>
        private static void ApplyHeightAndWaveSettings(GameObject root, in SplineStackSettings settings)
        {
            var heightInput = root.GetComponent<RegisterHeightInput>();
            if (heightInput != null)
            {
                heightInput.OverrideSplineSettings = true;
                heightInput.Radius = settings.HeightRadius;
                heightInput.Subdivisions = settings.HeightSubdivisions;
            }

            var waves = root.GetComponent<ShapeFFT>();
            if (waves != null)
            {
                waves._blendMode = ShapeWaves.ShapeBlendMode.Blend;
                waves._weight = 1f;
                waves._resolution = settings.WaveResolution;
                waves._windTurbulence = settings.WaveTurbulence;
                if (settings.Spectrum != null)
                    waves._spectrum = settings.Spectrum;
            }
        }

        private static void DestroyInstance(GameObject instance)
        {
            if (instance == null)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(instance);
            else
                UnityEngine.Object.DestroyImmediate(instance);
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
