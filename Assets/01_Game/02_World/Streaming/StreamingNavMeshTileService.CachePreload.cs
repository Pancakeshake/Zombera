using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    /// <summary>
    ///     Scope: cache-first NavMesh registration for a tile that has just become active, plus the one-shot
    ///     session-start preload that registers every candidate tile's cached NavMesh before the bake-burst cap is
    ///     applied.
    ///     <para>
    ///     It adds no bake, scheduling or streaming logic. A hit reuses the existing cache-load helpers and their
    ///     registration bookkeeping; only a genuine cache miss reaches the service's existing private
    ///     <c>QueueTileBake</c> path.
    ///     </para>
    /// </summary>
    public sealed partial class StreamingNavMeshTileService
    {
        private bool _cachePreloadAttempted;

        /// <summary>
        ///     Makes sure one just-activated tile has a registered NavMesh, without disturbing an existing
        ///     registration. Returns false when the tile is unknown/inactive or world work is gated off.
        /// </summary>
        public bool EnsureTileNavMesh(WorldTileCoord coord)
        {
            if (worldTileStream == null) return false;
            if (!IsDrivingRuntimeNavMesh) return false;
            if (!IsWorldSessionStateForNavMeshWork()) return false;
            if (!worldTileStream.TryGetTile(coord, out var tile)) return false;
            if (!IsTileTerrainActive(tile)) return false;

            // Already live: never remove/re-add it under standing agents - and a live tile must not be
            // deferred, or a provider answering about it would create a timeout for work already done.
            if (_tiles.ContainsKey(coord)) return true;

            // A content provider that is still re-applying saved structures/heights owns this tile: skip it
            // now and re-enter through this same method on NotifyTileContentFinal (or on the timeout).
            if (!IsTileContentFinalForRegionBake(tile)) return false;

            if (TryRegisterCachedTileNavMesh(tile)) return true;

            QueueTileBake(tile);
            return true;
        }

        /// <summary>
        ///     Registers the cached bake for every agent type of one tile. Returns false on a cache miss, when the
        ///     tile is inactive, or when it is already registered (no work was done in that case).
        /// </summary>
        private bool TryRegisterCachedTileNavMesh(WorldTileInfo tile)
        {
            if (!IsTileTerrainActive(tile)) return false;
            if (_tiles.ContainsKey(tile.Coord)) return false;

            EnsureSceneObjectCachesFresh();
            var planarBounds = BuildTileBounds(tile.Terrain, tile.WorldRectXZ);

            // Same bounds check and the same _tiles bookkeeping as the bake path.
            return TryRegisterAllCachedAgentTypes(tile.Coord, CollectAgentTypeIds(), planarBounds);
        }

        private static bool IsTileTerrainActive(WorldTileInfo tile)
        {
            return tile.Terrain != null
                   && tile.Terrain.terrainData != null
                   && tile.Terrain.gameObject.activeInHierarchy;
        }

        /// <summary>
        ///     Session-start preload: cache-registers every active candidate, then compacts the list down to the
        ///     tiles that still need a bake so the caller's distance sort and burst cap only cover misses. The
        ///     registration pass and its single log line run at most once per session; the compaction always runs.
        /// </summary>
        private int PreloadCachedTilesAtSessionStart(List<WorldTileInfo> candidates)
        {
            if (candidates == null || candidates.Count == 0) return 0;

            // The registration pass and its log are once-only; the compaction below still runs on every call so a
            // repeated loading burst can never re-queue a tile that is already registered (which would remove and
            // re-add it under standing agents).
            var runPreload = !_cachePreloadAttempted;
            _cachePreloadAttempted = true;

            var startedAt = Time.realtimeSinceStartup;
            var candidateCount = candidates.Count;
            var loaded = 0;
            var kept = 0;

            for (var i = 0; i < candidates.Count; i++)
            {
                var tile = candidates[i];
                if (_tiles.ContainsKey(tile.Coord)) continue;

                // A tile a content provider still owns stays in the caller's list so the ordinary streaming
                // path (or the release hook) can pick it up once the provider is done.
                if (!IsTileContentFinalForRegionBake(tile))
                {
                    candidates[kept++] = tile;
                    continue;
                }

                if (runPreload && TryRegisterCachedTileNavMesh(tile))
                {
                    loaded++;
                    continue;
                }

                candidates[kept++] = tile;
            }

            if (kept < candidates.Count)
                candidates.RemoveRange(kept, candidates.Count - kept);

            if (runPreload)
            {
                var elapsedMs = (Time.realtimeSinceStartup - startedAt) * 1000f;
                Debug.Log("[NavMeshBake] cache preload loaded=" + loaded + "/" + candidateCount +
                          " misses=" + (candidateCount - loaded) + " ms=" + elapsedMs.ToString("F1"));
            }

            return loaded;
        }
    }
}
