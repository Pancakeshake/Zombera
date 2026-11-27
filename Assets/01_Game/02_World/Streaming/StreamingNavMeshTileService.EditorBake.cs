#if UNITY_EDITOR
// StreamingNavMeshTileService.EditorBake.cs
// Lets the WORLD-BUILD PIPELINE create the NavMesh ITSELF, instead of waiting for a runtime provider
// that does not exist in the world-gen scene.
//
// WHY. QueueNavMeshStage (registry 46 of 47) waits for every scoped ContentReady tile to reach
// WorldTileState.NavigationReady. The only writer of that transition is
// WorldBuilderService.ReportNavigationResult, and its only callers are this service's bake paths. In the
// editor world-gen scene this component was simply absent, so 0/144 was PERMANENT: the stage burned its
// full 120 s and threw, and ValidateAndPublish (47) could never run.
//
// WHY SYNCHRONOUS. The hub drains stages through CityPipelineRunnerWindow.TryPumpCoroutineSynchronously,
// a tight `while (routine.MoveNext())` on a blocked main thread. There is no frame boundary, so an async
// bake - the one the runtime service normally uses - can never progress. A synchronous bake is the only
// shape that can complete inside a pumped stage.
//
// WHY IT REUSES BakeTileDetailed. Identical sources, identical agent settings
// (MovementGroundingSettings.Active), identical NavMeshBuilder call and identical NavMeshData retention
// as the runtime path, so an editor-built NavMesh matches what the game would build. A parallel
// implementation would drift.

