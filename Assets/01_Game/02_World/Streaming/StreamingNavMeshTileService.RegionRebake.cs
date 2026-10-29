// StreamingNavMeshTileService.RegionRebake.cs
// The runtime half of "rebake just this patch": RequestRegionRebake, the tile-content provider gate, and
// the executor that runs a planned job against the tile's REGISTERED NavMeshData.
//
// Every decision (padding, split, coalescing, promotion, seam flags, deferral timers) lives in
// StreamingNavMeshTileService.RegionRebake.Plan.cs. This file only translates Unity state into that
// planner and executes what it hands back. The update itself always re-bakes the WHOLE padded tile, never
// the requested patch (see Execute.cs); the patch only picks the tile and the seam edges to re-plan. A
// tile's NavMesh is never removed or emptied, so agents keep walking while its data is updated in place.
//
// CACHE SAFETY. A tile served from the baked-NavMesh cache holds a NavMeshData owned by an asset on disk.
// Updating it in place would dirty that asset, and a later SaveAssets could persist a runtime rebake into
// the shipped cache. A region update therefore runs on an Object.Instantiate copy: the copy is registered,
// the asset's instance is removed, and RemoveTile later destroys the copy (LoadedFromCache = false) while
// the asset object itself is never destroyed.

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
        [Header("Region Rebake")]
        [Tooltip("Master switch for runtime patch rebakes (structures, terrain edits) and the tile-content " +
                 "provider gate. Off leaves the cache/bake paths exactly as they were.")]
        [SerializeField]
        private bool enableRegionRebake = true;

        [Tooltip("How far a requested patch is grown in XZ before it is baked, in metres. Y is never padded.")]
        [SerializeField]
        [Min(0f)]
        private float regionRebakePaddingMeters = 2f;

        [Tooltip("A patch whose larger XZ side exceeds this is rebaked as the whole 1 km tile instead.")]
        [SerializeField]
        [Min(8f)]
        private float maxRegionSideMeters = 180f;

        [Tooltip("A patch covering more than this fraction of a tile's XZ area is rebaked as the whole tile.")]
        [SerializeField]
        [Range(0.01f, 1f)]
        private float fullTilePromotionFraction = 0.25f;

        [Tooltip("A patch within this distance of a 1 km tile edge re-plans that edge's seam links after it " +
                 "completes, so a rebake touching the edge cannot leave the two tiles disconnected.")]
        [SerializeField]
        [Min(0f)]
        private float seamReplanDistanceMeters = 2f;

        [Tooltip("Most patch rebakes in flight at once. One keeps a region update from competing with the " +
                 "tile streamer's own async bakes for main-thread time.")]
        [SerializeField]
        [Range(1, 8)]
        private int maxConcurrentRegionRebakes = 1;

        [Tooltip("How long a tile may be deferred by a content provider before the service proceeds anyway " +
                 "with ONE warning, so a provider bug cannot block the world load.")]
        [SerializeField]
        [Min(0.1f)]
        private float tileContentFinalTimeoutSeconds = 10f;

        /// <summary>One region update running on the tile's registered data (one op per agent type).</summary>
        private sealed class PendingRegionRebake
        {
            public TileRegionJob Job;
            public float StartedAtRealtime;
            public readonly List<AsyncOperation> Operations = new(2);

            /// <summary>
            ///     The data objects this update writes to. They must outlive the operation even when the tile
            ///     is removed mid-update, so the tick (not RemoveTile) destroys them once every op is done.
            /// </summary>
            public readonly List<NavMeshData> OwnedDatas = new(2);

            /// <summary>True when the tile was removed mid-update; the result was already reported as Failed.</summary>
            public bool Abandoned;
        }

        /// <summary>Raised once per request id when its region finishes, fails or is cancelled.</summary>
        public event Action<NavMeshRegionResult> RegionRebakeCompleted;

        private RegionRebakePlanner _regionPlanner;
        private readonly List<PendingRegionRebake> _regionBakesInFlight = new(2);
        private readonly List<INavMeshTileContentProvider> _regionContentProviders = new(4);
        private readonly List<Bounds> _regionDirtyBounds = new(8);
        private readonly List<WorldTileCoord> _regionExpiredTiles = new(4);
        private readonly List<WorldTileCoord> _regionDeferredTiles = new(4);
        private readonly HashSet<INavMeshTileContentProvider> _regionFaultedProviders = new();
        private readonly HashSet<WorldTileCoord> _regionTimeoutWarned = new();
        private bool _regionBypassActive;
        private WorldTileCoord _regionBypassCoord;
        private bool _regionRefusedLoggedDisabled;
        private bool _regionRefusedLoggedDriving;
        private bool _regionRefusedLoggedState;
        private bool _regionRefusedLoggedBounds;

        /// <summary>Tile regions waiting to start, across all tiles.</summary>
        public int PendingRegionRebakeCount => _regionPlanner != null ? _regionPlanner.PendingRegionTotal : 0;

        /// <summary>Region jobs currently baking.</summary>
        public int InFlightRegionRebakeCount => _regionPlanner != null ? _regionPlanner.InFlightCount : 0;

        /// <summary>Tiles held back by a content provider.</summary>
        public int DeferredTileCount => _regionPlanner != null ? _regionPlanner.DeferredTileCount : 0;

        // ------------------------------------------------------------------ public API

        /// <summary>
        ///     Requests a patch rebake of the tile NavMesh under <paramref name="worldBounds" />. Returns the
        ///     request id, or -1 when the service is not driving the runtime NavMesh, the game is not in an
        ///     allowed state, the feature is off, or the bounds are degenerate/implausibly large.
        /// </summary>
        public int RequestRegionRebake(Bounds worldBounds, NavMeshRegionReason reason)
        {
            if (!enableRegionRebake)
            {
                LogRegionRefusedOnce(ref _regionRefusedLoggedDisabled, "region rebake is disabled");
                return -1;
            }

            if (!IsDrivingRuntimeNavMesh)
            {
                LogRegionRefusedOnce(ref _regionRefusedLoggedDriving, "this service is not driving the runtime NavMesh");
                return -1;
            }

            if (!IsWorldSessionStateForNavMeshWork())
            {
                LogRegionRefusedOnce(ref _regionRefusedLoggedState, "the game is not in LoadingWorld/Playing/Paused");
                return -1;
            }

            var requestId = EnsureRegionPlanner().Submit(worldBounds, reason);
            if (requestId < 0)
                LogRegionRefusedOnce(ref _regionRefusedLoggedBounds, "the bounds carry no XZ area or span too many tiles");
            return requestId;
        }

        /// <summary>True while the id still needs at least one region to finish.</summary>
        public bool IsRegionRebakePending(int requestId) => _regionPlanner != null && _regionPlanner.IsPending(requestId);

        /// <summary>
        ///     Drops a pending request and reports it as Cancelled. True when it was still pending.
        /// </summary>
        public bool CancelRegionRebake(int requestId)
        {
            var planner = _regionPlanner;
            if (planner == null) return false;
            if (!planner.TryGetRequest(requestId, out var bounds, out _)) return false;
            if (!planner.Cancel(requestId)) return false;

            RegionRebakeCompleted?.Invoke(
                new NavMeshRegionResult(requestId, bounds, NavMeshRegionStatus.Cancelled, false, 0f, null));
            return true;
        }

        /// <summary>Registers a per-tile content provider. Registering the same provider twice is a no-op.</summary>
        public void RegisterTileContentProvider(INavMeshTileContentProvider provider)
        {
            if (provider == null) return;
            if (_regionContentProviders.Contains(provider)) return;
            _regionContentProviders.Add(provider);
        }

        /// <summary>Unregisters a provider and releases any tile it was the last blocker for.</summary>
        public void UnregisterTileContentProvider(INavMeshTileContentProvider provider)
        {
            if (provider == null) return;
            _regionFaultedProviders.Remove(provider);
            if (!_regionContentProviders.Remove(provider)) return;

            var planner = _regionPlanner;
            if (planner == null || planner.DeferredTileCount == 0) return;
            ReleaseDeferralsWithNoBlockingProvider(planner);
        }

        /// <summary>
        ///     A provider says the tile's content is final. Releases its deferral and re-enters the tile
        ///     pipeline (cache registration or bake queue) if that tile is not registered yet.
        /// </summary>
        public void NotifyTileContentFinal(Rect tileWorldRectXZ)
        {
            var planner = _regionPlanner;
            if (planner == null) return;
            if (!TryResolveCoordForRect(tileWorldRectXZ, out var coord)) return;

            planner.Release(coord);
            ReenterTilePipeline(coord, false);
        }

        // ------------------------------------------------------------------ tile pipeline gate

        /// <summary>
        ///     The gate the tile pipeline calls before it preloads, registers or bakes a tile. False means a
        ///     content provider still owns the tile: the tile is deferred and this pass must skip it.
        /// </summary>
        private bool IsTileContentFinalForRegionBake(WorldTileInfo tile)
        {
            if (!enableRegionRebake) return true;
            if (_regionContentProviders.Count == 0) return true;
            if (IsRegionGateBypassed(tile.Coord)) return true;

            var rect = tile.WorldRectXZ;
            for (var i = 0; i < _regionContentProviders.Count; i++)
            {
                var provider = _regionContentProviders[i];
                if (provider == null) continue;
                if (IsProviderFinal(provider, rect)) continue;

                EnsureRegionPlanner().Defer(tile.Coord, Time.unscaledTime);
                return false;
            }

            return true;
        }

        private bool IsProviderFinal(INavMeshTileContentProvider provider, Rect tileRect)
        {
            try
            {
                return provider.IsTileContentFinal(tileRect);
            }
            catch (Exception exception)
            {
                if (_regionFaultedProviders.Add(provider))
                {
                    Debug.LogWarning(
                        "[NavMeshBake] A tile content provider threw from IsTileContentFinal; treating it as " +
                        "final from now on: " + exception.Message, this);
                }

                return true;
            }
        }

        private bool IsRegionGateBypassed(WorldTileCoord coord)
        {
            return _regionBypassActive && _regionBypassCoord == coord;
        }

        private bool AreAllTileProvidersFinal(Rect tileRect)
        {
            for (var i = 0; i < _regionContentProviders.Count; i++)
            {
                var provider = _regionContentProviders[i];
                if (provider == null) continue;
                if (!IsProviderFinal(provider, tileRect)) return false;
            }

            return true;
        }

        /// <summary>
        ///     Called from <c>OnTileNavMeshRegistered</c> for a cache hit and a fresh bake alike: releases the
        ///     regions held for this tile and submits every provider's dirty regions.
        /// </summary>
        private void OnTileRegisteredForRegionRebake(WorldTileCoord coord)
        {
            if (!enableRegionRebake) return;

            var planner = EnsureRegionPlanner();
            planner.OnTileRegistered(coord);
            if (_regionContentProviders.Count == 0) return;
            if (!TryResolveTileRect(coord, out var rect)) return;

            _regionDirtyBounds.Clear();
            for (var i = 0; i < _regionContentProviders.Count; i++)
            {
                var provider = _regionContentProviders[i];
                if (provider == null) continue;

                try
                {
                    provider.CopyDirtyRegions(rect, _regionDirtyBounds);
                }
                catch (Exception exception)
                {
                    if (_regionFaultedProviders.Add(provider))
                        Debug.LogWarning("[NavMeshBake] A tile content provider threw from CopyDirtyRegions; " +
                                         "its dirty regions are skipped: " + exception.Message, this);
                }
            }

            for (var i = 0; i < _regionDirtyBounds.Count; i++)
                planner.Submit(_regionDirtyBounds[i], NavMeshRegionReason.Other);
            _regionDirtyBounds.Clear();
        }

        private void ReleaseDeferralsWithNoBlockingProvider(RegionRebakePlanner planner)
        {
            _regionDeferredTiles.Clear();
            planner.CopyDeferredTiles(_regionDeferredTiles);

            for (var i = 0; i < _regionDeferredTiles.Count; i++)
            {
                var coord = _regionDeferredTiles[i];
                if (!TryResolveTileRect(coord, out var rect)) continue;
                if (!AreAllTileProvidersFinal(rect)) continue;

                planner.Release(coord);
                ReenterTilePipeline(coord, false);
            }

            _regionDeferredTiles.Clear();
        }

        /// <summary>
        ///     Drives the tile pipeline again after a deferral ends. <see cref="EnsureTileNavMesh" /> is the
        ///     real re-entry point: it registers the cache hit or queues exactly one bake, and is a no-op for
        ///     a tile that is already registered - so a release can never bake the same tile twice.
        /// </summary>
        private void ReenterTilePipeline(WorldTileCoord coord, bool bypassProviderGate)
        {
            var previousBypassActive = _regionBypassActive;
            var previousBypassCoord = _regionBypassCoord;
            if (bypassProviderGate)
            {
                _regionBypassActive = true;
                _regionBypassCoord = coord;
            }

            try
            {
                EnsureTileNavMesh(coord);
            }
            finally
            {
                _regionBypassActive = previousBypassActive;
                _regionBypassCoord = previousBypassCoord;
            }
        }
    }
}
