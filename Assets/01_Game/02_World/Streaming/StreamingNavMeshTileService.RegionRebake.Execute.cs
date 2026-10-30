// StreamingNavMeshTileService.RegionRebake.Execute.cs
// Executor half of the runtime region rebake: polls the async ops, starts the next planned job against the
// tile's REGISTERED NavMeshData, swaps an asset-backed data for a session copy first (cache safety), re-plans
// flagged seam edges after a success, and releases data a removed tile left in flight.
//
// The public API, the tunables and the content-provider gate live in
// StreamingNavMeshTileService.RegionRebake.cs; the planner rules in .RegionRebake.Plan.cs.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.NavMeshRegions;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        // ------------------------------------------------------------------ per-frame executor

        /// <summary>Polls the deferral timers, completes finished ops and starts what concurrency allows.</summary>
        private void TickRegionRebakes()
        {
            var planner = _regionPlanner;
            if (planner == null) return;

            DrainExpiredRegionDeferrals(planner);
            DrainCompletedRegionRebakes();
            if (!enableRegionRebake) return;
            if (!IsDrivingRuntimeNavMesh || !IsWorldSessionStateForNavMeshWork()) return;

            while (planner.TryTakeNext(out var job))
            {
                if (TryStartRegionRebake(job, out var failure)) continue;
                CompleteRegionJob(job, NavMeshRegionStatus.Failed, failure, 0f);
            }
        }

        private void DrainExpiredRegionDeferrals(RegionRebakePlanner planner)
        {
            if (planner.DeferredTileCount == 0) return;

            _regionExpiredTiles.Clear();
            var timeoutSeconds = Mathf.Max(0.1f, tileContentFinalTimeoutSeconds);
            if (planner.PollTimeouts(Time.unscaledTime, timeoutSeconds, _regionExpiredTiles) == 0) return;

            for (var i = 0; i < _regionExpiredTiles.Count; i++)
            {
                var coord = _regionExpiredTiles[i];
                if (_regionTimeoutWarned.Add(coord))
                {
                    Debug.LogWarning(
                        "[NavMeshBake] Tile " + coord + " stayed deferred by a content provider for over " +
                        timeoutSeconds + "s; proceeding without it (reported once per tile).", this);
                }

                ReenterTilePipeline(coord, true);
            }

            _regionExpiredTiles.Clear();
        }

        private void DrainCompletedRegionRebakes()
        {
            for (var i = _regionBakesInFlight.Count - 1; i >= 0; i--)
            {
                var bake = _regionBakesInFlight[i];
                if (!AreRegionOperationsDone(bake)) continue;

                _regionBakesInFlight.RemoveAt(i);
                FinalizeRegionBake(bake);
            }
        }

        private static bool AreRegionOperationsDone(PendingRegionRebake bake)
        {
            for (var i = 0; i < bake.Operations.Count; i++)
            {
                var operation = bake.Operations[i];
                if (operation != null && !operation.isDone) return false;
            }

            return true;
        }

        private void FinalizeRegionBake(PendingRegionRebake bake)
        {
            if (bake.Abandoned)
            {
                DestroyOwnedRegionDatas(bake);
                return;
            }

            // A completed UpdateNavMeshDataAsync has no error channel; start-time failures were already reported
            // as Failed by TryStartRegionRebake, so reaching here means the update was applied.
            var elapsedMs = (Time.realtimeSinceStartup - bake.StartedAtRealtime) * 1000f;
            CompleteRegionJob(bake.Job, NavMeshRegionStatus.Succeeded, null, elapsedMs);
        }

        private void CompleteRegionJob(
            TileRegionJob job,
            NavMeshRegionStatus status,
            string failureReason,
            float elapsedMs)
        {
            var planner = _regionPlanner;
            if (planner == null || job == null) return;

            // Allocated per completion (not per frame) because a subscriber may re-enter RequestRegionRebake
            // or CancelRegionRebake from the event and a shared buffer would be recycled underneath it.
            var results = new List<NavMeshRegionResult>(job.RequestIds.Count);
            planner.Complete(job, status, elapsedMs, failureReason, results);

            if (status == NavMeshRegionStatus.Succeeded) ReplanRegionSeamEdges(job);

            for (var i = 0; i < results.Count; i++) RegionRebakeCompleted?.Invoke(results[i]);

            if (logFocusedNavMeshDiagnostics)
            {
                Debug.Log("[NavMeshBake] region " + status + " coord=" + job.Coord + " bounds=" + job.WorldBounds +
                          " elapsedMs=" + elapsedMs.ToString("F1"), this);
            }
        }

        // ------------------------------------------------------------------ starting one job

        private bool TryStartRegionRebake(TileRegionJob job, out string failure)
        {
            failure = null;
            var coord = job.Coord;

            if (!_tiles.TryGetValue(coord, out var entry) || entry.Datas.Count == 0)
            {
                failure = "tile has no registered NavMesh";
                return false;
            }

            if (!TryResolveTileInfoFromStream(coord, out var tile)
                || tile.Terrain == null
                || tile.Terrain.terrainData == null)
            {
                failure = "tile has no terrain";
                return false;
            }

            // A region rebake always bakes the FULL padded tile. With an inactive terrain BuildNavMeshSources would
            // skip the terrain source and the blocker registry would still supply the blockers, so the update would
            // replace a walkable tile with one that has blockers and no ground - the worst variant of this hole.
            // The stream-in path (CachePreload) and the sync bake already refuse this state; the rebake must too.
            if (!tile.Terrain.gameObject.activeInHierarchy)
            {
                failure = "tile terrain is inactive";
                return false;
            }

            // The bake volume is always the full padded tile, the same bounds a full bake of this tile uses:
            // a partial localBounds drops every NavMesh triangle outside it (measured 2026-10-29,
            // artifacts/navmesh-fix/update-semantics-findings.md). The requested region only chooses the tile
            // and the seam edges to re-plan.
            var tileBounds = BuildTileBounds(tile.Terrain, tile.WorldRectXZ);
            // A blocker placed or moved this frame is invisible to the OverlapBoxNonAlloc blocker pass until synced.
            Physics.SyncTransforms();
            EnsureSceneObjectCachesFresh();
            var sources = BuildNavMeshSources(tile.Terrain, tileBounds, coord);
            if (sources.Count == 0)
            {
                failure = "no NavMesh sources for the tile";
                return false;
            }

            var snapshot = new List<NavMeshBuildSource>(sources);
            var bake = new PendingRegionRebake { Job = job, StartedAtRealtime = Time.realtimeSinceStartup };

            for (var i = 0; i < entry.Datas.Count; i++)
            {
                var startFailure = TryStartRegionUpdate(entry, i, bake, snapshot, tileBounds);
                if (startFailure == null) continue;

                failure = startFailure;
                break;
            }

            if (bake.Operations.Count == 0)
            {
                DestroyOwnedRegionDatas(bake);
                failure = failure ?? "the region update could not start";
                return false;
            }

            if (failure != null)
            {
                Debug.LogWarning("[NavMeshBake] Region update for " + coord + " started for " +
                                 bake.Operations.Count + " agent type(s) but failed for another: " + failure +
                                 "; the remaining agent types are left un-updated.", this);
            }

            _regionBakesInFlight.Add(bake);
            return true;
        }

        /// <summary>Starts the update for one registered NavMeshData. Null means it started.</summary>
        private string TryStartRegionUpdate(
            TileNavInstances entry,
            int index,
            PendingRegionRebake bake,
            List<NavMeshBuildSource> sources,
            Bounds localBounds)
        {
            var data = entry.Datas[index];
            if (data == null) return "a registered NavMeshData is null";

            var assetBacked = IsTileDataAssetBacked(entry, index);
            var original = data;
            if (assetBacked)
            {
                var copyFailure = TrySwapInRegionCopy(entry, index, original, out data);
                if (copyFailure != null) return copyFailure;
            }

            var settings = NavMesh.GetSettingsByID(ResolveRegisteredAgentTypeId(entry, index));
            ApplyActiveNavMeshBuildSettings(ref settings);

            AsyncOperation operation;
            try
            {
                operation = NavMeshBuilder.UpdateNavMeshDataAsync(data, settings, sources, localBounds);
            }
            catch (Exception exception)
            {
                if (assetBacked) RestoreRegionOriginal(entry, index, original);
                return "region update threw: " + exception.Message;
            }

            if (operation == null)
            {
                if (assetBacked) RestoreRegionOriginal(entry, index, original);
                return "UpdateNavMeshDataAsync returned no operation";
            }

            bake.Operations.Add(operation);
            bake.OwnedDatas.Add(data);
            return null;
        }

        /// <summary>
        ///     Replaces an asset-backed data with a session copy: instantiate, register the copy, remove the
        ///     original instance, and point the tile entry at the copy so RemoveTile owns it.
        /// </summary>
        private string TrySwapInRegionCopy(TileNavInstances entry, int index, NavMeshData asset, out NavMeshData copy)
        {
            copy = null;

            var instantiated = UnityEngine.Object.Instantiate(asset);
            if (instantiated == null) return "could not copy the asset-backed NavMeshData";

            var copyInstance = NavMesh.AddNavMeshData(instantiated);
            if (!copyInstance.valid)
            {
                Destroy(instantiated);
                return "could not register the copied NavMeshData";
            }

            var originalInstance = entry.Instances[index];
            entry.Datas[index] = instantiated;
            entry.Instances[index] = copyInstance;
            entry.LoadedFromCache[index] = false;
            if (originalInstance.valid) originalInstance.Remove();

            copy = instantiated;
            return null;
        }

        /// <summary>Puts the asset back when the copy could not start an update, so the tile is never left empty.</summary>
        private void RestoreRegionOriginal(TileNavInstances entry, int index, NavMeshData original)
        {
            var copyInstance = entry.Instances[index];
            if (copyInstance.valid) copyInstance.Remove();

            var copy = entry.Datas[index];
            if (copy != null && !ReferenceEquals(copy, original)) Destroy(copy);

            entry.Datas[index] = original;
            entry.LoadedFromCache[index] = true;
            entry.Instances[index] = NavMesh.AddNavMeshData(original);
        }

        private static bool IsTileDataAssetBacked(TileNavInstances entry, int index)
        {
            if (index < entry.LoadedFromCache.Count && entry.LoadedFromCache[index]) return true;
#if UNITY_EDITOR
            // A bake this session also becomes an asset: WriteCacheEntryForTile files it with the cache, and
            // updating that object in place would let a later SaveAssets persist a runtime rebake. Updating a
            // copy is the only safe answer for it as well.
            var data = index < entry.Datas.Count ? entry.Datas[index] : null;
            if (data != null && UnityEditor.AssetDatabase.Contains(data)) return true;
#endif
            return false;
        }

        private int ResolveRegisteredAgentTypeId(TileNavInstances entry, int index)
        {
            return index < entry.AgentTypeIds.Count ? entry.AgentTypeIds[index] : ResolvePrimaryAgentTypeId();
        }

        // ------------------------------------------------------------------ seam re-plan

        private void ReplanRegionSeamEdges(TileRegionJob job)
        {
            if (!job.ReplansAnySeam || !CanMaintainSeamLinks) return;

            var coord = job.Coord;
            var edges = job.ReplanSeamEdges;
            if ((edges & SeamReplanEdges.East) != 0)
                EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X + 1, coord.Z));
            if ((edges & SeamReplanEdges.West) != 0)
                EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X - 1, coord.Z));
            if ((edges & SeamReplanEdges.North) != 0)
                EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X, coord.Z + 1));
            if ((edges & SeamReplanEdges.South) != 0)
                EnqueueSeamEdgeWithNeighbour(coord, new WorldTileCoord(coord.X, coord.Z - 1));
        }

        // ------------------------------------------------------------------ teardown / removal

        /// <summary>
        ///     Reports a tile removed mid-update as Failed ("tile removed"). The data objects stay alive until
        ///     the async op finishes; the tick destroys them then.
        /// </summary>
        private void FailRegionRebakeForRemovedTile(WorldTileCoord coord)
        {
            // Held requests must wait for the tile's next registration, not start against data that is gone.
            _regionPlanner?.OnTileRemoved(coord);

            for (var i = 0; i < _regionBakesInFlight.Count; i++)
            {
                var bake = _regionBakesInFlight[i];
                if (bake.Abandoned || bake.Job.Coord != coord) continue;

                bake.Abandoned = true;
                CompleteRegionJob(
                    bake.Job,
                    NavMeshRegionStatus.Failed,
                    "tile removed",
                    (Time.realtimeSinceStartup - bake.StartedAtRealtime) * 1000f);
            }
        }

        /// <summary>
        ///     True while a region update still writes to this data, so RemoveTile must not destroy it yet.
        /// </summary>
        private bool IsDataOwnedByInFlightRegionBake(NavMeshData data)
        {
            if (data == null || _regionBakesInFlight.Count == 0) return false;

            for (var i = 0; i < _regionBakesInFlight.Count; i++)
            {
                // NOT skipped when abandoned: an abandoned bake's async op is still writing to that data, so
                // RemoveTile must not destroy it; the tick destroys it once the op reports done.
                var bake = _regionBakesInFlight[i];

                for (var d = 0; d < bake.OwnedDatas.Count; d++)
                    if (ReferenceEquals(bake.OwnedDatas[d], data))
                        return true;
            }

            return false;
        }

        private void DestroyOwnedRegionDatas(PendingRegionRebake bake)
        {
            for (var i = 0; i < bake.OwnedDatas.Count; i++)
            {
                var data = bake.OwnedDatas[i];
                if (data == null) continue;

                // OwnedDatas only ever holds a session copy or a bakery-built in-memory data - never a cache
                // asset, because an asset-backed data is always replaced by a copy before it is updated.
                Destroy(data);
            }

            bake.OwnedDatas.Clear();
        }

        /// <summary>Drops every request and deferral when the service is disabled, ahead of RemoveAllTiles.</summary>
        private void ClearRegionRebakeState()
        {
            for (var i = 0; i < _regionBakesInFlight.Count; i++) _regionBakesInFlight[i].Abandoned = true;

            _regionPlanner?.Clear();
            _regionDirtyBounds.Clear();
            _regionExpiredTiles.Clear();
            _regionDeferredTiles.Clear();
            _regionTimeoutWarned.Clear();
            _regionFaultedProviders.Clear();
            _regionBypassActive = false;
        }

        // ------------------------------------------------------------------ helpers

        private RegionRebakePlanner EnsureRegionPlanner()
        {
            if (_regionPlanner != null) return _regionPlanner;

            var tileSize = 1000f;
            var originX = 0f;
            var originZ = 0f;
            if (worldTileStream != null)
            {
                var session = worldTileStream.Session;
                if (session.TileSizeMeters > 0f)
                {
                    tileSize = session.TileSizeMeters;
                    originX = session.WorldOriginXZ.x;
                    originZ = session.WorldOriginXZ.y;
                }
            }

            _regionPlanner = new RegionRebakePlanner(
                tileSize,
                originX,
                regionRebakePaddingMeters,
                maxRegionSideMeters,
                fullTilePromotionFraction,
                seamReplanDistanceMeters,
                Mathf.Max(1, maxConcurrentRegionRebakes),
                originZ);
            return _regionPlanner;
        }

        private bool TryResolveTileRect(WorldTileCoord coord, out Rect rect)
        {
            if (worldTileStream != null
                && worldTileStream.TryGetTile(coord, out var tile)
                && tile.WorldRectXZ.width > 0f)
            {
                rect = tile.WorldRectXZ;
                return true;
            }

            var planner = _regionPlanner;
            if (planner == null)
            {
                rect = default;
                return false;
            }

            rect = new Rect(
                planner.TileOriginMeters + coord.X * planner.TileSizeMeters,
                planner.TileOriginZMeters + coord.Z * planner.TileSizeMeters,
                planner.TileSizeMeters,
                planner.TileSizeMeters);
            return true;
        }

        private bool TryResolveCoordForRect(Rect rect, out WorldTileCoord coord)
        {
            coord = default;
            var planner = EnsureRegionPlanner();
            if (rect.width <= 0f || rect.height <= 0f) return false;

            var size = planner.TileSizeMeters;
            var x = (int)Mathf.Floor((rect.center.x - planner.TileOriginMeters) / size);
            var z = (int)Mathf.Floor((rect.center.y - planner.TileOriginZMeters) / size);
            coord = new WorldTileCoord(x, z);
            return true;
        }

        private void LogRegionRefusedOnce(ref bool logged, string why)
        {
            if (logged) return;
            logged = true;
            Debug.LogWarning(
                "[NavMeshBake] RequestRegionRebake refused: " + why +
                ". Further refusals for this reason are not logged.", this);
        }
    }
}
