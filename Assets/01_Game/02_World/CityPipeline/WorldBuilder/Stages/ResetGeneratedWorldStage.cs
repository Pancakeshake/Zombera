using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.State;

namespace Zombera.World.CityPipeline.WorldBuilder.Stages
{
    /// <summary>Clears scoped generated content according to <see cref="WorldResetMode"/>.</summary>
    public sealed class ResetGeneratedWorldStage : WorldBuildStageBase
    {
        private const string TerrainGridRootName = "WorldTerrainGrid";
        /// <summary>Retired mesh-water root; Crest owns water now. Sweep leftovers on reset.</summary>
        private const string LegacyHydrologySurfacesRootName = "HydrologySurfaces";
        /// <summary>
        ///     Retired editor viz root for city site footprints (ScatterSiteFill meshes).
        ///     Spawn code removed; sweep leftovers on reset.
        /// </summary>
        private const string LegacyCityScatterFootprintsRootName = "CityScatterFootprints";
        private readonly List<WorldTileCoord> _tiles = new(64);

        /// <summary>Per-call timings for the bound-content teardown, reported in the reset breakdown.</summary>
        private readonly StringBuilder _boundTiming = new(96);

        public ResetGeneratedWorldStage() : base(WorldBuildStageId.ResetGeneratedWorld)
        {
        }

        public override IEnumerator Execute(WorldBuildContext context)
        {
            if (context == null)
                throw new WorldBuildStageException(Descriptor.Id, "Context is null.");

            context.Cancellation.ThrowIfRequested();
            var mode = context.Options != null ? context.Options.ResetMode : WorldResetMode.ContentOnly;
            context.Progress?.Report(Descriptor.Id, 0.05f, $"Reset ({mode})");

            // Timing checkpoints. This stage costs ~9.6 s when a world is loaded and ~0.1 s when it is not,
            // which is ~40% of a coast iteration, so WHICH block dominates has to be measured rather than
            // guessed. Logged as a Warning so the job-status console capture picks it up.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            _boundTiming.Clear();
            PublishWorldStateReset(context, mode);
            var msState = watch.ElapsedMilliseconds;

            var catalog = context.WorldBuilder?.TileCatalog;
            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, _tiles);

            if (catalog != null)
            {
                for (var i = 0; i < _tiles.Count; i++)
                    catalog.Invalidate(_tiles[i]);
            }

            yield return null;
            context.Cancellation.ThrowIfRequested();

            ClearBoundContent(context, mode, _boundTiming);
            RegionalSiteScene.Clear(context);

            // These two are ALSO inside the boundContent window but were not timed, which would make a slow
            // sample unreadable: boundContent could read 20 s while all four ClearBoundContent calls read ~0 ms.
            // DestroyLegacyCityScatterFootprints in particular scans the scene for orphans, so its cost depends
            // on what the scene happens to contain.
            var legacyWatch = System.Diagnostics.Stopwatch.StartNew();
            DestroyLegacyHydrologySurfaces(context.WorldBuilder);
            _boundTiming.Append(" legacyHydro=").Append(legacyWatch.ElapsedMilliseconds).Append("ms");
            legacyWatch.Restart();

            DestroyLegacyCityScatterFootprints(context.WorldBuilder);
            _boundTiming.Append(" legacyScatter=").Append(legacyWatch.ElapsedMilliseconds).Append("ms");

            var msBound = watch.ElapsedMilliseconds;

            if (mode == WorldResetMode.ContentOnly)
            {
                ResetSurfaces(context, catalog);
                ClearTunnelHoles(context, catalog);
            }

            ClearArtifacts(context.Artifacts, mode);
            TunnelRuntimeRegistry.Clear();
            MountainTunnelBuildCache.Clear();
            context.WorldBuilder?.ClearSessionCityPlan();
            // AlignLayout may bind a scatter override without ApplyCitySitePlan ownership.
            context.CityBuilder?.ClearSessionRegionOverride();
            context.CityBuilder?.ClearAllGeneratedCityContent();
            context.CityBuilder?.InvalidatePlacementGrid();
            var msContent = watch.ElapsedMilliseconds;

