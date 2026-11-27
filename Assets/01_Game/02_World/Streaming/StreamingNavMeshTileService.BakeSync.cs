using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        ///     The SYNCHRONOUS bake: full Recast on the main thread.
        /// </summary>
        /// <remarks>
        ///     SCOPED TO SETTLE ONE QUESTION. A profiler capture showed an 83.8 ms frame dominated by 680 ms of
        ///     CPU Recast (NavMesh.Recast.BuildPolyMeshDetail / RasterizeTriangles / BuildCompactHeightfield /
        ///     FilterBorder) with gpuMs at 2.3 ms. That can only come from a synchronous BuildNavMeshData, and
        ///     this and the async path are the only two live call sites. The project's own logs show the async
        ///     path running and show NO "Slow BuildNavMeshData" warning, but that warning has a duration
        ///     threshold AND a rate-limit cooldown, so its absence does not prove this path never runs - which is
        ///     exactly why this is instrumented rather than inferred. This scope and "NavMesh: bake ASYNC start"
        ///     together name which path a given frame took.
        /// </remarks>
        private TileBakeOutcome BakeTileDetailed(WorldTileInfo tile)
        {
            var bakeStartedAt = Time.realtimeSinceStartup;
            var sourceCount = 0;
            var agentTypeCount = 0;
            var coord = tile.Coord;

            // ENTRY IS LOGGED UNCONDITIONALLY, BEFORE ANY EARLY RETURN. The exit path logs through
            // MaybeLogSlowTileBake, which has BOTH a duration threshold and a rate-limit cooldown - so a sync
            // bake can complete without leaving any trace, which is precisely how a 700 ms main-thread Recast
            // frame could appear in a manual capture while every automated run reported "no sync bakes". A
            // record of a rare event must not be conditional.
            Debug.Log("[NavMeshBake] SYNC BAKE START coord=" + coord);

            var terrain = tile.Terrain;
            if (terrain == null || terrain.terrainData == null) return Complete(TileBakeOutcome.MissingTerrain);

            RemoveTile(coord);

            var planarBounds = BuildTileBounds(terrain, tile.WorldRectXZ);
            EnsureSceneObjectCachesFresh();

            var sources = BuildNavMeshSources(terrain, planarBounds, coord);
            sourceCount = sources.Count;
            if (sourceCount == 0) return Complete(TileBakeOutcome.NoSources);

            var agentTypeIds = CollectAgentTypeIds();
            agentTypeCount = agentTypeIds.Count;

#if UNITY_EDITOR
            // c2: the per-tile cache decision. Computed HERE, after BuildNavMeshSources and before the builder, so the
            // fingerprint is the exact source list Recast is about to consume. A no-op outside a cache-policy pipeline
            // bake, which is what keeps play mode's cache path untouched.
            TryComputeTileFingerprint(coord, planarBounds, sources, agentTypeIds);
#endif

            // From here to the end of the method is the part that actually rasterises and builds the tile.
            StreamedTileRecastBakeTimer.Begin();
            var anyInstance = BuildAndRegisterInstances(coord, planarBounds, sources, agentTypeIds);
            StreamedTileRecastBakeTimer.End(coord, sourceCount, sync: true);

            if (anyInstance) RebindNearbyUnitsAfterWorldTileBaked(tile);
            return Complete(anyInstance ? TileBakeOutcome.Success : TileBakeOutcome.NoInstances);

            TileBakeOutcome Complete(TileBakeOutcome outcome)
            {
                var elapsedMs = (Time.realtimeSinceStartup - bakeStartedAt) * 1000f;
                MaybeLogSlowTileBake(coord, outcome, sourceCount, agentTypeCount, elapsedMs);
                return outcome;
            }
        }

        /// <summary>
        ///     Times the Recast section of a bake and logs it, so the path and the cost are both on the record.
        /// </summary>
        /// <remarks>
        ///     A plain PerfTrace scope was the obvious instrument, but this section can RETURN EARLY, and a
        ///     `using` block cannot span the early returns without restructuring code that is mid-investigation.
        ///     An explicit timer keeps the diff small and still answers the only question being asked: did a
        ///     SYNCHRONOUS Recast build run, and how long did it take.
        /// </remarks>
        internal static class StreamedTileRecastBakeTimer
        {
            private static float _startedAt;
            private static float _asyncGatherStartedAt;
            private static bool _asyncGatherLoggedThisBatch;

            public static void Begin()
            {
                _startedAt = Time.realtimeSinceStartup;

                // A sync bake means a new batch; re-arm the once-per-batch async logging.
                _asyncGatherLoggedThisBatch = false;
            }

            public static void End(WorldTileCoord coord, int sourceCount, bool sync)
            {
                var ms = (Time.realtimeSinceStartup - _startedAt) * 1000f;

                // Always logged, deliberately: the whole point is that the existing diagnostics are conditional
                // (threshold + cooldown), and a conditional record of a rare event is how a 680 ms main-thread
                // bake stayed invisible. Unconditional means either path shows up on the timeline.
                Debug.Log("[NavMeshBake] path=" + (sync ? "SYNC" : "ASYNC") +
                          " coord=" + coord +
                          " sources=" + sourceCount +
                          " recastMs=" + ms.ToString("F1"));
            }

            /// <summary>Marks where async source gathering begins. Paired with LogAsyncSourceGatherOnce.</summary>
            public static void MarkAsyncSourceGatherStart()
            {
                _asyncGatherStartedAt = Time.realtimeSinceStartup;
            }

            /// <summary>
            ///     Logs ONE async source-gather per batch. BuildNavMeshSources runs on the main thread on the
            ///     async path too - only the Recast build is offloaded - so this is the part of an "async" bake
            ///     that is synchronous regardless, and a candidate for a slow main-thread frame on its own.
            ///     Once per batch rather than per call, because the bake query loop re-asks for the same tile.
            /// </summary>
            public static void LogAsyncSourceGatherOnce(Component context, WorldTileCoord coord, int sourceCount)
            {
                if (_asyncGatherLoggedThisBatch) return;
                _asyncGatherLoggedThisBatch = true;

                var ms = (Time.realtimeSinceStartup - _asyncGatherStartedAt) * 1000f;
                Debug.Log("[NavMeshBake] path=ASYNC-START coord=" + coord +
                          " sources=" + sourceCount +
                          " sourceGatherMs=" + ms.ToString("F1") +
                          " (main-thread; Recast itself is offloaded)", context);
            }
        }

        private Bounds BuildTileBounds(Terrain terrain, Rect worldRect)
        {
            var profile = ResolveNavMeshBakeProfile();
            var pad = Mathf.Max(0f, profile.NavMeshTileBoundsPadding);
            var verticalHalf = profile.NavMeshVerticalHalfExtent;
            return new Bounds(
                new Vector3(
                    worldRect.x + worldRect.width * 0.5f,
                    terrain.transform.position.y + terrain.terrainData.size.y * 0.5f,
                    worldRect.y + worldRect.height * 0.5f),
                new Vector3(
                    worldRect.width + pad * 2f,
                    Mathf.Max(terrain.terrainData.size.y + 8f, verticalHalf * 2f),
                    worldRect.height + pad * 2f));
        }

        /// <summary>
        /// Collects terrain (and optional tunnel floors) as walkable NavMesh sources, then every static blocker
        /// on the blocker layer as NOT-walkable geometry.
        /// Water exclusion (hydrology DepthMeters / Crest volumes) is not applied here yet —
        /// relative lake/river beds keep DepthMeters gameplay-scale; do not deepen beds further
        /// without adding non-walkable water modifiers.
        ///
        /// The blocker pass is what makes a fence something a unit paths AROUND. It is additive and terrain stays
        /// primary: blockers only remove walkable area, they never add a surface to walk on.
        /// </summary>
        private List<NavMeshBuildSource> BuildNavMeshSources(
            Terrain primaryTerrain, Bounds planarBounds, WorldTileCoord coord)
        {
            // c5b: the activation-independent registry. Built/revalidated before the blocker pass so a bake that
            // starts after content was switched off still sees the blockers the world builder indexed.
            EnsureBlockerRegistryForBake();

            var sources = _navMeshSourceBuffer;
            sources.Clear();

            (_worldGenerationBackend as WorldBuilderService)?.AppendTransitWalkNavSources(planarBounds, sources);

            var included = _includedTerrainBuffer;
            included.Clear();
            var skipInvalid = 0;
            var skipOutside = 0;

            if (useTileLocalTerrainSourcesOnly)
            {
                TryAddTerrainIntersectingBounds(primaryTerrain, planarBounds, sources, included, ref skipInvalid,
                    ref skipOutside);
                if (includeAllowlistedTunnelFloorSources)
                    TryAddAllowlistedTunnelFloors(planarBounds, sources);
                AppendNavMeshBlockerSources(sources, planarBounds, coord);
                return sources;
            }

            for (var ti = 0; ti < _cachedTerrains.Length; ti++)
            {
                var t = _cachedTerrains[ti];

                // A deactivated tile is deliberately out of play (tile streaming switches off what is out of range).
                // Its colliders are already excluded by physics, so emitting its terrain here would bake walkable
                // ground with none of its blockers; activating it later must queue a fresh bake.
                if (t == null || t.terrainData == null || !t.gameObject.activeInHierarchy) continue;

                if (_ownerScene.IsValid() && t.gameObject.scene != _ownerScene) continue;

                TryAddTerrainIntersectingBounds(t, planarBounds, sources, included, ref skipInvalid, ref skipOutside);
            }

            if (includeAllowlistedTunnelFloorSources)
                TryAddAllowlistedTunnelFloors(planarBounds, sources);

            AppendNavMeshBlockerSources(sources, planarBounds, coord);

            return sources;
        }

        private readonly List<MeshCollider> _tunnelFloorScratch = new(32);

        private void TryAddAllowlistedTunnelFloors(Bounds planarBounds, List<NavMeshBuildSource> sources)
        {
            // A bake in another session starts with an empty registry: placement is the only other writer and it
            // only runs inside a world build. Fill from the scene's markers first (once per Clear/scene), or the
            // early return below silently drops every walkable tunnel floor.
            EnsureSceneTunnelFloorsForBake();

            if (TunnelRuntimeRegistry.FloorCount == 0)
                return;

            var query = planarBounds;
            query.Expand(8f);
            _tunnelFloorScratch.Clear();
            TunnelRuntimeRegistry.CollectFloorsIntersecting(query, _tunnelFloorScratch);
            for (var i = 0; i < _tunnelFloorScratch.Count; i++)
            {
                var col = _tunnelFloorScratch[i];
                if (col == null || col.sharedMesh == null)
                    continue;

                // ACTIVATION IS DELIBERATELY NOT TESTED HERE. A tunnel floor is registered while it exists - at
                // placement, or by the scene fill for a session that never built the world - and its Collider keeps
                // its own `enabled` flag when content streaming switches the tunnel root off.
                // Skipping an inactive object is what let a later rebake cut the tunnel out of the NavMesh: the
                // floor still exists, and an all-active pipeline bake emitted it. c5b restored layer-7 BLOCKERS on
                // this principle; walkable tunnel floors are the same activation bug on a different source list.
                //
                // A DISABLED COLLIDER IS STILL EXCLUDED. `enabled == false` is how a removal is expressed elsewhere
                // in the game (StructureNavMeshHost.TrackBroken sets exactly that), and a disabled collider never
                // reached the all-active pipeline bake either, so including it would invent walkable ground.
                if (!col.enabled)
                    continue;

                sources.Add(new NavMeshBuildSource
                {
                    shape = NavMeshBuildSourceShape.Mesh,
                    sourceObject = col.sharedMesh,
                    transform = col.transform.localToWorldMatrix,
                    area = 0
                });
            }
        }

        private HashSet<int> CollectAgentTypeIds()
        {
            var agentTypeIds = _agentTypeIdBuffer;
            agentTypeIds.Clear();

            if (usePrimaryAgentTypeOnly)
            {
                agentTypeIds.Add(primaryAgentTypeId);
                return agentTypeIds;
            }

            for (var ai = 0; ai < _cachedNavMeshAgents.Length; ai++)
            {
                var agent = _cachedNavMeshAgents[ai];
                if (agent == null) continue;

                if (_ownerScene.IsValid() && agent.gameObject.scene != _ownerScene) continue;

                agentTypeIds.Add(agent.agentTypeID);
            }

            if (agentTypeIds.Count == 0) agentTypeIds.Add(0);

            return agentTypeIds;
        }

        private bool BuildAndRegisterInstances(
            WorldTileCoord coord,
            Bounds planarBounds,
            List<NavMeshBuildSource> sources,
            HashSet<int> agentTypeIds)
        {
            var entry = new TileNavInstances();
            var anyInstance = false;

            foreach (var agentTypeId in agentTypeIds)
            {
                var settings = NavMesh.GetSettingsByID(agentTypeId);
                ApplyActiveNavMeshBuildSettings(ref settings);

                // THE CACHE IS TRIED BEFORE THE BUILDER, NOT INSTEAD OF IT, AND ONLY ON A FINGERPRINT HIT IN A
                // PIPELINE BAKE. At RUNTIME a hit means this tile was baked from these same sources and settings by
                // the world-build pipeline - and that bake wrote this exact entry - so the result is identical and
                // Recast, the 2.0-2.7 s that made the loading stage burn its whole timeout, is skipped entirely. A
                // PIPELINE bake asks the fingerprint pass per agent: HIT allows this normal read (bounds are still
                // checked), MISS refuses it so Recast rebuilds. Outside a pass the c1 flag decides, and at runtime it
                // is false.
                var hitsBefore = cachedTileHits;
                var cached = TryLoadCachedTileNavMesh(
                    coord, agentTypeId, planarBounds, ShouldBypassCacheForAgent(agentTypeId));

                var data = cached ?? BuildTileNavMeshData(coord, agentTypeId, settings, planarBounds, sources);
                if (data == null) continue;

                if (cached != null && cachedTileHits == hitsBefore)
                {
                    // Guarded rather than assumed: if the counters did not move, this NavMeshData did NOT come from
                    // the cache, and writing it would file a runtime build under the cache's name. A BYPASSED read
                    // leaves cached null, so this guard is not entered at all on the pipeline path - the counter it
                    // tests (cachedTileHits) is deliberately untouched by a bypass.
                    data = BuildTileNavMeshData(coord, agentTypeId, settings, planarBounds, sources);
                    if (data == null) continue;
                    cached = null;
                }

                var instance = NavMesh.AddNavMeshData(data);
                if (!instance.valid) continue;

                entry.Datas.Add(data);
                entry.Instances.Add(instance);
                entry.LoadedFromCache.Add(cached != null);
                entry.AgentTypeIds.Add(agentTypeId);
                anyInstance = true;

                if (cached == null)
                    WriteCacheEntryForTile(coord, agentTypeId, data);
            }

            if (anyInstance) _tiles[coord] = entry;
            if (anyInstance) OnTileNavMeshRegistered(coord);

            return anyInstance;
        }

        /// <summary>One Recast build for one agent type, with the slow-bake warning attached to it.</summary>
        private NavMeshData BuildTileNavMeshData(
            WorldTileCoord coord,
            int agentTypeId,
            NavMeshBuildSettings settings,
            Bounds planarBounds,
            List<NavMeshBuildSource> sources)
        {
            var buildStartedAt = Time.realtimeSinceStartup;
            var data = NavMeshBuilder.BuildNavMeshData(
                settings, sources, planarBounds, Vector3.zero, Quaternion.identity);
            var buildElapsedMs = (Time.realtimeSinceStartup - buildStartedAt) * 1000f;
            MaybeLogSlowAgentBake(coord, agentTypeId, sources.Count, buildElapsedMs);
            return data;
        }

        /// <summary>
        ///     Files a freshly built tile with the world-build cache, in the editor only.
        /// </summary>
        /// <remarks>
        ///     A no-op in a player, where <c>AssetDatabase</c> does not exist - the cache is written by the world
        ///     build, and a session that had to bake a miss simply keeps the result in memory as it always did.
        /// </remarks>
        private void WriteCacheEntryForTile(WorldTileCoord coord, int agentTypeId, NavMeshData data)
        {
#if UNITY_EDITOR
            TryWriteCachedTileNavMesh(coord, agentTypeId, data);
#endif
        }

        private static void TryAddTerrainIntersectingBounds(
            Terrain terrain,
            Bounds worldBounds,
            List<NavMeshBuildSource> sources,
            HashSet<Terrain> includedTerrains,
            ref int skippedInvalidTransforms,
            ref int skippedOutsideBounds)
        {
            if (terrain == null || terrain.terrainData == null) return;

            // Out of play by design: a deactivated tile must not contribute terrain geometry, because its colliders
            // and blockers are already invisible to physics. Re-activating it has to queue a bake of its own.
            if (!terrain.gameObject.activeInHierarchy) return;

            if (includedTerrains != null && includedTerrains.Contains(terrain)) return;

            var terrainTransform = terrain.transform;
            if (!IsFiniteTransform(terrainTransform))
            {
                skippedInvalidTransforms++;
                return;
            }

            var terrainBounds = TerrainBoundsWorld(terrain);
            if (!worldBounds.Intersects(terrainBounds))
            {
                skippedOutsideBounds++;
                return;
            }

            var terrainTransformMatrix = Matrix4x4.TRS(
                terrainTransform.position,
                terrainTransform.rotation,
                Vector3.one);

            sources.Add(new NavMeshBuildSource
            {
                shape = NavMeshBuildSourceShape.Terrain,
                sourceObject = terrain.terrainData,
                transform = terrainTransformMatrix,
                area = 0
            });

            includedTerrains?.Add(terrain);
        }

        private static Bounds TerrainBoundsWorld(Terrain terrain)
        {
            var size = terrain.terrainData.size;
            var center = terrain.transform.position + new Vector3(size.x * 0.5f, size.y * 0.5f, size.z * 0.5f);
            return new Bounds(center, size);
        }

        private static bool IsFiniteTransform(Transform transform)
        {
            if (transform == null) return false;

            var lossy = transform.lossyScale;
            return !(float.IsNaN(lossy.x) || float.IsInfinity(lossy.x) || Mathf.Approximately(lossy.x, 0f));
        }
    }
}
