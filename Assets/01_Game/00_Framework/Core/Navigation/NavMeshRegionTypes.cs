// NavMeshRegionTypes.cs
// Public vocabulary for a runtime "rebake just this patch" request against the streaming NavMesh.
//
// WHY IT LIVES IN CORE. Two callers own very different code (base building in Zombera.Gameplay and
// terrain landscaping in its own world-side assembly), and neither may reference Zombera.World. The
// request/result types and the provider interface use only Unity types, so any gameplay assembly can
// raise a request and implement the provider while the streaming service stays the sole owner of the
// actual bake.
//
// Nothing here decides anything: the region split/merge/promotion rules live in
// StreamingNavMeshTileService.RegionRebake.Plan.cs so they can be tested without Unity.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.NavMeshRegions
{
    /// <summary>Why a region rebake was requested. Diagnostic only; the rules are identical.</summary>
    public enum NavMeshRegionReason
    {
        /// <summary>A placed structure changed the walkable surface.</summary>
        Structure,

        /// <summary>Terrain was sculpted or painted.</summary>
        TerrainEdit,

        /// <summary>Any other caller.</summary>
        Other
    }

    /// <summary>How a region request ended.</summary>
    public enum NavMeshRegionStatus
    {
        Succeeded,
        Failed,
        Cancelled
    }

    /// <summary>
    ///     The outcome of one <c>RequestRegionRebake</c> id. Merged requests all receive the same
    ///     <see cref="Bounds" /> and status, because they were baked as one region.
    /// </summary>
    public readonly struct NavMeshRegionResult
    {
        public NavMeshRegionResult(
            int requestId,
            Bounds bounds,
            NavMeshRegionStatus status,
            bool promotedToFullTile,
            float elapsedMs,
            string failureReason)
        {
            RequestId = requestId;
            Bounds = bounds;
            Status = status;
            PromotedToFullTile = promotedToFullTile;
            ElapsedMs = elapsedMs;
            FailureReason = failureReason;
        }

        public readonly int RequestId;
        public readonly Bounds Bounds;
        public readonly NavMeshRegionStatus Status;
        public readonly bool PromotedToFullTile;
        public readonly float ElapsedMs;
        public readonly string FailureReason;

        public override string ToString()
        {
            return "region#" + RequestId + " " + Status + " " + Bounds.center +
                   (PromotedToFullTile ? " (full tile)" : string.Empty) +
                   (string.IsNullOrEmpty(FailureReason) ? string.Empty : " " + FailureReason);
        }
    }

    /// <summary>
    ///     Supplies the per-tile content a cached or freshly baked NavMesh cannot know about: saved
    ///     structures and saved height deltas.
    /// </summary>
    /// <remarks>
    ///     Both methods are called from the streaming service's tile pipeline, so they must be cheap and
    ///     must not touch the NavMesh. <see cref="IsTileContentFinal" /> answering false defers the
    ///     tile's bake until <c>NotifyTileContentFinal</c> or a timeout, so a provider with nothing saved
    ///     for a tile must answer true immediately - that keeps the common case free.
    /// </remarks>
    public interface INavMeshTileContentProvider
    {
        /// <summary>
        ///     False while this provider is still changing the tile (for example, reapplying saved
        ///     heights). The service defers the tile's NavMesh work until it answers true.
        /// </summary>
        bool IsTileContentFinal(Rect tileWorldRectXZ);

        /// <summary>
        ///     Appends world-space AABBs that must be region-rebaked right after the tile's NavMesh
        ///     registers, whether that registration was a cache hit or a fresh bake.
        /// </summary>
        void CopyDirtyRegions(Rect tileWorldRectXZ, List<Bounds> into);
    }
}