            if (mode == WorldResetMode.TerrainAndContent)
                DestroyAllocatedTerrains(context.WorldBuilder, catalog, _tiles);
            var msTerrains = watch.ElapsedMilliseconds;

            // Drop the previous build's NavMesh with the terrain it was built from. Nothing was clearing it:
            // RemoveAllTiles only ran from OnDisable, which does not fire in edit mode, and because the
            // service's per-tile records are non-serialized a domain reload orphans the native instances
            // outright - so each build STACKED a NavMesh on the leftovers. Cleared here (not only at bake
            // time) so a run that dies before QueueNavMesh still cannot poison the next one.
            // No-op at runtime: the hook is registered editor-only.
            Zombera.Systems.TunnelNavMeshBakeHooks.ClearBakedNavMesh?.Invoke();

            var reset = context.WorldBuilder?.ResetScope(context.Scope, mode);
            if (reset != null)
            {
                while (reset.MoveNext())
                    yield return reset.Current;
            }

            var msScope = watch.ElapsedMilliseconds;
            Debug.LogWarning(
                "[ResetGeneratedWorld] breakdown ms: worldState=" + msState +
                " boundContent=" + (msBound - msState) +
                " artifactsContent=" + (msContent - msBound) +
                " destroyTerrains=" + (msTerrains - msContent) +
                " resetScope=" + (msScope - msTerrains) +
                " total=" + msScope + " tiles=" + _tiles.Count + " mode=" + mode +
                " | bound: " + _boundTiming);

            context.Progress?.Report(Descriptor.Id, 1f, $"Reset complete ({_tiles.Count} tiles)");
        }

        private void PublishWorldStateReset(WorldBuildContext context, WorldResetMode mode)
        {
            if (WorldStateStageCaptureUtility.TryGetActiveStage(context, Descriptor.Id, out var stage))
                stage.ClearGeneratedDomains(mode);
        }

        /// <summary>
        ///     Tears down everything bound to the world builder. Timed per call because this block is bimodal -
        ///     measured across 100 resets it is either ~20 ms or 1.6-26 s, and in the slow cases it IS the whole
        ///     reset (destroyTerrains never exceeded 134 ms and is not the problem) - so WHICH of these four is
        ///     responsible has to be measured rather than guessed.
        /// </summary>
        private static void ClearBoundContent(
            WorldBuildContext context,
            WorldResetMode mode,
            StringBuilder timing)
        {
            var builder = context.WorldBuilder;
            if (builder == null)
                return;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            if (mode == WorldResetMode.TerrainAndContent)
            {
                // The water teardown is SKIPPED when this run will reach BuildOceanSurfaces, because that stage
                // clears and rebuilds the water itself - measured: destroying the generated Crest water costs
                // 1.6-19.5 s, so paying it twice per run is the single largest avoidable cost in the pipeline.
                // The reset still clears everything else; nothing is left stale, because BuildOceanSurfaces calls
                // Clear + DestroyOceanInstance before it rebuilds.
                var deferWater = context.Options != null && context.Options.DeferWaterTeardownToWaterStages;
                if (deferWater)
                {
                    timing.Append("waterDeferred ");
                }
                else
                {
                    // OCEAN FIRST when it does run: TearDownOcean destroys the entire Crest ocean root in one
                    // call, and the inland water folder is a CHILD of that root, so the inland clear would then
                    // find a null root and return immediately.
                    builder.OceanWaterRenderer?.TearDownOcean();
                    timing.Append("ocean=").Append(watch.ElapsedMilliseconds).Append("ms ");
                    watch.Restart();

                    builder.WaterRenderer?.TearDown();
                    timing.Append("inlandWater=").Append(watch.ElapsedMilliseconds).Append("ms ");
                    watch.Restart();
                }
            }
            else
            {
                builder.WaterRenderer?.Clear(context.Scope);
                builder.OceanWaterRenderer?.ClearOcean(context.Scope);
                timing.Append("waterClear=").Append(watch.ElapsedMilliseconds).Append("ms ");
                watch.Restart();
            }

            builder.NaturePlacer?.Clear(context.Scope);
            timing.Append("nature=").Append(watch.ElapsedMilliseconds).Append("ms ");
            watch.Restart();

            builder.PoiSink?.Clear(context.Scope);
            timing.Append("poi=").Append(watch.ElapsedMilliseconds).Append("ms");
        }

