// StreamingNavMeshTileService.RegionRebake.Jobs.cs
// Value types the region rebake planner hands to the service: the seam-edge flags, the min/max box
// the planner does its arithmetic in, and the planned job itself. Split from
// StreamingNavMeshTileService.RegionRebake.Plan.cs only to keep each file inside the 500-line limit.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.NavMeshRegions;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>Which 1 km tile edges a completed region comes within the seam distance of.</summary>
        [Flags]
        public enum SeamReplanEdges
        {
            None = 0,

            /// <summary>The +Z edge of the tile.</summary>
            North = 1,

            /// <summary>The +X edge of the tile.</summary>
            East = 2,

            /// <summary>The -Z edge of the tile.</summary>
            South = 4,

            /// <summary>The -X edge of the tile.</summary>
            West = 8
        }

        /// <summary>
        ///     An axis-aligned box in world space kept as min/max floats. Deliberately not a
        ///     <see cref="Bounds" />: every intermediate value here is produced by arithmetic, and the
        ///     planner converts once, when a job or a result needs a Unity value.
        /// </summary>
        public readonly struct RegionBox
        {
            public RegionBox(float minX, float minY, float minZ, float maxX, float maxY, float maxZ)
            {
                MinX = Math.Min(minX, maxX);
                MinY = Math.Min(minY, maxY);
                MinZ = Math.Min(minZ, maxZ);
                MaxX = Math.Max(minX, maxX);
                MaxY = Math.Max(minY, maxY);
                MaxZ = Math.Max(minZ, maxZ);
            }

            public float MinX { get; }
            public float MinY { get; }
            public float MinZ { get; }
            public float MaxX { get; }
            public float MaxY { get; }
            public float MaxZ { get; }

            public float WidthX => MaxX - MinX;
            public float DepthZ => MaxZ - MinZ;
            public float AreaXz => WidthX * DepthZ;

            /// <summary>True when the box carries no XZ area, so there is nothing to rebake.</summary>
            public bool IsEmptyXz => WidthX <= 0f || DepthZ <= 0f;

            public static RegionBox FromBounds(Bounds bounds)
            {
                return new RegionBox(
                    bounds.min.x, bounds.min.y, bounds.min.z,
                    bounds.max.x, bounds.max.y, bounds.max.z);
            }

            public Bounds ToBounds()
            {
                var center = new Vector3((MinX + MaxX) * 0.5f, (MinY + MaxY) * 0.5f, (MinZ + MaxZ) * 0.5f);
                var size = new Vector3(WidthX, MaxY - MinY, DepthZ);
                return new Bounds(center, size);
            }

            /// <summary>Grows the XZ extents. The Y range is never padded.</summary>
            public RegionBox PadXz(float padding)
            {
                if (padding <= 0f) return this;
                return new RegionBox(MinX - padding, MinY, MinZ - padding, MaxX + padding, MaxY, MaxZ + padding);
            }

            public RegionBox OffsetXz(float dx, float dz)
            {
                return new RegionBox(MinX + dx, MinY, MinZ + dz, MaxX + dx, MaxY, MaxZ + dz);
            }

            /// <summary>
            ///     The overlap with an XZ rectangle, keeping this box's Y range. Returns an empty box
            ///     when the two do not overlap, so a caller needs no separate intersection test.
            /// </summary>
            public RegionBox ClipXz(float minX, float minZ, float maxX, float maxZ)
            {
                var x0 = Math.Max(MinX, minX);
                var x1 = Math.Min(MaxX, maxX);
                var z0 = Math.Max(MinZ, minZ);
                var z1 = Math.Min(MaxZ, maxZ);
                if (x1 <= x0 || z1 <= z0) return default;

                return new RegionBox(x0, MinY, z0, x1, MaxY, z1);
            }

            public static RegionBox Union(RegionBox a, RegionBox b)
            {
                if (a.IsEmptyXz) return b;
                if (b.IsEmptyXz) return a;

                return new RegionBox(
                    Math.Min(a.MinX, b.MinX), Math.Min(a.MinY, b.MinY), Math.Min(a.MinZ, b.MinZ),
                    Math.Max(a.MaxX, b.MaxX), Math.Max(a.MaxY, b.MaxY), Math.Max(a.MaxZ, b.MaxZ));
            }

            public override string ToString()
            {
                return "x[" + MinX + ".." + MaxX + "] y[" + MinY + ".." + MaxY + "] z[" + MinZ + ".." + MaxZ + "]";
            }
        }

        /// <summary>
        ///     One request id's padded world region and the number of tile regions it still needs. Private
        ///     state of <see cref="RegionRebakePlanner" />, kept here only to stay inside the 500-line rule.
        /// </summary>
        private sealed class RegionRequestRecord
        {
            public RegionRequestRecord(RegionBox worldRegion, NavMeshRegionReason reason)
            {
                WorldRegion = worldRegion;
                Reason = reason;
                RegionCount = 0;
            }

            public RegionBox WorldRegion;
            public NavMeshRegionReason Reason;

            /// <summary>How many tile regions still have to finish before this id is complete.</summary>
            public int RegionCount;
        }

        /// <summary>One not-yet-started region on one tile, with every request id it will complete.</summary>
        private sealed class PendingRegion
        {
            public PendingRegion(WorldTileCoord coord, NavMeshRegionReason reason)
            {
                Coord = coord;
                Reason = reason;
            }

            public WorldTileCoord Coord { get; }
            public NavMeshRegionReason Reason { get; }
            public readonly List<int> RequestIds = new(4);
            public RegionBox WorldRegion;

            public void Merge(RegionBox piece, int requestId)
            {
                WorldRegion = WorldRegion.IsEmptyXz ? piece : RegionBox.Union(WorldRegion, piece);
                RequestIds.Add(requestId);
            }

            public bool RemoveRequest(int requestId)
            {
                return RequestIds.Remove(requestId);
            }
        }

        /// <summary>One planned rebake: a dirty sub-rectangle of one 1 km tile.</summary>
        public sealed class TileRegionJob
        {
            private readonly List<int> _requestIds;

            internal TileRegionJob(
                WorldTileCoord coord,
                Bounds worldBounds,
                Bounds localBounds,
                bool promoteToFullTile,
                SeamReplanEdges replanSeamEdges,
                NavMeshRegionReason reason,
                List<int> requestIds)
            {
                Coord = coord;
                WorldBounds = worldBounds;
                LocalBounds = localBounds;
                PromoteToFullTile = promoteToFullTile;
                ReplanSeamEdges = replanSeamEdges;
                Reason = reason;
                _requestIds = requestIds;
            }

            public WorldTileCoord Coord { get; }

            /// <summary>The coalesced dirty region, in world space. This is what results report.</summary>
            public Bounds WorldBounds { get; }

            /// <summary>
            ///     The requested dirty region, relative to the tile origin: planning and diagnostics only,
            ///     because the executor bakes the whole padded tile. Widened to the whole tile when promoted.
            /// </summary>
            public Bounds LocalBounds { get; }

            /// <summary>True when the service must rebake the whole tile instead of a sub-region.</summary>
            public bool PromoteToFullTile { get; }

            /// <summary>Edges whose seam links must be re-planned once this job completes.</summary>
            public SeamReplanEdges ReplanSeamEdges { get; }

            public NavMeshRegionReason Reason { get; }

            /// <summary>Every request id that must complete with this job's result.</summary>
            public IReadOnlyList<int> RequestIds => _requestIds;

            public bool ReplansAnySeam => ReplanSeamEdges != SeamReplanEdges.None;

            internal void RemoveRequest(int requestId)
            {
                _requestIds.Remove(requestId);
            }

            public override string ToString()
            {
                return "region job " + Coord + " " + LocalBounds + (PromoteToFullTile ? " full" : string.Empty) +
                       " ids=" + _requestIds.Count;
            }
        }
    }
}
