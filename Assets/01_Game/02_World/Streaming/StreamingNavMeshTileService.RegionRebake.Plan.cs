// StreamingNavMeshTileService.RegionRebake.Plan.cs
// Pure planning half of the region rebake path (RequestRegionRebake). Every decision lives here:
// padding, the per-1-km-tile split, coalescing pending requests on a tile, one-in-flight-per-tile
// plus global concurrency, the full-tile promotion thresholds, the seam-edge flags, cancellation and
// the per-tile "content not final yet" deferral timers. The service partial only translates Unity
// bounds into these calls and executes what a job says.
//
// "Pure" means no scene access and no NavMesh call. Nothing here reads a Terrain, a NavMeshData, a
// Transform or the clock, so the whole rule set is exercised by the offline NUnit host.
//
// Tile geometry: tile (X, Z) covers [origin + X * size, origin + (X + 1) * size) on both axes, which
// is the grid WorldTileInfo already uses. Only X and Z are tile-local; a tile's origin has Y = 0, so
// local Y equals world Y.
//
// SeamReplanEdges, RegionBox and TileRegionJob live in StreamingNavMeshTileService.RegionRebake.Jobs.cs
// (the 500-line rule); this file holds the rules that produce them.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.NavMeshRegions;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>
        ///     All region rebake rules. Safe to use without a scene: the service feeds it world bounds
        ///     and a clock value, and executes the jobs it hands back.
        /// </summary>
        /// <remarks>
        ///     A request is padded, split across the tiles it touches and added to a pending region on each
        ///     tile. A request joins an existing pending region only when the two overlap or when their union
        ///     stays inside <c>maxRegionSideMeters</c>; otherwise it becomes a second pending region on the
        ///     same tile, so two far-apart pieces cost two small bakes instead of one full-tile bake. At most
        ///     one region per tile and <c>maxConcurrentRegionRebakes</c> overall are in flight; a request that
        ///     arrives while its tile is in flight waits in that tile's pending list and is never dropped. A
        ///     tile that has not registered yet holds its region until <see cref="OnTileRegistered" />.
        /// </remarks>
        public sealed class RegionRebakePlanner
        {
            public const float DefaultPaddingMeters = 2f;
            public const float DefaultMaxRegionSideMeters = 180f;
            public const float DefaultFullTilePromotionFraction = 0.25f;
            public const float DefaultSeamReplanDistanceMeters = 2f;
            public const int DefaultMaxConcurrentRegionRebakes = 1;

            /// <summary>A request touching more tiles than this is a caller bug, not a region.</summary>
            public const int MaxTilesPerRequest = 64;

            private readonly float _tileSize;
            private readonly float _tileOrigin;
            private readonly float _tileOriginZ;
            private readonly float _paddingMeters;
            private readonly float _maxRegionSideMeters;
            private readonly float _fullTilePromotionFraction;
            private readonly float _seamReplanDistanceMeters;
            private readonly int _maxConcurrentRegionRebakes;

            // One tile may hold SEVERAL pending regions: requests that do not overlap and whose union would
            // exceed the side limit stay separate so a 800 m-apart pair costs two small bakes instead of one
            // full-tile bake. _pendingOrder keeps them in submission order; the per-tile list is only there to
            // find the coalescing target and to drop a tile's regions in one pass.
            private readonly Dictionary<WorldTileCoord, List<PendingRegion>> _pendingByTile = new();
            private readonly List<PendingRegion> _pendingOrder = new(16);
            private readonly Dictionary<WorldTileCoord, TileRegionJob> _inFlight = new();
            private readonly HashSet<WorldTileCoord> _registered = new();
            private readonly Dictionary<WorldTileCoord, float> _deferredAt = new();
            private readonly Dictionary<int, RegionRequestRecord> _requests = new();
            private readonly List<WorldTileCoord> _pollScratch = new(8);

            private int _nextRequestId = 1;
            private int _inFlightCount;
            private int _pendingRegionCount;

            public RegionRebakePlanner(
                float tileSizeMeters = 1000f,
                float tileOriginMeters = 0f,
                float paddingMeters = DefaultPaddingMeters,
                float maxRegionSideMeters = DefaultMaxRegionSideMeters,
                float fullTilePromotionFraction = DefaultFullTilePromotionFraction,
                float seamReplanDistanceMeters = DefaultSeamReplanDistanceMeters,
                int maxConcurrentRegionRebakes = DefaultMaxConcurrentRegionRebakes,
                float tileOriginZMeters = float.NaN)
            {
                _tileSize = tileSizeMeters > 0f ? tileSizeMeters : 1000f;
                _tileOrigin = tileOriginMeters;
                _tileOriginZ = float.IsNaN(tileOriginZMeters) ? tileOriginMeters : tileOriginZMeters;
                _paddingMeters = paddingMeters > 0f ? paddingMeters : 0f;
                _maxRegionSideMeters = maxRegionSideMeters > 0f ? maxRegionSideMeters : DefaultMaxRegionSideMeters;
                _fullTilePromotionFraction = fullTilePromotionFraction > 0f
                    ? fullTilePromotionFraction
                    : DefaultFullTilePromotionFraction;
                _seamReplanDistanceMeters = seamReplanDistanceMeters >= 0f
                    ? seamReplanDistanceMeters
                    : DefaultSeamReplanDistanceMeters;
                _maxConcurrentRegionRebakes = maxConcurrentRegionRebakes >= 1 ? maxConcurrentRegionRebakes : 1;
            }

            /// <summary>Tiles that currently hold at least one pending (not started) region.</summary>
            public int PendingRegionCount => _pendingByTile.Count;

            /// <summary>
            ///     Pending regions across all tiles. Larger than <see cref="PendingRegionCount" /> when a tile
            ///     holds requests that could not be coalesced without exceeding the side limit.
            /// </summary>
            public int PendingRegionTotal => _pendingRegionCount;

            /// <summary>Regions being baked right now.</summary>
            public int InFlightCount => _inFlightCount;

            /// <summary>Request ids still waiting for at least one region to finish.</summary>
            public int PendingRequestCount => _requests.Count;

            /// <summary>Tiles currently deferred by a content provider.</summary>
            public int DeferredTileCount => _deferredAt.Count;

            public float TileSizeMeters => _tileSize;

            /// <summary>World X of tile (0, 0). Used to turn a tile Rect back into a coordinate.</summary>
            public float TileOriginMeters => _tileOrigin;

            /// <summary>World Z of tile (0, 0).</summary>
            public float TileOriginZMeters => _tileOriginZ;

            // ------------------------------------------------------------------ submitting

            /// <summary>
            ///     Pads and splits a world region and coalesces it into every tile it touches. Returns
            ///     the request id, or -1 when the bounds carry no XZ area or span an implausible number
            ///     of tiles. Requests are never refused for rate.
            /// </summary>
            public int Submit(Bounds world, NavMeshRegionReason reason)
            {
                var raw = RegionBox.FromBounds(world);
                if (raw.IsEmptyXz) return -1;

                var padded = raw.PadXz(_paddingMeters);
                if (padded.IsEmptyXz) return -1;

                var minX = TileIndexX(padded.MinX);
                var minZ = TileIndexZ(padded.MinZ);
                var maxX = TileIndexX(padded.MaxX);
                var maxZ = TileIndexZ(padded.MaxZ);
                if ((maxX - minX + 1) * (maxZ - minZ + 1) > MaxTilesPerRequest) return -1;

                var requestId = _nextRequestId;
                _requests.Add(requestId, new RegionRequestRecord(padded, reason));

                var added = false;
                for (var x = minX; x <= maxX; x++)
                for (var z = minZ; z <= maxZ; z++)
                    added |= TryAddPiece(new WorldTileCoord(x, z), padded, requestId, reason);

                if (!added)
                {
                    _requests.Remove(requestId);
                    return -1;
                }

                _nextRequestId++;
                return requestId;
            }

            private bool TryAddPiece(WorldTileCoord coord, RegionBox padded, int requestId, NavMeshRegionReason reason)
            {
                var tileMinX = TileMinX(coord);
                var tileMinZ = TileMinZ(coord);
                var piece = padded.ClipXz(tileMinX, tileMinZ, tileMinX + _tileSize, tileMinZ + _tileSize);
                if (piece.IsEmptyXz) return false;

                if (!_pendingByTile.TryGetValue(coord, out var regions))
                {
                    regions = new List<PendingRegion>(2);
                    _pendingByTile.Add(coord, regions);
                }

                var target = FindCoalesceTarget(regions, piece);
                if (target == null)
                {
                    target = new PendingRegion(coord, reason);
                    regions.Add(target);
                    _pendingOrder.Add(target);
                    _pendingRegionCount++;
                }

                target.Merge(piece, requestId);
                _requests[requestId].RegionCount++;
                return true;
            }

            /// <summary>
            ///     The pending region a new piece may join: one it overlaps, or one whose union with it stays
            ///     inside the side limit. A distant piece is deliberately NOT merged, because merging would
            ///     force a full-tile promotion and bake 1 km of untouched ground instead of two small patches.
            /// </summary>
            private PendingRegion FindCoalesceTarget(List<PendingRegion> regions, RegionBox piece)
            {
                for (var i = 0; i < regions.Count; i++)
                {
                    var region = regions[i];
                    if (OverlapsXz(region.WorldRegion, piece)) return region;

                    var union = RegionBox.Union(region.WorldRegion, piece);
                    if (union.WidthX <= _maxRegionSideMeters && union.DepthZ <= _maxRegionSideMeters)
                        return region;
                }

                return null;
            }

            private static bool OverlapsXz(RegionBox a, RegionBox b)
            {
                return a.MinX < b.MaxX && a.MaxX > b.MinX && a.MinZ < b.MaxZ && a.MaxZ > b.MinZ;
            }

            // ------------------------------------------------------------------ taking work

            /// <summary>
            ///     Starts the next eligible region: the oldest pending tile that is registered and has
            ///     nothing in flight. False when the concurrency limit is reached or nothing is ready.
            /// </summary>
            public bool TryTakeNext(out TileRegionJob job)
            {
                job = null;
                if (_inFlightCount >= _maxConcurrentRegionRebakes) return false;

                for (var i = 0; i < _pendingOrder.Count; i++)
                {
                    var region = _pendingOrder[i];
                    var coord = region.Coord;
                    if (_inFlight.ContainsKey(coord)) continue;
                    if (!_registered.Contains(coord)) continue;

                    _pendingOrder.RemoveAt(i);
                    RemoveRegionFromTile(region);

                    job = CreateJob(region);
                    _inFlight.Add(coord, job);
                    _inFlightCount++;
                    return true;
                }

                return false;
            }

            private void RemoveRegionFromTile(PendingRegion region)
            {
                _pendingRegionCount--;
                if (!_pendingByTile.TryGetValue(region.Coord, out var regions)) return;

                regions.Remove(region);
                if (regions.Count == 0) _pendingByTile.Remove(region.Coord);
            }

            private TileRegionJob CreateJob(PendingRegion region)
            {
                var tileMinX = TileMinX(region.Coord);
                var tileMinZ = TileMinZ(region.Coord);
                var local = region.WorldRegion.OffsetXz(-tileMinX, -tileMinZ);
                var promote = ShouldPromote(region.WorldRegion);
                if (promote) local = new RegionBox(0f, local.MinY, 0f, _tileSize, local.MaxY, _tileSize);

                return new TileRegionJob(
                    region.Coord,
                    region.WorldRegion.ToBounds(),
                    local.ToBounds(),
                    promote,
                    ResolveSeamEdges(region.WorldRegion, region.Coord),
                    region.Reason,
                    new List<int>(region.RequestIds));
            }

            private bool ShouldPromote(RegionBox region)
            {
                if (region.WidthX > _maxRegionSideMeters) return true;
                if (region.DepthZ > _maxRegionSideMeters) return true;
                return region.AreaXz > _fullTilePromotionFraction * _tileSize * _tileSize;
            }

            private SeamReplanEdges ResolveSeamEdges(RegionBox region, WorldTileCoord coord)
            {
                var tileMinX = TileMinX(coord);
                var tileMinZ = TileMinZ(coord);
                var flags = SeamReplanEdges.None;

                if (region.MinZ - tileMinZ <= _seamReplanDistanceMeters) flags |= SeamReplanEdges.South;
                if (tileMinZ + _tileSize - region.MaxZ <= _seamReplanDistanceMeters) flags |= SeamReplanEdges.North;
                if (region.MinX - tileMinX <= _seamReplanDistanceMeters) flags |= SeamReplanEdges.West;
                if (tileMinX + _tileSize - region.MaxX <= _seamReplanDistanceMeters) flags |= SeamReplanEdges.East;

                return flags;
            }

            // ------------------------------------------------------------------ completing

            /// <summary>
            ///     Retires a job and appends one result per still-contributing id. A job that has
            ///     already been completed, or was never taken by this planner, is ignored.
            /// </summary>
            public void Complete(
                TileRegionJob job,
                NavMeshRegionStatus status,
                float elapsedMs,
                string failureReason,
                List<NavMeshRegionResult> into)
            {
                if (job == null) return;
                if (!_inFlight.TryGetValue(job.Coord, out var current) || !ReferenceEquals(current, job)) return;

                _inFlight.Remove(job.Coord);
                _inFlightCount--;

                var ids = job.RequestIds;
                for (var i = 0; i < ids.Count; i++)
                {
                    var requestId = ids[i];
                    into?.Add(new NavMeshRegionResult(
                        requestId, job.WorldBounds, status, job.PromoteToFullTile, elapsedMs, failureReason));
                    ReleaseContribution(requestId);
                }
            }

            /// <summary>
            ///     Drops a request. True when it was pending. The tile's region is dropped only when no
            ///     other id still needs it; an in-flight bake keeps running but reports nothing for the
            ///     cancelled id.
            /// </summary>
            public bool Cancel(int requestId)
            {
                if (!_requests.ContainsKey(requestId)) return false;
                _requests.Remove(requestId);

                for (var i = _pendingOrder.Count - 1; i >= 0; i--)
                {
                    var region = _pendingOrder[i];
                    if (!region.RemoveRequest(requestId)) continue;

                    if (region.RequestIds.Count > 0) continue;
                    _pendingOrder.RemoveAt(i);
                    RemoveRegionFromTile(region);
                }

                foreach (var pair in _inFlight) pair.Value.RemoveRequest(requestId);
                return true;
            }

            /// <summary>True while the id still needs at least one region to finish.</summary>
            public bool IsPending(int requestId)
            {
                return _requests.ContainsKey(requestId);
            }

            /// <summary>The padded world region and reason a pending id was submitted with.</summary>
            public bool TryGetRequest(int requestId, out Bounds worldBounds, out NavMeshRegionReason reason)
            {
                if (_requests.TryGetValue(requestId, out var record))
                {
                    worldBounds = record.WorldRegion.ToBounds();
                    reason = record.Reason;
                    return true;
                }

                worldBounds = default;
                reason = NavMeshRegionReason.Other;
                return false;
            }

            private void ReleaseContribution(int requestId)
            {
                if (!_requests.TryGetValue(requestId, out var record)) return;
                if (record.RegionCount > 1)
                {
                    record.RegionCount--;
                    return;
                }

                _requests.Remove(requestId);
            }

            // ------------------------------------------------------------------ tile registration

            /// <summary>
            ///     Marks a tile's NavMesh as registered, releasing any region that was held for it. Also
            ///     clears a deferral, because a registered tile is no longer waiting on a provider.
            /// </summary>
            public void OnTileRegistered(WorldTileCoord coord)
            {
                _registered.Add(coord);
                _deferredAt.Remove(coord);
            }

            /// <summary>
            ///     Forgets a removed tile, so a region requested for it is held until its NavMesh registers
            ///     again instead of starting against data that no longer exists.
            /// </summary>
            public void OnTileRemoved(WorldTileCoord coord)
            {
                _registered.Remove(coord);
            }

            public bool IsTileRegistered(WorldTileCoord coord)
            {
                return _registered.Contains(coord);
            }

            // ------------------------------------------------------------------ content deferral

            /// <summary>
            ///     Records that a tile is waiting on a content provider. The first call sets the clock
            ///     value; later calls are ignored so a provider cannot extend the timeout forever.
            /// </summary>
            public void Defer(WorldTileCoord coord, float now)
            {
                if (_deferredAt.ContainsKey(coord)) return;
                _deferredAt.Add(coord, now);
            }

            public void Release(WorldTileCoord coord)
            {
                _deferredAt.Remove(coord);
            }

            public bool IsDeferred(WorldTileCoord coord)
            {
                return _deferredAt.ContainsKey(coord);
            }

            /// <summary>Appends every currently deferred tile, so a caller can re-check its providers.</summary>
            public void CopyDeferredTiles(List<WorldTileCoord> into)
            {
                if (into == null) return;
                foreach (var pair in _deferredAt) into.Add(pair.Key);
            }

            /// <summary>
            ///     Appends every tile that has been deferred for at least <paramref name="timeoutSeconds" />
            ///     and clears it, so each tile is reported exactly once. Returns the number appended.
            /// </summary>
            public int PollTimeouts(float now, float timeoutSeconds, List<WorldTileCoord> expired)
            {
                if (expired == null || _deferredAt.Count == 0) return 0;

                _pollScratch.Clear();
                foreach (var pair in _deferredAt)
                    if (now - pair.Value >= timeoutSeconds)
                        _pollScratch.Add(pair.Key);

                for (var i = 0; i < _pollScratch.Count; i++)
                {
                    _deferredAt.Remove(_pollScratch[i]);
                    expired.Add(_pollScratch[i]);
                }

                var count = _pollScratch.Count;
                _pollScratch.Clear();
                return count;
            }

            /// <summary>Drops every request, region, registration and deferral.</summary>
            public void Clear()
            {
                _pendingByTile.Clear();
                _pendingOrder.Clear();
                _inFlight.Clear();
                _registered.Clear();
                _deferredAt.Clear();
                _requests.Clear();
                _pollScratch.Clear();
                _inFlightCount = 0;
                _pendingRegionCount = 0;
            }

            // ------------------------------------------------------------------ tile arithmetic

            private int TileIndexX(float world)
            {
                return (int)Math.Floor((world - _tileOrigin) / _tileSize);
            }

            private int TileIndexZ(float world)
            {
                return (int)Math.Floor((world - _tileOriginZ) / _tileSize);
            }

            private float TileMinX(WorldTileCoord coord)
            {
                return _tileOrigin + coord.X * _tileSize;
            }

            private float TileMinZ(WorldTileCoord coord)
            {
                return _tileOriginZ + coord.Z * _tileSize;
            }
        }
    }
}