        /// <summary>
        /// Removes retired mesh-water roots left from pre-Crest hydrology. No live code
        /// creates these anymore; they only persist as scene orphans after reset.
        /// </summary>
        private static void DestroyLegacyHydrologySurfaces(WorldBuilderService service)
        {
            DestroyLegacyNamedRoots(service, LegacyHydrologySurfacesRootName);
        }

        /// <summary>
        /// Removes retired CityScatterFootprints / ScatterSiteFill editor viz left from
        /// WorldBiomeScatterMarkerService. No live code creates these anymore.
        /// </summary>
        private static void DestroyLegacyCityScatterFootprints(WorldBuilderService service)
        {
            DestroyLegacyNamedRoots(service, LegacyCityScatterFootprintsRootName);
            DestroyOrphanScatterSiteFills();
        }

        private static void DestroyOrphanScatterSiteFills()
        {
            const string fillName = "ScatterSiteFill";
            var destroyed = 0;
            var transforms = Object.FindObjectsByType<Transform>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (t == null || t.name != fillName)
                    continue;

                // Prefer destroying the Site_XX parent so empty site shells don't linger.
                var target = t.parent != null && t.parent.name.StartsWith("Site_")
                    ? t.parent.gameObject
                    : t.gameObject;
                DestroyHierarchy(target);
                destroyed++;
            }

