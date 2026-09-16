using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Validates complete river branches without manufacturing disconnected fragments.</summary>
    public static class HydrologyRiverFilter
    {
        public static RiverPolyline[] Filter(
            LandformField field,
            RiverPolyline[] rivers,
            bool[] placementMask,
            HydrologyProfile profile)
        {
            return Filter(field, rivers, placementMask, null, profile);
        }

        public static RiverPolyline[] Filter(
            LandformField field,
            RiverPolyline[] rivers,
            bool[] placementMask,
            bool[] oceanMask,
            HydrologyProfile profile) =>
            Filter(field, rivers, placementMask, oceanMask, profile, rejected: null);

        /// <summary>
        /// Rejects only rivers that are FULLY obstructed — at least
        /// <paramref name="blockedPointFraction"/> of their control points inside protection — which is
        /// the plan's wording ("reject fully-obstructed candidates"). Rejecting on ANY touch is
        /// unusable: cities are sited near water by design, so every river touches a
        /// pad core, and rejecting on touch produced rivers=0 on both test seeds while the stage still
        /// reported success.
        /// </summary>
        public static RiverPolyline[] FilterFullyObstructed(
            LandformField field,
            RiverPolyline[] rivers,
            bool[] placementMask,
            bool[] oceanMask,
            HydrologyProfile profile,
            float blockedPointFraction,
            List<string> rejected)
        {
            if (rivers == null || rivers.Length == 0 || field == null || placementMask == null || profile == null)
                return rivers ?? System.Array.Empty<RiverPolyline>();

            var threshold = Mathf.Clamp01(blockedPointFraction);
            var kept = new List<RiverPolyline>(rivers.Length);
            RiverPolyline leastObstructed = null;
            var leastFraction = float.PositiveInfinity;
            var leastBlocked = 0;
            var leastTotal = 0;
            for (var i = 0; i < rivers.Length; i++)
            {
                var river = rivers[i];
                // Degenerate branches are left alone: they are not this filter's business and the
                // carver skips them anyway.
                if (river?.PointsXZ == null || river.PointsXZ.Length == 0)
                {
                    if (river != null)
                        kept.Add(river);
                    continue;
                }

                var blocked = CountBlockedPoints(river, field, placementMask);
                if (blocked / (float)river.PointsXZ.Length < threshold)
                {
                    kept.Add(river);
                    continue;
                }

                // Track the closest near-miss so a network can never be emptied. Topography decides
                // where a river may flow, so when the terrain funnels every candidate through a city
                // there is no pad-free river to find; deleting the whole network is a worse outcome
                // than shipping the least-obstructed one with a diagnostic. Without this, seed 1 lost
                // BOTH rivers to this rule and rendered a world with no rivers at all.
                //
                // Ranked by blocked FRACTION, not blocked count: an absolute count favours the shortest
                // branch, and seed 1 has a 3-control stub that is 3/3 obstructed next to a real 61-control
                // river at 33/61. The stub won on count and was kept, which is the opposite of useful.
                var fraction = blocked / (float)river.PointsXZ.Length;
                if (leastObstructed == null ||
                    fraction < leastFraction - 0.0001f ||
                    (Mathf.Abs(fraction - leastFraction) <= 0.0001f && river.PointsXZ.Length > leastTotal))
                {
                    leastObstructed = river;
                    leastFraction = fraction;
                    leastBlocked = blocked;
                    leastTotal = river.PointsXZ.Length;
                }

                rejected?.Add(
                    $"river {river.StableId} is fully obstructed ({blocked}/{river.PointsXZ.Length} " +
                    "control points inside city pad protection)");
            }

            if (kept.Count == 0 && leastObstructed != null)
            {
                kept.Add(leastObstructed);
                rejected?.Add(
                    $"kept river {leastObstructed.StableId} as the least-obstructed candidate " +
                    $"({leastBlocked}/{leastTotal} control points inside city pad protection): rejecting " +
                    "it too would leave the world with no rivers, and river courses are set by topography " +
                    "rather than by pad placement");
            }

            return kept.ToArray();
        }

        private static int CountBlockedPoints(
            RiverPolyline river,
            LandformField field,
            bool[] placementMask)
        {
            // TEST THE CONTAINING CELL, via the one shared definition of "inside protection".
            //
            // Two earlier versions of this measurer were both wrong, in opposite directions:
            //   * a disc of radius width * 0.5 made the verdict scale with the river's width, so widening a
            //     river silently deleted it - at 40 m width the seed-1 network fell from 10 rivers to 2;
            //   * a disc of radius 1 m, chosen to stop that, tested NO CELL AT ALL on a 15 m grid: a control
            //     point's own cell centre is up to ~10.6 m away, so every candidate failed `delta > radius` and
            //     the count was always zero. The filter therefore never rejected anything, while the footprint
            //     split - which does test the containing cell - went on splitting rivers into runs that nothing
            //     could render. That mismatch is why the plan promised 12 rivers and drew 9.7% of them.
            //
            // Pad protection for the bed itself is unchanged either way: the carve still honours the exclusion
            // mask, so no bed is ever dug inside a pad.
            var blocked = 0;
            for (var p = 0; p < river.PointsXZ.Length; p++)
            {
                if (HydrologyPadProtection.PositionBlocked(field, placementMask, river.PointsXZ[p]))
                    blocked++;
            }

            return blocked;
        }

        /// <summary>
        /// Overload that records why each branch was dropped. Rejection is silent in the returned
        /// array by design, so a caller that needs to report it (the solver's diagnostics) must ask -
        /// without this, dropped rivers are indistinguishable from rivers that were never built.
        /// </summary>
        public static RiverPolyline[] Filter(
            LandformField field,
            RiverPolyline[] rivers,
            bool[] placementMask,
            bool[] oceanMask,
            HydrologyProfile profile,
            List<string> rejected)
        {
            if (rivers == null || rivers.Length == 0 || field == null || placementMask == null || profile == null)
                return rivers ?? System.Array.Empty<RiverPolyline>();

            var kept = new List<RiverPolyline>(rivers.Length);
            for (var i = 0; i < rivers.Length; i++)
            {
                var river = rivers[i];
                if (RiverFitsMask(river, field, placementMask, oceanMask))
                {
                    kept.Add(river);
                    continue;
                }

                rejected?.Add($"river {(river == null ? 0UL : river.StableId)} intersects a city pad protection area");
            }

            return kept.ToArray();
        }

        public static bool RiverOverlapsMask(RiverPolyline river, LandformField field, bool[] placementMask)
        {
            if (river?.PointsXZ == null || placementMask == null || field == null)
                return false;
            for (var i = 0; i < river.PointsXZ.Length; i++)
            {
                var width = i < river.WidthMeters.Length ? river.WidthMeters[i] : 8f;
                if (DiscOverlapsMask(river.PointsXZ[i], Mathf.Max(1f, width) * 0.5f, field, placementMask))
                    return true;
            }
            return false;
        }

        private static bool RiverFitsMask(
            RiverPolyline river,
            LandformField field,
            bool[] placementMask,
            bool[] oceanMask)
        {
            if (river?.PointsXZ == null || river.PointsXZ.Length < 2)
                return false;
            for (var i = 0; i < river.PointsXZ.Length; i++)
            {
                var width = i < river.WidthMeters.Length ? river.WidthMeters[i] : 8f;
                var allowOcean = river.HasOceanMouth && i == river.PointsXZ.Length - 1;
                if (DiscOverlapsMask(river.PointsXZ[i], Mathf.Max(1f, width) * 0.5f, field, placementMask, oceanMask, allowOcean))
                    return false;
            }
            return true;
        }

        private static bool DiscOverlapsMask(
            Vector2 centerXZ,
            float radiusMeters,
            LandformField field,
            bool[] placementMask,
            bool[] oceanMask = null,
            bool allowOceanOverlap = false)
        {
            var radiusSq = radiusMeters * radiusMeters;
            var minX = Mathf.FloorToInt((centerXZ.x - radiusMeters - field.OriginXZ.x) / field.CellSize);
            var maxX = Mathf.CeilToInt((centerXZ.x + radiusMeters - field.OriginXZ.x) / field.CellSize);
            var minZ = Mathf.FloorToInt((centerXZ.y - radiusMeters - field.OriginXZ.y) / field.CellSize);
            var maxZ = Mathf.CeilToInt((centerXZ.y + radiusMeters - field.OriginXZ.y) / field.CellSize);
            for (var z = minZ; z <= maxZ; z++)
            {
                for (var x = minX; x <= maxX; x++)
                {
                    if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                        continue;
                    var cell = field.CellCenterXZ(x, z);
                    var delta = cell - centerXZ;
                    if (delta.sqrMagnitude > radiusSq)
                        continue;
                    var index = field.Index(x, z);
                    if (index < placementMask.Length && placementMask[index] &&
                        !(allowOceanOverlap && oceanMask != null && index < oceanMask.Length && oceanMask[index]))
                        return true;
                }
            }
            return false;
        }
    }
}