using System.Collections.Generic;
using UnityEngine;
using Zombera.Systems;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        ///     Publishes the editor bake to the City pipeline through the cross-assembly hook. Editor-only:
        ///     at runtime the streaming path bakes per tile, and a synchronous bake there would double-build.
        /// </summary>
        [UnityEditor.InitializeOnLoadMethod]
        private static void RegisterEditorBakeHook()
        {
            TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds = BakeTilesForBoundsEditor;
            TunnelNavMeshBakeHooks.ClearBakedNavMesh = ClearBakedNavMeshEditor;
        }

        /// <summary>
        ///     Removes every NavMesh instance and drops the per-tile records. Registered on the hook so the
        ///     RESET stage can clear a previous build's NavMesh.
        /// </summary>
        /// <remarks>
        ///     WHY THIS MUST EXIST, AND WHY IT MUST USE <c>RemoveAllNavMeshData</c>.
        ///     <para>
        ///     <c>_tiles</c> is a non-serialized field, so a domain reload (any script recompile) wipes the
        ///     C# records while the native instances registered by <c>NavMesh.AddNavMeshData</c> SURVIVE.
        ///     <c>RemoveTile</c> can only remove what <c>_tiles</c> still knows about, so once that happens the
        ///     orphaned data can never be removed through this class - every later bake STACKS on top of it.
        ///     Measured symptom: the NavMesh is not cleared by a reset and successive builds accumulate.
        ///     </para>
        ///     <para>
        ///     <c>NavMesh.RemoveAllNavMeshData()</c> is the only call that reaches instances whose handles
        ///     were lost, so it is used rather than relying on <c>_tiles</c>. It is safe here because this path
        ///     only runs from the world-build pipeline, in a scene that owns no NavMeshSurface (verified:
        ///     0 surfaces, 0 agents in World_Gen) - so no other system's data is in scope.
        ///     </para>
        ///     <para>
        ///     <c>OnDisable</c> already calls <c>RemoveAllTiles</c>, but it does NOT run for a component in a
        ///     scene being edited (this class is deliberately not [ExecuteAlways]), which is why nothing was
        ///     clearing the NavMesh between builds.
        ///     </para>
        /// </remarks>
        public static void ClearBakedNavMeshEditor()
        {
            var service = Object.FindFirstObjectByType<StreamingNavMeshTileService>(FindObjectsInactive.Include);
            service?.ClearBakedNavMeshTiles();
        }

        /// <summary>Clears every NavMesh instance and the per-tile records this service holds.</summary>
        public void ClearBakedNavMeshTiles()
        {
            _tiles.Clear();
            UnityEngine.AI.NavMesh.RemoveAllNavMeshData();
        }

        /// <summary>Aggregate triangles currently registered as NavMesh, for detecting stacking.</summary>
        public static int AggregateNavMeshTriangles()
        {
            var triangulation = UnityEngine.AI.NavMesh.CalculateTriangulation();
            return triangulation.indices != null ? triangulation.indices.Length / 3 : 0;
        }

        /// <summary>
        ///     Resolves the service, the backend and the tile list itself, so the caller in Zombera.World.City
        ///     never has to name a single Zombera.World type.
        /// </summary>
        private static string BakeTilesForBoundsEditor(Rect boundsXZ, float seaLevelWorldY)
        {
            // THE SERVICE AND THE BACKEND MUST BE THE PAIR THAT HOLDS THIS WORLD.
            //
            // Resolving each by FindFirstObjectByType is ambiguous the moment a scene carries more than one
            // WorldBuilderService, and that is not hypothetical: on 2026-09-25 the hub provisioned its own
            // "WorldBuilderStack" service (catalog 144 tiles, session 12x12) beside the scene's authored service on
            // "WorldBuilder" (catalog 0 tiles), the search landed on the EMPTY one, CopyTilesIntersecting returned
            // nothing, and the stage burned its full 120 s to report "NavMesh timeout: 0/144 tiles NavigationReady".
            // The bake report said exactly what happened - requested=0, every other counter 0 - while the stage's
            // own scan (which uses context.WorldBuilder, the correct service) saw 144.
            //
            // So the pair is chosen by CONTENT, not by search order: the backend whose catalog actually holds
            // ContentReady tiles intersecting these bounds. Nothing to bake means nothing to choose, and that is
            // reported as a wiring problem rather than silently baking nought tiles.
            var services = Object.FindObjectsByType<StreamingNavMeshTileService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (services == null || services.Length == 0)
                return "no StreamingNavMeshTileService in the scene";

            var backends = Object.FindObjectsByType<WorldBuilderService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (backends == null || backends.Length == 0)
                return "no WorldBuilderService in the scene";

            var buffer = new List<WorldTileInfo>(256);
            WorldBuilderService backend = null;
            WorldTileCatalog catalog = null;
            var required = new List<WorldTileCoord>(256);

            for (var i = 0; i < backends.Length; i++)
            {
                var candidate = backends[i];
                var candidateCatalog = candidate != null ? candidate.TileCatalog : null;
                if (candidateCatalog == null)
                    continue;

                // Same selection rule QueueNavMeshStage uses, so the bake covers exactly the tiles the stage
                // then verifies: intersecting the scope bounds, and at or above ContentReady.
                buffer.Clear();
                candidateCatalog.CopyTilesIntersecting(boundsXZ, buffer);

                var matches = new List<WorldTileCoord>(buffer.Count);
                for (var t = 0; t < buffer.Count; t++)
                {
                    if (buffer[t].State >= WorldTileState.ContentReady)
                        matches.Add(buffer[t].Coord);
                }

                if (matches.Count <= required.Count)
                    continue;

                backend = candidate;
                catalog = candidateCatalog;
                required = matches;
            }

            if (backend == null || required.Count == 0)
            {
                return "no WorldBuilderService holds ContentReady tiles in these bounds (" +
                       backends.Length + " candidate(s), catalogs=" + DescribeCatalogCounts(backends) + ")";
            }

            var service = PickServiceForBackend(services, backend);
            var report = service.BakeScopedTilesSynchronously(
                catalog, required, backend, EditorBakeBudgetSeconds, seaLevelWorldY);
            return report.Describe();
        }

        /// <summary>Tile counts per candidate backend, for the "nothing to bake" report.</summary>
        private static string DescribeCatalogCounts(WorldBuilderService[] backends)
        {
            var text = new System.Text.StringBuilder();
            for (var i = 0; i < backends.Length; i++)
            {
                if (i > 0) text.Append(',');
                var catalog = backends[i] != null ? backends[i].TileCatalog : null;
                text.Append(backends[i] != null ? backends[i].gameObject.name : "null")
                    .Append('=')
                    .Append(catalog != null ? catalog.Count.ToString() : "no-catalog");
            }

            return text.ToString();
        }

        /// <summary>
        ///     The service to bake with: one in the backend's own scene when there is a choice, so the NavMesh data
        ///     is registered against the world being built rather than another scene's.
        /// </summary>
        private static StreamingNavMeshTileService PickServiceForBackend(
            StreamingNavMeshTileService[] services,
            WorldBuilderService backend)
        {
            var scene = backend != null ? backend.gameObject.scene : default;
            for (var i = 0; i < services.Length; i++)
            {
                if (services[i] != null && services[i].gameObject.scene == scene)
                    return services[i];
            }

            return services[0];
        }

        /// <summary>Seconds one editor bake pass may spend before reporting a timeout instead of hanging.</summary>
        private const float EditorBakeBudgetSeconds = 1800f; // 900 s ran out at 131 of 144 tiles on seed 1 (LANDING-3; ~6.5 s per tile)

        /// <summary>
        ///     Per-tile water-depth histogram: how far each terrain's HIGHEST point sits above the water line.
        /// </summary>
        /// <remarks>
        ///     This is what decides how much a submerged skip can actually remove, and it separates the two
        ///     very different explanations for a skip that removes almost nothing: "this map has no all-ocean
        ///     tiles" versus "the threshold is too strict". Measured on the seed-1 Large world, a 0.5 m margin
        ///     skipped exactly 1 of 144 tiles, which is why it must be answerable without a full rebuild.
        /// </remarks>
        public static string DiagnoseTileWaterDepth()
        {
            var backend = Object.FindFirstObjectByType<WorldBuilderService>(FindObjectsInactive.Include);
            var hydrology = backend != null && backend.Profile != null ? backend.Profile.Hydrology : null;
            if (hydrology == null)
                return "no WorldBuilderService profile/hydrology in the scene";

            var sea = hydrology.SeaLevelWorldY;
            var terrains = Object.FindObjectsByType<Terrain>(FindObjectsSortMode.None);
            var below0 = 0;
            var below1 = 0;
            var below5 = 0;
            var below20 = 0;
            var below60 = 0;
            var lowest = float.MaxValue;
            var highest = float.MinValue;

            for (var i = 0; i < terrains.Length; i++)
            {
                var maxY = MaxSampledWorldY(terrains[i]);
                if (float.IsNaN(maxY))
                    continue;

                var aboveSea = maxY - sea;
                if (aboveSea <= 0f) below0++;
                if (aboveSea <= 1f) below1++;
                if (aboveSea <= 5f) below5++;
                if (aboveSea <= 20f) below20++;
                if (aboveSea <= 60f) below60++;
                lowest = Mathf.Min(lowest, aboveSea);
                highest = Mathf.Max(highest, aboveSea);
            }

            return "terrains=" + terrains.Length +
                   " seaLevelWorldY=" + sea.ToString("F1") +
                   " tilePeakAboveSea min=" + lowest.ToString("F1") + " max=" + highest.ToString("F1") +
                   " | skippable at margin: <=0m=" + below0 + " <=1m=" + below1 + " <=5m=" + below5 +
                   " <=20m=" + below20 + " <=60m=" + below60;
        }

        /// <summary>Highest sampled world Y on a terrain, or NaN when it has no data.</summary>
        private static float MaxSampledWorldY(Terrain terrain)
        {
            var data = terrain != null ? terrain.terrainData : null;
            if (data == null)
                return float.NaN;

            var originY = terrain.transform.position.y;
            var last = SubmergedProbeSamples - 1;
            var maxY = float.MinValue;
            for (var zi = 0; zi <= last; zi++)
            {
                var nz = zi / (float)last;
                for (var xi = 0; xi <= last; xi++)
                    maxY = Mathf.Max(maxY, originY + data.GetInterpolatedHeight(xi / (float)last, nz));
            }

            return maxY;
        }

        // The bake report itself lives in StreamingNavMeshTileService.PipelineCacheRefresh.cs, with the cache work
        // whose counters it carries.

        /// <summary>Samples per axis when deciding whether a tile has any walkable surface.</summary>
        private const int SubmergedProbeSamples = 33;

        /// <summary>
        ///     Height above the water line a tile must reach somewhere to be worth baking. A tile whose highest
        ///     sampled point is at or below the water line has no walkable surface at all - deep water is
        ///     swim-only - so building a NavMesh for it costs ~2 s to produce nothing.
        /// </summary>
        private const float SubmergedMarginMeters = 0.5f;

        /// <summary>
        ///     True when every sampled point on the tile is at or below the water line. A COARSE GRID, by
        ///     design: one beach sample or one island keeps the whole tile in the bake, and the grid spacing is
        ///     reported so a wrong skip is auditable rather than silent.
        /// </summary>
        private static bool IsFullySubmerged(Terrain terrain, float seaLevelWorldY)
        {
            var data = terrain != null ? terrain.terrainData : null;
            if (data == null)
                return false;

            var originY = terrain.transform.position.y;
            var last = SubmergedProbeSamples - 1;
            for (var zi = 0; zi <= last; zi++)
            {
                var nz = zi / (float)last;
                for (var xi = 0; xi <= last; xi++)
                {
                    var nx = xi / (float)last;
                    if (originY + data.GetInterpolatedHeight(nx, nz) > seaLevelWorldY + SubmergedMarginMeters)
                        return false;
                }
            }

            return true;
        }

        /// <summary>
        ///     Bakes every requested tile that is not already NavigationReady, reporting each success back
        ///     through <paramref name="backend" /> so the tile state machine advances honestly rather than
        ///     being asserted.
        /// </summary>
        /// <remarks>
        ///     A PIPELINE BAKE REUSES A CACHED TILE ONLY WHEN THE TILE'S BAKE INPUTS ARE UNCHANGED. c1 bypassed every
        ///     read, which was correct but re-baked all 143 scoped tiles (881.7 s). c2 computes a fingerprint from the
        ///     exact source list and bake bounds per agent type, and the per-tile decision replaces the blanket bypass:
        ///     a HIT (fingerprint + asset file identity) allows the ordinary cache read, a MISS rebuilds and rewrites
        ///     the entry. A settings change or a NavMeshCacheVersion bump changes every fingerprint and the manifest
        ///     file name, so it can never serve an older generation. <c>pipelineBakeIgnoresCache</c> is the serialized
        ///     opt-out; with it off the pre-c2 cache-first path is used unchanged.
        /// </remarks>
        /// <param name="seaLevelWorldY">
        ///     Water line for the submerged-tile skip. Pass <c>float.NaN</c> to bake every tile.
        /// </param>
        /// <param name="onTileBaked">Called as (done, total) after each tile, for progress lines.</param>
        public EditorBakeReport BakeScopedTilesSynchronously(
            WorldTileCatalog catalog,
            IReadOnlyList<WorldTileCoord> coords,
            IWorldGenerationBackend backend,
            float budgetSeconds,
            float seaLevelWorldY = float.NaN,
            System.Action<int, int> onTileBaked = null)
        {
            var requested = coords?.Count ?? 0;
            var bypassed = PipelineBakeIgnoresCache;
            var catalogCount = CatalogTileCount(catalog);

            if (catalog == null || requested == 0)
            {
                return new EditorBakeReport(requested, 0, 0, 0, 0, 0, 0, 0, false,
                    pruneSkipReason: NavMeshCachePruneRules.SkipReason(bypassed, false, 0, requested, catalogCount));
            }

            // Counters are read BEFORE the pass and diffed after it, so the report describes THIS bake even when the
            // session already baked (or bypassed) something earlier. WrittenCacheAssetCount only ever grows, and a
            // bypass never touches a hit/miss counter, so a diff is exact.
            var cacheReadsBefore = CachedTileReadsBypassed;
            var cacheWrittenBefore = WrittenCacheAssetCount;
            var submergedCacheDeleted = 0;

            // ALWAYS START FROM A CLEAN NAVMESH. Without this a previous build's data survives - both the
            // un-removed submerged tile and, worse, anything orphaned by a domain reload, whose handles
            // _tiles no longer holds - and each bake stacks on top of it. The "before" triangle count is
            // reported so leftover data is visible rather than silently doubled.
            var trianglesBefore = AggregateNavMeshTriangles();
            ClearBakedNavMeshTiles();

            // Caches are normally built in OnEnable, which does NOT run for a component in a scene being
            // edited (this class is deliberately not [ExecuteAlways]), so force them before baking.
            EnsureSceneObjectCachesFresh(force: true);

            // c5b: a pipeline pass rebuilds the activation-independent blocker registry (a regeneration leaves old
            // references dead) and starts the pass's registry-only counter at zero.
            RebuildBlockerRegistryForPipelinePass();
            _passRegistryOnlySources = 0;

            // AFTER the forced refresh, never before it: on a scene-edited component the agent cache is empty until
            // this call, and a submerged tile's cache asset is named per agent type - resolving the ids early would
            // delete nothing (or the wrong file) on exactly the world-build path this exists for.
            var cacheAgentTypeIds = ResolveSubmergedCacheAgentTypeIds(bypassed);

            // c2: ONE manifest load per pass. A pass-wide bypass is still armed as the safety net (a source the
            // fingerprint could not read would leave a decision absent), but each agent now gets a per-tile answer:
            // unchanged inputs allow the cache read, changed inputs bypass it. A non-bypassing bake loads nothing and
            // keeps the pre-c2 cache-first behaviour.
            var fingerprintPass = bypassed ? BeginTileFingerprintPass() : null;

            var alreadyReady = 0;
            var baked = 0;
            var submergedSkipped = 0;
            var missingTerrain = 0;
            var noSources = 0;
            var noInstances = 0;
            var notContentReady = 0;
            var timedOut = false;
            var skipSubmerged = !float.IsNaN(seaLevelWorldY);
            var deadline = Time.realtimeSinceStartup + Mathf.Max(1f, budgetSeconds);

            try
            {
                _bypassNavMeshCacheReads = bypassed;

                for (var i = 0; i < requested; i++)
                {
                    var coord = coords[i];
                    if (!catalog.TryGetTile(coord, out var info))
                    {
                        notContentReady++;
                        continue;
                    }

                    if (info.State >= WorldTileState.NavigationReady)
                    {
                        alreadyReady++;
                        onTileBaked?.Invoke(i + 1, requested);
                        continue;
                    }

                    // Baking a tile that never reached ContentReady would build against half-built terrain.
                    if (info.State < WorldTileState.ContentReady)
                    {
                        notContentReady++;
                        onTileBaked?.Invoke(i + 1, requested);
                        continue;
                    }

                    // Deep water is swim-only, so a fully submerged tile has nothing to walk on. Report it ready
                    // WITHOUT baking: the tile genuinely needs no NavMesh, and this is where the build wins back
                    // the ocean tiles' ~2 s each. It is reported, never silent. Its PREVIOUS generation's cache
                    // entry is deleted here, because the water is only new if the world was; leaving it would let
                    // the runtime serve walkable ground over what is now sea.
                    if (skipSubmerged && IsFullySubmerged(info.Terrain, seaLevelWorldY))
                    {
                        submergedSkipped++;
                        submergedCacheDeleted +=
                            DeleteSubmergedTileCacheIfBypassing(coord, cacheAgentTypeIds, bypassed);
                        backend?.ReportNavigationResult(coord, true);
                        onTileBaked?.Invoke(i + 1, requested);
                        continue;
                    }

                    if (Time.realtimeSinceStartup > deadline)
                    {
                        timedOut = true;
                        break;
                    }

                    switch (BakeTileDetailed(info))
                    {
                        case TileBakeOutcome.Success:
                            baked++;
                            backend?.ReportNavigationResult(coord, true);
                            break;
                        case TileBakeOutcome.MissingTerrain:
                            missingTerrain++;
                            break;
                        case TileBakeOutcome.NoSources:
                            noSources++;
                            break;
                        case TileBakeOutcome.NoInstances:
                            noInstances++;
                            break;
                    }

                    onTileBaked?.Invoke(i + 1, requested);
                }

                // END-OF-PASS SAVE. A normal pass and a timed-out pass both land here; Save() is a no-op once clean,
                // so the finally below only writes when the loop threw. The save moved BELOW the prune (and below the
                // report) so it is one write per pass, and so the manifest can carry the report text itself.
                var failures = missingTerrain + noSources + noInstances + notContentReady;
                var fingerprints = TileFingerprintReport.Capture(fingerprintPass);
                // A fingerprint hit counts as baked but registered a cached asset: only Recast builds are fresh.
                var diagnostics = CapturePipelinePassDiagnostics(
                    bypassed, timedOut, failures, requested, catalogCount, baked - fingerprints.Hits);

                var report = new EditorBakeReport(
                    requested, alreadyReady, baked, submergedSkipped, missingTerrain,
                    noSources, noInstances, notContentReady, timedOut,
                    trianglesBefore, diagnostics.TrianglesAfterBake,
                    CachedTileReadsBypassed - cacheReadsBefore,
                    WrittenCacheAssetCount - cacheWrittenBefore,
                    submergedCacheDeleted, diagnostics.Pruned, diagnostics.PruneSkipReason,
                    fingerprints.Hits, fingerprints.Misses, fingerprints.WeakFingerprints,
                    fingerprints.FingerprintMs, fingerprints.ManifestEntries, fingerprints.ManifestLoaded,
                    diagnostics.TrianglesBeforePrune, diagnostics.SumPerTileLiveTris,
                    BlockerRegistryColliderCount, _passRegistryOnlySources,
                    fingerprints.MissTileCoords);

                // c3: the manifest records whether THIS pass was complete, so a later player build can refuse a cache
                // that was left half-built. A SCOPED pass counts as complete: it does not regenerate tiles outside
                // its scope, so its failures (and only its failures) are what matter.
                fingerprintPass?.RecordPassOutcome(
                    !timedOut && failures == 0,
                    System.DateTime.UtcNow.ToString("o", System.Globalization.CultureInfo.InvariantCulture),
                    report.Describe());
                fingerprintPass?.Save();
                return report;
            }
            finally
            {
                // Cleared on every exit, including an exception or a cancel, so a failed pipeline bake can never
                // leave the service refusing its own cache for the rest of the session. The manifest is saved and the
                // pass released here too, so a pass that throws cannot lose the entries it already wrote.
                _bypassNavMeshCacheReads = false;
                EndTileFingerprintPass(fingerprintPass);
            }
        }
    }
}
#endif
