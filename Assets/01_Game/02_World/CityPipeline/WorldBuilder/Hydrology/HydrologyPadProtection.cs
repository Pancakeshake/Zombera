using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// City-pad protection for inland water. Pads stay authoritative, but protection has two tiers:
    /// the pad <b>core</b> is a hard wall that whole features are rejected against, while the
    /// <b>apron</b> and water setback are only a routing preference.
    /// <para>
    /// The split is not cosmetic. The apron footprint covers roughly a fifth of a Large map, so
    /// rejecting against it deleted every river and lake on both test seeds (rivers=0 lakes=0) while
    /// the stage still reported success. Rejection is therefore core-only; apron conflicts are left
    /// to routing avoidance plus the existing late pad re-stamping as defence in depth.
    /// </para>
    /// <para>
    /// Protection is enforced by <b>rejecting whole features</b>, never by clipping cells during
    /// rasterisation — clipping a selected river mid-stamp leaves a disconnected waterway. Rivers
    /// are screened by the existing <see cref="HydrologyRiverFilter.Filter"/>; lakes have no
    /// equivalent filter, so <see cref="RejectBlockedLakes"/> covers them here.
    /// </para>
    /// </summary>
    public static class HydrologyPadProtection
    {
        /// <summary>Which pad rectangle a mask covers, and therefore how it may be used.</summary>
        public enum PadFootprint
        {
            /// <summary>
            /// Pad plateau plus <see cref="CityFlattenPad.HydrologyPruneMarginMeters"/>. A small
            /// fraction of a Large map, so it is safe to REJECT whole features against.
            /// </summary>
            Core = 0,

            /// <summary>
            /// Pad plateau plus the full apron, plus the water setback. Covers ~20% of a Large map, so
            /// rejecting against it removes all inland water; it is a routing PREFERENCE only.
            /// </summary>
            Apron = 1
        }

        /// <summary>
        ///     Share of a LAKE's footprint that must sit inside protection before it is rejected. This is the
        ///     plan's "fully obstructed", not "touched": at 0.5 a lake crossing one city pad survives, which
        ///     matters because cities are sited near water by design. Rivers have their own threshold - see
        ///     <see cref="FullyObstructedRiverFraction"/>.
        /// </summary>
        public const float FullyObstructedFraction = 0.5f;

        /// <summary>
        ///     Share of a RIVER's course that must sit inside protection before the whole river is rejected:
        ///     ALL of it, because anything less is now handled downstream by splitting the river into pad-safe
        ///     runs in <c>InlandWaterFootprintPlan.AddRiverRuns</c>.
        ///     <para>
        ///     Do NOT lower this to the 0.5 used for lakes. Measured on the production seed with the cell test
        ///     in <see cref="PositionBlocked"/>: twelve rivers sat at 0%, 8%, 52%, 79%, 82%, 82%, 89%, 92%, 95%,
        ///     96%, 98% and 100% obstructed. At 0.5 that keeps TWO rivers and deletes ten whose remaining course
        ///     was perfectly renderable; at 1.0 it drops only the single river that can produce no run at all.
        ///     </para>
        /// </summary>
        public const float FullyObstructedRiverFraction = 1f;

        /// <summary>
        /// Rasterises the apron mask (the historical default). Prefer the explicit overload — the
        /// apron is far too large to reject features against.
        /// </summary>
        public static bool[] BuildMask(
            LandformField field,
            IReadOnlyList<CityFlattenPad> pads,
            float setbackMeters) =>
            BuildMask(field, pads, setbackMeters, PadFootprint.Apron);

        /// <summary>
        /// Rasterises the protection mask for the requested footprint. Returns an all-false mask when
        /// there are no pads so callers can index it unconditionally.
        /// </summary>
        public static bool[] BuildMask(
            LandformField field,
            IReadOnlyList<CityFlattenPad> pads,
            float setbackMeters,
            PadFootprint footprint)
        {
            if (field == null)
                return System.Array.Empty<bool>();

            var mask = new bool[field.Width * field.Height];
            if (pads == null || pads.Count == 0)
                return mask;

            var isCore = footprint == PadFootprint.Core;
            var margin = isCore ? 0f : Mathf.Max(0f, setbackMeters);
            for (var i = 0; i < pads.Count; i++)
            {
                var pad = pads[i];
                if (pad == null)
                    continue;
                var bounds = isCore ? pad.HydrologyPruneBoundsXZ : pad.OuterBoundsXZ;
                StampPad(mask, field, bounds, margin);
            }

            return mask;
        }

        /// <summary>
        /// Clears <paramref name="mask"/> everywhere <paramref name="coreMask"/> is set: a pad core is
        /// reclaimed land, so it must not stay in the ocean mask.
        /// <para>
        /// City pads are flattened to a target height above sea level, but the ocean mask is built from
        /// the pre-pad terrain and its coastal flood, so a low coastal pad is inside it. Every stage
        /// downstream then treated the pad as sea: the ocean carve classified its whole plateau as
        /// <see cref="WorldWaterClass.Ocean"/> and dug it to the sea floor, and the late pad stamp put
        /// the plateau back on top as a 2 m island under an ocean water plane. Measured on seed 1:
        /// pad8 plateau 462/462 cells ocean-classified.
        /// </para>
        /// <para>
        /// This is the mask-level equivalent of <see cref="HydrologyPlanFilter.PruneCityPads"/>, which
        /// has always documented this reclaim but is only ever called from tests.
        /// </para>
        /// </summary>
        public static void ClearMaskOnCore(bool[] mask, bool[] coreMask)
        {
            if (mask == null || coreMask == null)
                return;

            var count = Mathf.Min(mask.Length, coreMask.Length);
            for (var i = 0; i < count; i++)
            {
                if (coreMask[i])
                    mask[i] = false;
            }
        }

        public static int CountBlocked(bool[] mask)
        {
            if (mask == null)
                return 0;

            var count = 0;
            for (var i = 0; i < mask.Length; i++)
            {
                if (mask[i])
                    count++;
            }

            return count;
        }

        /// <summary>
        /// Drops every lake whose basin or traced outline touches a protected cell. Returns a new
        /// array; <paramref name="rejected"/> receives one diagnostic line per dropped feature.
        /// <para>
        /// Rejecting the complete record (rather than masking the flood that produced it) is
        /// deliberate: a mask-limited <see cref="LakeExtractor"/> flood yields a truncated basin,
        /// which would ship a clipped lake.
        /// </para>
        /// </summary>
        public static LakeRecord[] RejectBlockedLakes(
            LandformField field,
            LakeRecord[] lakes,
            bool[] mask,
            List<string> rejected = null)
        {
            if (lakes == null || lakes.Length == 0)
                return lakes ?? System.Array.Empty<LakeRecord>();
            if (field == null || mask == null || mask.Length == 0)
                return lakes;

            var kept = new List<LakeRecord>(lakes.Length);
            for (var i = 0; i < lakes.Length; i++)
            {
                var lake = lakes[i];
                if (lake == null)
                    continue;
                var blockedFraction = ResolveBlockedFraction(field, lake, mask);
                if (blockedFraction < FullyObstructedFraction)
                {
                    kept.Add(lake);
                    continue;
                }

                rejected?.Add(
                    $"lake {lake.StableId} is fully obstructed ({blockedFraction:P0} of its footprint " +
                    "inside city pad protection)");
            }

            return kept.ToArray();
        }

        /// <summary>
        /// Clears source/join lake links that point at rejected lakes, so retained rivers cannot
        /// reference a feature that no longer exists.
        /// </summary>
        public static void ClearDanglingLakeLinks(RiverPolyline[] rivers, LakeRecord[] lakes)
        {
            if (rivers == null || rivers.Length == 0)
                return;

            var lakeIds = new HashSet<ulong>();
            if (lakes != null)
            {
                for (var i = 0; i < lakes.Length; i++)
                {
                    if (lakes[i] != null)
                        lakeIds.Add(lakes[i].StableId);
                }
            }

            for (var i = 0; i < rivers.Length; i++)
            {
                var river = rivers[i];
                if (river == null)
                    continue;
                if (river.SourceLakeStableId != 0 && !lakeIds.Contains(river.SourceLakeStableId))
                    river.SourceLakeStableId = 0;
                if (river.JoinLakeStableId != 0 && !lakeIds.Contains(river.JoinLakeStableId))
                    river.JoinLakeStableId = 0;
            }
        }

        /// <summary>
        ///     Drops tributaries whose parent reach is no longer in the set, iterating to a fixpoint because
        ///     dropping an orphan can orphan its own children.
        ///     <para>
        ///     Parentage is linked by <c>RiverNetworkBuilder.Build</c>, and reaches are dropped LATER: whole-branch
        ///     rejection removes an obstructed reach, and coastal water can drown one outright. Either leaves a
        ///     child pointing at a parent that no longer exists, which the topology gate rejects as
        ///     "tributary parent reach is missing" - a false failure, because the network is still consistent,
        ///     just shorter. Pruning is the same policy the rejection already follows: a branch is kept whole or
        ///     not at all, since a partially masked waterway would be a disconnected one.
        ///     </para>
        /// </summary>
        public static RiverPolyline[] PruneOrphanedTributaries(RiverPolyline[] rivers)
        {
            if (rivers == null || rivers.Length == 0)
                return rivers;

            var retained = new HashSet<ulong>();
            for (var i = 0; i < rivers.Length; i++)
            {
                if (rivers[i] != null)
                    retained.Add(rivers[i].StableId);
            }

            var droppedAny = false;
            var changed = true;
            while (changed)
            {
                changed = false;
                for (var i = 0; i < rivers.Length; i++)
                {
                    var river = rivers[i];
                    if (river == null || !retained.Contains(river.StableId))
                        continue;
                    if (river.ParentRiverStableId == 0 || retained.Contains(river.ParentRiverStableId))
                        continue;
                    retained.Remove(river.StableId);
                    droppedAny = true;
                    changed = true;
                }
            }

            if (!droppedAny)
                return rivers;

            var result = new List<RiverPolyline>(retained.Count);
            for (var i = 0; i < rivers.Length; i++)
            {
                if (rivers[i] != null && retained.Contains(rivers[i].StableId))
                    result.Add(rivers[i]);
            }

            return result.ToArray();
        }

        /// <summary>
        /// Share of a lake's sampled footprint (basin cells plus shoreline samples) that sits inside
        /// protection. Returned as a fraction so callers can apply the fully-obstructed threshold
        /// rather than rejecting on the first touch.
        /// </summary>
        private static float ResolveBlockedFraction(LandformField field, LakeRecord lake, bool[] mask)
        {
            var sampled = 0;
            var blocked = 0;

            var cells = lake.BasinCellCentersXZ;
            if (cells != null)
            {
                for (var c = 0; c < cells.Length; c++)
                {
                    sampled++;
                    if (PositionBlocked(field, mask, cells[c]))
                        blocked++;
                }
            }

            var outline = lake.OutlineXZ;
            if (outline != null)
            {
                // The traced outline sits on the basin edge, so test a one-cell disc to catch a pad
                // that only clips the bank.
                for (var o = 0; o < outline.Length; o++)
                {
                    sampled++;
                    if (DiscTouchesProtected(field, mask, outline[o], field.CellSize))
                        blocked++;
                }
            }

            return sampled == 0 ? 0f : blocked / (float)sampled;
        }

        /// <summary>
        ///     True when the cell CONTAINING <paramref name="worldXZ"/> is protected. The single definition of
        ///     "this point is inside protection", shared by the lake obstruction fraction, the river obstruction
        ///     counter and the footprint's pad-safe run split - so those three can never disagree about a point.
        /// </summary>
        internal static bool PositionBlocked(LandformField field, bool[] mask, Vector2 worldXZ) =>
            PositionBlocked(field.OriginXZ, field.CellSize, field.Width, field.Height, mask, worldXZ);

        /// <summary>
        ///     Grid-agnostic form, so a caller holding a <c>HydrologyPlan</c> rather than a
        ///     <c>LandformField</c> shares this arithmetic instead of restating it. Both grids index as
        ///     <c>z * width + x</c> with the same origin and cell size, which is why one definition covers both.
        /// </summary>
        internal static bool PositionBlocked(
            Vector2 originXZ,
            float cellSize,
            int width,
            int height,
            bool[] mask,
            Vector2 worldXZ)
        {
            var x = Mathf.FloorToInt((worldXZ.x - originXZ.x) / cellSize);
            var z = Mathf.FloorToInt((worldXZ.y - originXZ.y) / cellSize);
            if (x < 0 || z < 0 || x >= width || z >= height)
                return false;
            return IsBlocked(mask, z * width + x);
        }

        private static bool IsBlocked(bool[] mask, int cellIndex) =>
            mask != null && cellIndex >= 0 && cellIndex < mask.Length && mask[cellIndex];

        private static bool DiscTouchesProtected(
            LandformField field,
            bool[] mask,
            Vector2 centerXZ,
            float radiusMeters)
        {
            var radius = Mathf.Max(0f, radiusMeters);
            var minX = Mathf.FloorToInt((centerXZ.x - radius - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((centerXZ.x + radius - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((centerXZ.y - radius - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((centerXZ.y + radius - field.OriginXZ.y) / field.CellSize);
            var radiusSq = radius * radius;

            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    if (!IsBlocked(mask, field.Index(x, z)))
                        continue;
                    if ((field.CellCenterXZ(x, z) - centerXZ).sqrMagnitude <= radiusSq)
                        return true;
                }
            }

            return false;
        }

        private static void StampPad(bool[] mask, LandformField field, Rect boundsXZ, float setback)
        {
            var minX = Mathf.FloorToInt((boundsXZ.xMin - setback - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((boundsXZ.xMax + setback - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((boundsXZ.yMin - setback - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((boundsXZ.yMax + setback - field.OriginXZ.y) / field.CellSize);

            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;

                    var center = field.CellCenterXZ(x, z);
                    if (center.x < boundsXZ.xMin - setback || center.x > boundsXZ.xMax + setback ||
                        center.y < boundsXZ.yMin - setback || center.y > boundsXZ.yMax + setback)
                        continue;

                    mask[field.Index(x, z)] = true;
                }
            }
        }
    }
}
