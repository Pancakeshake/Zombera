using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        private TileBakeOutcome TryStartAsyncTileBake(WorldTileInfo tile)
        {
            var bakeStartedAt = Time.realtimeSinceStartup;
            var sourceCount = 0;
            var agentTypeCount = 0;

            StreamedTileRecastBakeTimer.MarkAsyncSourceGatherStart();

            var terrain = tile.Terrain;
            if (terrain == null || terrain.terrainData == null) return TileBakeOutcome.MissingTerrain;

            RemoveTile(tile.Coord);

            var planarBounds = BuildTileBounds(terrain, tile.WorldRectXZ);
            EnsureSceneObjectCachesFresh();

            var sources = BuildNavMeshSources(terrain, planarBounds, tile.Coord);
            sourceCount = sources.Count;
            if (sourceCount == 0) return TileBakeOutcome.NoSources;

            // Logged ONCE per bake batch, not per call. BuildNavMeshSources runs on the MAIN THREAD on the async
            // path too - only the Recast build is offloaded - so this is the part of an "async" bake that is
            // synchronous regardless, and it is a candidate for the 680 ms main-thread frame on its own.
            // Per-call would be the query loop wanting the same tile repeatedly, which is noise.
            StreamedTileRecastBakeTimer.LogAsyncSourceGatherOnce(this, tile.Coord, sourceCount);

            var agentTypeIds = CollectAgentTypeIds();
            agentTypeCount = agentTypeIds.Count;

            // THE CACHE IS TRIED BEFORE THE ASYNC BUILD. A tile baked by the world-build pipeline is registered here
            // in one call and skips Recast entirely - including the multi-second wall-clock completion behind the
            // "Slow async tile completion" warnings. A miss falls through to exactly the previous behaviour.
            if (TryRegisterAllCachedAgentTypes(tile.Coord, agentTypeIds, planarBounds))
                return TileBakeOutcome.Success;

            var sourceSnapshot = new List<NavMeshBuildSource>(sources.Count);
            sourceSnapshot.AddRange(sources);

            var started = StartAsyncBuildAndRegisterInstances(
                tile,
                planarBounds,
                sourceSnapshot,
                agentTypeIds,
                sourceCount,
                agentTypeCount,
                bakeStartedAt);

            return started ? TileBakeOutcome.InProgress : TileBakeOutcome.NoInstances;
        }

        private bool StartAsyncBuildAndRegisterInstances(
            WorldTileInfo tile,
            Bounds planarBounds,
            List<NavMeshBuildSource> sourceSnapshot,
            HashSet<int> agentTypeIds,
            int sourceCount,
            int agentTypeCount,
            float bakeStartedAt)
        {
            var coord = tile.Coord;
            if (!_tileBakeVersions.TryGetValue(coord, out var version))
                version = _nextTileBakeVersion++;

            var pending = new PendingAsyncTileBake
            {
                Coord = coord,
                Version = version,
                StartedAtRealtime = bakeStartedAt,
                SourceCount = sourceCount,
                AgentTypeCount = agentTypeCount,
                Sources = sourceSnapshot
            };

            foreach (var agentTypeId in agentTypeIds)
            {
                var settings = NavMesh.GetSettingsByID(agentTypeId);
                ApplyActiveNavMeshBuildSettings(ref settings);

                var data = new NavMeshData(agentTypeId);
                var instance = NavMesh.AddNavMeshData(data);
                if (!instance.valid)
                {
                    Destroy(data);
                    continue;
                }

                AsyncOperation operation;
                try
                {
                    operation = NavMeshBuilder.UpdateNavMeshDataAsync(
                        data,
                        settings,
                        sourceSnapshot,
                        planarBounds);
                }
                catch (Exception)
                {
                    instance.Remove();
                    Destroy(data);
                    continue;
                }

                if (operation == null)
                {
                    instance.Remove();
                    Destroy(data);
                    continue;
                }

                pending.Entry.Datas.Add(data);
                pending.Entry.Instances.Add(instance);
                pending.Entry.AgentTypeIds.Add(agentTypeId);
                pending.Operations.Add(operation);
            }

            if (pending.Operations.Count == 0)
            {
                CleanupTileNavInstances(pending.Entry);
                return false;
            }

            _pendingAsyncTileBakes[coord] = pending;
            return true;
        }

        private bool DrainCompletedAsyncTileBakes()
        {
            DrainRetiringAsyncTileBakes();
            if (_pendingAsyncTileBakes.Count == 0) return false;

            CollectCompletedAsyncBakeCoords();

            var bakedAny = false;
            for (var i = 0; i < _completedAsyncBakeCoords.Count; i++)
                if (FinalizeCompletedAsyncTileBake(_completedAsyncBakeCoords[i]))
                    bakedAny = true;

            return bakedAny;
        }

        private void CollectCompletedAsyncBakeCoords()
        {
            _completedAsyncBakeCoords.Clear();
            foreach (var kvp in _pendingAsyncTileBakes)
                if (IsAsyncTileBakeComplete(kvp.Value))
                    _completedAsyncBakeCoords.Add(kvp.Key);
        }

        /// <summary>
        ///     True when every operation of the bake has reported done (or none ever started), so its
        ///     NavMeshData is safe to finalize or - after a cancellation - to destroy.
        /// </summary>
        private static bool IsAsyncTileBakeComplete(PendingAsyncTileBake pending)
        {
            if (pending == null || pending.Operations == null) return true;

            return AsyncNavMeshDataLifetime.DecideDisposal(
                       pending.Operations.Count,
                       CountFinishedOperations(pending.Operations)) ==
                   AsyncNavMeshDataDisposal.DestroyNow;
        }

        private static int CountFinishedOperations(List<AsyncOperation> operations)
        {
            var finished = 0;
            for (var i = 0; i < operations.Count; i++)
            {
                var operation = operations[i];
                if (operation == null || operation.isDone) finished++;
            }

            return finished;
        }

        private bool FinalizeCompletedAsyncTileBake(WorldTileCoord coord)
        {
            if (!_pendingAsyncTileBakes.TryGetValue(coord, out var pending))
                return false;

            _pendingAsyncTileBakes.Remove(coord);
            if (IsPendingAsyncBakeVersionStale(coord, pending))
            {
                CleanupTileNavInstances(pending.Entry);
                return false;
            }

            var hasValidInstance = HasAnyValidNavMeshInstance(pending.Entry);
            var outcome = hasValidInstance ? TileBakeOutcome.Success : TileBakeOutcome.NoInstances;
            var elapsedMs = (Time.realtimeSinceStartup - pending.StartedAtRealtime) * 1000f;
            MaybeLogSlowTileBake(coord, outcome, pending.SourceCount, pending.AgentTypeCount, elapsedMs, true);

            if (!hasValidInstance)
            {
                CleanupTileNavInstances(pending.Entry);
                _worldGenerationBackend?.ReportNavigationResult(coord, false);
                return false;
            }

            _tiles[coord] = pending.Entry;
            OnTileNavMeshRegistered(coord);
            if (_pendingTileByCoord.TryGetValue(coord, out var info)
                || TryResolveTileInfoFromStream(coord, out info))
            {
                RebindNearbyUnitsAfterWorldTileBaked(info);
            }

            _worldGenerationBackend?.ReportNavigationResult(coord, true);
            return true;
        }

        private bool TryResolveTileInfoFromStream(WorldTileCoord coord, out WorldTileInfo info)
        {
            info = default;
            if (worldTileStream == null) return false;
            return worldTileStream.TryGetTile(coord, out info);
        }

        private bool IsPendingAsyncBakeVersionStale(WorldTileCoord coord, PendingAsyncTileBake pending)
        {
            return _tileBakeVersions.TryGetValue(coord, out var latestVersion)
                   && latestVersion != pending.Version;
        }

        private static bool HasAnyValidNavMeshInstance(TileNavInstances entry)
        {
            for (var i = 0; i < entry.Instances.Count; i++)
                if (entry.Instances[i].valid)
                    return true;

            return false;
        }

        private void CancelAllPendingAsyncTileBakes()
        {
            if (_pendingAsyncTileBakes.Count == 0) return;

            _completedAsyncBakeCoords.Clear();
            foreach (var kvp in _pendingAsyncTileBakes)
                _completedAsyncBakeCoords.Add(kvp.Key);

            for (var i = 0; i < _completedAsyncBakeCoords.Count; i++)
            {
                var coord = _completedAsyncBakeCoords[i];
                if (!_pendingAsyncTileBakes.TryGetValue(coord, out var pending)) continue;
                CancelPendingAsyncTileBakeInternal(coord, pending);
            }
        }

        /// <summary>
        ///     Drops a queued bake. The NavMeshData it already handed to UpdateNavMeshDataAsync must outlive
        ///     that operation, so it is parked and destroyed by the tick once every operation reports done.
        /// </summary>
        private void CancelPendingAsyncTileBakeInternal(WorldTileCoord coord, PendingAsyncTileBake pending)
        {
            _pendingAsyncTileBakes.Remove(coord);

            // THE OPERATION OWNS THE DATA UNTIL IT REPORTS DONE - the same rule the region path applies in
            // RemoveTile (Queueing.cs, IsDataOwnedByInFlightRegionBake). Unregistering the instances is safe
            // immediately and is what removes the tile's geometry; destroying the object is not.
            RemoveTileNavInstances(pending.Entry);

            var disposal = AsyncNavMeshDataLifetime.DecideDisposal(
                pending.Operations.Count,
                CountFinishedOperations(pending.Operations));
            if (disposal == AsyncNavMeshDataDisposal.DestroyWhenOperationsComplete)
            {
                _retiringAsyncTileBakes.Add(pending);
                return;
            }

            DestroyTileNavDatas(pending.Entry);
        }

        /// <summary>Destroys the data of cancelled bakes whose async operations have all reported done.</summary>
        private void DrainRetiringAsyncTileBakes()
        {
            if (_retiringAsyncTileBakes.Count == 0) return;

            for (var i = _retiringAsyncTileBakes.Count - 1; i >= 0; i--)
            {
                var pending = _retiringAsyncTileBakes[i];
                if (!IsAsyncTileBakeComplete(pending)) continue;

                _retiringAsyncTileBakes.RemoveAt(i);
                DestroyTileNavDatas(pending.Entry);
            }
        }

        private static void CleanupTileNavInstances(TileNavInstances entry)
        {
            RemoveTileNavInstances(entry);
            DestroyTileNavDatas(entry);
        }

        private static void RemoveTileNavInstances(TileNavInstances entry)
        {
            if (entry == null) return;

            for (var i = 0; i < entry.Instances.Count; i++)
            {
                var inst = entry.Instances[i];
                if (inst.valid) inst.Remove();
            }

            entry.Instances.Clear();
        }

        private static void DestroyTileNavDatas(TileNavInstances entry)
        {
            if (entry == null) return;

            for (var i = 0; i < entry.Datas.Count; i++)
                if (entry.Datas[i] != null)
                    Destroy(entry.Datas[i]);

            entry.Datas.Clear();
        }
    }
}
