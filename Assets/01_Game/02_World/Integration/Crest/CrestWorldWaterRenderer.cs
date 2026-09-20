using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Inland Crest presenter matching the authored lake/river spline stack.
    /// Ocean edges stay on CrestOceanWaterBackend.
    /// </summary>
    [AddComponentMenu("Zombera/World/Crest World Water Renderer")]
    [DisallowMultipleComponent]
    public sealed class CrestWorldWaterRenderer : MonoBehaviour, IWorldWaterRenderer, IWorldWaterProfileBinder
    {
        [SerializeField] private CrestOceanWaterBackend _oceanBackend;
        [SerializeField] private WorldWaterProfile _waterProfile;
        private HydrologyProfile _hydrologyProfile;

        /// <summary>
        ///     Reconciliation counts from the most recent <see cref="SpawnCrestSystems" /> pass, so the depth
        ///     render that follows can be skipped when the water did not change at all.
        /// </summary>
        private int _lastCreatedRoots;
        private int _lastUpdatedRoots;
        private int _lastRemovedRoots;

        /// <summary>
        ///     What the last build did, exposed through <see cref="IWorldWaterRenderer" /> so the pipeline can
        ///     record water numbers without referencing this assembly.
        /// </summary>
        private WorldWaterBuildMetrics _lastMetrics;

        /// <inheritdoc />
        public WorldWaterBuildMetrics LastMetrics => _lastMetrics;

        private void Awake() => ResolveBackends();

        private void OnValidate() => ResolveBackends();

        public IEnumerator BuildSurfaces(
            HydrologyPlan hydrology,
            IReadOnlyList<WaterCrossing> crossings,
            WorldBuildScope scope)
        {
            _ = crossings;
            var overall = System.Diagnostics.Stopwatch.StartNew();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            CrestWaterDiagnostics.Reset();
            _lastCreatedRoots = 0;
            _lastUpdatedRoots = 0;
            _lastRemovedRoots = 0;
            _lastMetrics = default;

            ResolveBackends();
            // NOTE: Clear() is deliberately NOT called here. The reconciler at the end of this method updates
            // the existing roots in place and removes only what the plan no longer wants, so the destroy that
            // used to dominate this stage (measured 190,615 ms) no longer happens on a rebuild at all.
            CrestWaterDiagnostics.Note("clear", 0);
            watch.Restart();
            if (hydrology == null)
                yield break;
            if (_oceanBackend == null)
                throw new InvalidOperationException(
                    "CrestWorldWaterRenderer is bound, but CrestOceanWaterBackend is missing.");

            var seaLevel = ResolveSeaLevel(hydrology);
            var bounds = ResolveDepthBounds(hydrology, scope);
            if (!_oceanBackend.EnsureOceanSimulator(seaLevel, bounds))
                throw new InvalidOperationException(
                    "CrestWorldWaterRenderer could not ensure the Crest ocean simulator.");
            // This block contains one forced OceanDepthCache.PopulateCache, which renders the whole world.
            CrestWaterDiagnostics.Note("ensureSimulator(incl.1 depth render)", watch.ElapsedMilliseconds);
            _lastMetrics.ensureSimulatorMs = watch.ElapsedMilliseconds;
            watch.Restart();

            CrestOceanConfigurator.EnsureFlowAndFoam(_oceanBackend.OceanRenderer, _waterProfile);
            CrestWaterDiagnostics.Note("flowAndFoam", watch.ElapsedMilliseconds);
            watch.Restart();

            var inland = SpawnCrestSystems(hydrology, scope, seaLevel);
            while (inland.MoveNext())
                yield return inland.Current;

            // Skip the final depth render when the water did not change at all. The depth cache is rendered
            // inside EnsureOceanSimulator above, with these same bounds and sea level, and a no-op
            // reconciliation moves neither those nor the terrain - so a second full-map render would only
            // reproduce the cache that is already there. A build that DID change water keeps the refresh.
            var waterChanged = _lastCreatedRoots + _lastUpdatedRoots + _lastRemovedRoots > 0;
            var depthWatch = System.Diagnostics.Stopwatch.StartNew();
            if (waterChanged)
                _oceanBackend.RefreshOceanDepthCache(bounds, seaLevel);
            CrestWaterDiagnostics.Note(
                waterChanged ? "finalDepthRender" : "finalDepthRender(skipped:no-op)",
                depthWatch.ElapsedMilliseconds);
            _lastMetrics.depthRenderMs = depthWatch.ElapsedMilliseconds;

            // Measured over the WHOLE method including Clear. Excluding it made the total read 794 ms against a
            // stage that took 16 062 ms, which hid the only term that mattered - clear was 15 232 ms of it.
            CrestWaterDiagnostics.SetTotal(overall.ElapsedMilliseconds);
            _lastMetrics.totalMs = overall.ElapsedMilliseconds;
            _lastMetrics.minPointSpacingMeters = _waterProfile != null ? _waterProfile.MinPointSpacing : 0f;
            _lastMetrics.maxPointSpacingMeters = _waterProfile != null ? _waterProfile.MaxPointSpacing : 0f;

            // Logged rather than surfaced through an artifact file: the Crest assembly cannot reference the
            // pipeline's diagnostics, and this runs once per water build so the volume is trivial.
            Debug.Log("[CrestWater] inland build " + CrestWaterDiagnostics.Describe());
        }

        private IEnumerator SpawnCrestSystems(HydrologyPlan hydrology, WorldBuildScope scope, float seaLevel)
        {
            var waterBodies = _oceanBackend.EnsureInlandWaterFolder();
            if (waterBodies == null)
                throw new InvalidOperationException("Crest WaterBodies folder could not be created.");
            if (_hydrologyProfile == null)
                throw new InvalidOperationException(
                    "CrestWorldWaterRenderer needs a HydrologyProfile: inland Crest splines are generated " +
                    "from the shared InlandWaterFootprintPlan and cannot fall back to scene-authored widths.");

            // The carve's waterline footprint — not the authored example width — is authoritative.
            // Floored from the hydrology profile so this renderer cannot be the first caller to build an
            // unfloored footprint that the carver would then inherit for the whole run.
            var footprint = hydrology.EnsureFootprintPlan(
                _hydrologyProfile,
                InlandWaterFootprintOptions.FromWater(_waterProfile, _hydrologyProfile));

            // LAKES ARE RECONCILED WITH RIVERS, in one pass. Building lakes straight into the water folder and
            // then reconciling a river-only spec list made every freshly built lake root look unwanted, so
            // reconciliation deleted each one in the same build that created it - a build followed immediately by
            // the single most expensive operation this stage has ever measured.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var specs = CrestRiverSplineBuilder.BuildRiverSpecs(
                hydrology, footprint, scope, _waterProfile,
                CrestOceanConfigurator.ResolveInlandSpectrum(
                    _waterProfile != null ? _waterProfile.RiverSpectrum : null, river: true),
                seaLevel);
            var lakeSpecs = CrestLakeSplineBuilder.BuildLakeSpecs(
                hydrology, footprint, scope, _waterProfile,
                CrestOceanConfigurator.ResolveInlandSpectrum(
                    _waterProfile != null ? _waterProfile.LakeSpectrum : null, river: false),
                seaLevel);
            var lakeSpecCount = lakeSpecs.Count;
            specs.AddRange(lakeSpecs);
            CrestWaterDiagnostics.Note("buildSpecs", watch.ElapsedMilliseconds);
            _lastMetrics.specBuildMs = watch.ElapsedMilliseconds;
            _lastMetrics.specCount = specs.Count;
            _lastMetrics.lakeSpecCount = lakeSpecCount;

            yield return null;
            watch.Restart();

            // RECONCILE, do not rebuild. Destroying the previous build's splines and recreating identical ones
            // was the whole cost of this stage: measured, "destroyed folder with 284 transform(s) in 190615ms"
            // against spawnRivers=728ms. Reconciling updates the existing roots in place, and with the
            // fingerprint gate an unchanged root is not even visited.
            var pointCount = 0;
            for (var i = 0; i < specs.Count; i++)
                pointCount += specs[i].Points?.Count ?? 0;
            var rootCount = CrestInlandWaterReconciler.Reconcile(
                waterBodies, specs, out var created, out var updated, out var unchanged, out var removed);
            CrestWaterDiagnostics.Note("spawnRivers", watch.ElapsedMilliseconds);
            var transformCount = CrestInlandWaterReconciler.CountTransforms(waterBodies);
            _lastCreatedRoots = created;
            _lastUpdatedRoots = updated;
            _lastRemovedRoots = removed;
            _lastMetrics.reconcileMs = watch.ElapsedMilliseconds;
            _lastMetrics.rootCount = rootCount;
            _lastMetrics.pointCount = pointCount;
            _lastMetrics.transformCount = transformCount;
            _lastMetrics.createdRoots = created;
            _lastMetrics.updatedRoots = updated;
            _lastMetrics.unchangedRoots = unchanged;
            _lastMetrics.removedRoots = removed;
            Debug.Log("[CrestWater] reconcile: specs=" + specs.Count + " lakes=" + lakeSpecCount +
                      " roots=" + rootCount +
                      " points=" + pointCount +
                      " created=" + created + " updated=" + updated + " unchanged=" + unchanged +
                      " removed=" + removed +
                      " transforms=" + transformCount +
                      " pointSpacing=" + (_waterProfile != null
                          ? _waterProfile.MinPointSpacing + ".." + _waterProfile.MaxPointSpacing + "m"
                          : "n/a"));
        }

        /// <summary>
        ///     Retires ALL generated inland water.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Deliberately NOT called at the start of a build any more. It used to run first and destroy every
        ///     generated root, which made the stage's cost entirely a delete: measured in the editor log,
        ///     <c>WaterBodies: destroyed folder with 284 transform(s) in 190615ms</c> against
        ///     <c>spawnRivers=728ms</c>, and the same delete on 331 objects had cost 24,649 ms earlier in the
        ///     same session. Nothing about those numbers scales with the work, so the answer was to stop
        ///     deleting: <see cref="CrestInlandWaterReconciler" /> now updates roots in place and removes only
        ///     the ones the plan no longer wants - which on a repeat build is none.
        ///     </para>
        ///     <para>
        ///     Kept for a real teardown (<see cref="TearDown" />), where the whole hierarchy should go.
        ///     </para>
        /// </remarks>
        public void Clear(WorldBuildScope scope)
        {
            _ = scope;
            ResolveBackends();
            _oceanBackend?.ClearInlandWater();
        }

        public void TearDown() => Clear(default);

        public void BindProfile(WorldWaterProfile water, HydrologyProfile hydrology)
        {
            _waterProfile = water;
            _hydrologyProfile = hydrology;
            ResolveBackends();
            _oceanBackend?.BindProfile(water, hydrology);
        }

        private float ResolveSeaLevel(HydrologyPlan hydrology)
        {
            if (_oceanBackend != null && _oceanBackend.HasActiveOcean)
                return _oceanBackend.CurrentSeaLevelWorldY;
            if (hydrology?.WaterClass == null || hydrology.SurfaceWorldY == null)
                return 0f;
            for (var i = 0; i < hydrology.WaterClass.Length; i++)
            {
                if (hydrology.WaterClass[i] == WorldWaterClass.Ocean)
                    return hydrology.SurfaceWorldY[i];
            }

            return 0f;
        }

        private static Rect ResolveDepthBounds(HydrologyPlan hydrology, WorldBuildScope scope)
        {
            if (scope.Kind != WorldBuildScopeKind.FullMap && scope.BoundsXZ.width > 0f && scope.BoundsXZ.height > 0f)
                return scope.BoundsXZ;
            return new Rect(
                hydrology.OriginXZ.x,
                hydrology.OriginXZ.y,
                hydrology.Width * hydrology.CellSizeMeters,
                hydrology.Height * hydrology.CellSizeMeters);
        }

        private void ResolveBackends()
        {
            if (_oceanBackend == null)
            {
                _oceanBackend = GetComponent<CrestOceanWaterBackend>()
                                ?? GetComponentInChildren<CrestOceanWaterBackend>(true);
            }
        }
    }
}
