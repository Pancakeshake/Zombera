using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Highway classification for <see cref="CityPerimeterSidewalkBuilder"/>: which outline edges a
    ///     highway runs out along, and whether the sidewalk band at a given station is under one.
    /// </summary>
    internal static class CityPerimeterSidewalkHighwayCapUtility
    {
        internal static bool IsOutboundHighwayEdge(
            Vector2 a,
            Vector2 b,
            IReadOnlyList<RoadPolyline> roads,
            Vector2 cityCenter)
        {
            if (!IsHighwaySegment(a, b, roads))
                return false;

            var mid = (a + b) * 0.5f;
            var midDist = (mid - cityCenter).sqrMagnitude;
            return midDist >= (a - cityCenter).sqrMagnitude && midDist >= (b - cityCenter).sqrMagnitude;
        }

        /// <summary>
        ///     Whether a highway carriageway covers the sidewalk band at this station.
        /// </summary>
        /// <remarks>
        ///     This is what decides where the pavement RAMPS. The band is already interrupted where a
        ///     carriageway crosses it — the block layout leaves a hole there — so the run ends that abut
        ///     that hole are its cut ends, and they are the ones that need to walk down into the ground
        ///     instead of stopping in a square step. Testing the BAND rather than the outline point matters:
        ///     the band is offset outward from the outline, and the cut ends sit inside the carriageway's
        ///     footprint while the outline they belong to does not.
        /// </remarks>
        internal static bool IsBandAtHighway(
            Vector2 station,
            Vector2 outward,
            float bandInnerOffset,
            float bandOuterOffset,
            IReadOnlyList<RoadPolyline> roads)
        {
            if (roads == null || roads.Count == 0)
                return false;

            var inner = Mathf.Min(bandInnerOffset, bandOuterOffset);
            var outer = Mathf.Max(bandInnerOffset, bandOuterOffset);

            for (var k = 0; k <= 2; k++)
            {
                var sample = station + outward * Mathf.Lerp(inner, outer, k * 0.5f);
                if (IsCoveredByCarriageway(sample, roads))
                    return true;
            }

            return false;
        }

        /// <summary>Whether any highway carriageway covers this point.</summary>
        private static bool IsCoveredByCarriageway(Vector2 point, IReadOnlyList<RoadPolyline> roads)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var halfWidth = Mathf.Max(road.widthMeters * 0.5f, 1f);
                for (var p = 0; p < road.pointsXZ.Count - 1; p++)
                {
                    if (DistancePointToSegment(point, road.pointsXZ[p], road.pointsXZ[p + 1]) <= halfWidth)
                        return true;
                }
            }

            return false;
        }

        private static bool IsHighwaySegment(Vector2 a, Vector2 b, IReadOnlyList<RoadPolyline> roads)
        {
            if (roads == null)
                return false;

            var mid = (a + b) * 0.5f;
            var span = Vector2.Distance(a, b);
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                for (var p = 0; p < road.pointsXZ.Count - 1; p++)
                {
                    if (DistancePointToSegment(mid, road.pointsXZ[p], road.pointsXZ[p + 1]) <=
                        Mathf.Max(road.widthMeters * 0.5f, 4f) + span * 0.5f)
                        return true;
                }
            }

            return false;
        }

        private static float DistancePointToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f)
                return Vector2.Distance(point, a);

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lenSq);
            return Vector2.Distance(point, a + ab * t);
        }
    }
}