            if (destroyed > 0)
            {
                Debug.Log(
                    "[ResetGeneratedWorldStage] Destroyed orphan " +
                    fillName + " hierarchies=" + destroyed + ".");
            }
        }

        private static void DestroyLegacyNamedRoots(WorldBuilderService service, string rootName)
        {
            var destroyed = 0;
            if (service != null)
            {
                var rooted = service.transform.Find(rootName);
                if (rooted != null)
                {
                    DestroyHierarchy(rooted.gameObject);
                    destroyed++;
                }
            }

            var transforms = Object.FindObjectsByType<Transform>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (t == null || t.name != rootName)
                    continue;
                if (service != null && t.IsChildOf(service.transform))
                    continue;

                DestroyHierarchy(t.gameObject);
                destroyed++;
            }

            if (destroyed > 0)
            {
                Debug.Log(
                    "[ResetGeneratedWorldStage] Destroyed legacy " +
                    rootName + " roots=" + destroyed + ".");
            }
        }

        private static void ResetSurfaces(WorldBuildContext context, WorldTileCatalog catalog)
        {
            if (catalog == null) return;
            var backend = context.WorldBuilder?.SurfacePainter?.SyncBackend;
            if (backend == null) return;

            var tiles = new List<WorldTileCoord>(64);
            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, tiles);
            for (var i = 0; i < tiles.Count; i++)
            {
                if (!catalog.TryGetTile(tiles[i], out var info) ||
                    !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain))
                    continue;

                var data = terrain.terrainData;
                backend.ResetToBase(
                    terrain,
                    new RectInt(0, 0, data.alphamapWidth, data.alphamapHeight),
                    0);
            }
        }

        private static void ClearTunnelHoles(WorldBuildContext context, WorldTileCatalog catalog)
        {
            if (catalog == null)
                return;

            var tiles = new List<WorldTileCoord>(64);
            WorldBuildScopeUtility.CollectTiles(context.Scope, context.Session, tiles);
            TunnelTerrainHoleApplicator.ClearHolesOnScopedTerrains(tiles, catalog);
        }

        /// <summary>
        ///     Drops every generated artifact, exactly as a full build does, WITHOUT destroying terrains.
        ///     <para>
        ///     A live re-run must do this for the same reason a build does: stages downstream read artifacts that
        ///     an earlier stage may not have produced yet, and they behave differently on null than on stale data.
        ///     The concrete case that made this necessary: <c>WorldTerrainQueryService.SampleBuildability</c>
        ///     documents itself as "provisional site pick (pre-biomes): treat unknown as buildable" and returns
        ///     1.0 when biomes are null. In a build, ReserveCityPads therefore scores every site as fully
        ///     buildable; a re-run that kept the previous run's biomes scored them with real buildability, placed
        ///     its pads elsewhere, and diverged from the build by 1.75 million on the terrain checksum - and did
        ///     so non-deterministically, because which biomes survived depended on which ranges had run before.
        ///     </para>
        /// </summary>
        public static void ClearArtifactsForReplay(WorldBuildArtifacts artifacts, WorldResetMode mode) =>
            ClearArtifacts(artifacts, mode);

        private static void ClearArtifacts(WorldBuildArtifacts artifacts, WorldResetMode mode)
        {
            if (artifacts == null) return;
            artifacts.SetLandforms(null);
            artifacts.SetOrogen(null);
            artifacts.SetHydrology(null);
            artifacts.SetBiomes(null);
            artifacts.SetSites(null);
            artifacts.SetCityPads(null);
            artifacts.SetRoads(null);
            artifacts.SetCrossings(null);
            artifacts.SetTunnels(null);
            artifacts.SetCityGeneratedRoads(null);
            if (mode == WorldResetMode.TerrainAndContent)
                artifacts.SetPlan(null);
        }

        private static void DestroyAllocatedTerrains(
            WorldBuilderService service,
            WorldTileCatalog catalog,
            List<WorldTileCoord> tiles)
        {
            var destroyed = 0;
            if (catalog != null && tiles != null)
            {
                for (var i = 0; i < tiles.Count; i++)
                {
                    if (!catalog.TryGetTile(tiles[i], out var info) ||
                        !WorldTileInfoUtility.TryGetLiveTerrain(info, out var terrain))
                        continue;

                    DestroyTerrainObject(terrain);
                    catalog.SetTerrain(tiles[i], null);
                    catalog.Invalidate(tiles[i]);
                    destroyed++;
                }
            }

            // Orphans: catalog lost refs after session reconfigure, but meshes remain.
            // THE DIRECT CHILD FIRST, THEN EVERY OTHER GRID BY IDENTITY - not by "is it a child of the service".
            var directGrid = service != null ? service.transform.Find(TerrainGridRootName) : null;
            if (directGrid != null)
            {
                destroyed += directGrid.childCount;
                DestroyHierarchy(directGrid.gameObject);
            }

            destroyed += DestroyOrphanTerrainGrids(directGrid);

            Debug.Log(
                "[ResetGeneratedWorldStage] Destroyed WorldTerrainGrid tiles=" + destroyed + ".");
        }

        private static int DestroyOrphanTerrainGrids(Transform alreadyDestroyed)
        {
            var destroyed = 0;
            var transforms = Object.FindObjectsByType<Transform>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (t == null || t.name != TerrainGridRootName)
                    continue;

                // PLAY MODE DEFERS Destroy TO END OF FRAME, so the grid handled above can still be found here;
                // skip it BY IDENTITY. In edit mode it is already gone and the check is moot.
                if (t == alreadyDestroyed)
                    continue;

                // NO "IS IT A CHILD OF THE SERVICE" EXEMPTION. That exemption assumed the only grid under the
                // service is the direct child handled above, but the lookup there is a DIRECT-child Find, so a grid
                // nested one level deeper - WorldBuilder/WorldBuilderStack/WorldTerrainGrid, which is exactly what
                // the hub creates when it provisions its own stack - was claimed by the exemption and destroyed by
                // NEITHER pass.
                //
                // Measured on 2026-09-25: after a TerrainAndContent reset reported "Destroyed WorldTerrainGrid
                // tiles=0" in 53 ms, all 144 terrains were still standing under the duplicate WorldBuilderStack,
                // the scene carried two EnviroRoot and two NatureRoot hierarchies, and the reset looked like it had
                // not run at all.
                destroyed += t.childCount;
                DestroyHierarchy(t.gameObject);
            }

            return destroyed;
        }

        private static void DestroyTerrainObject(Terrain terrain)
        {
            if (terrain == null)
                return;
            DestroyHierarchy(terrain.gameObject);
        }

        private static void DestroyHierarchy(GameObject target)
        {
            if (target == null)
                return;
#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                Object.DestroyImmediate(target);
                return;
            }
#endif
            Object.Destroy(target);
        }
    }
}
