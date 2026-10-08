using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Decides where a sidewalk band is interrupted by a road that passes through it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS IS NOT A ROAD-CLASS TEST. The perimeter sidewalk already broke at highway
    ///         exits, through <see cref="CityPerimeterSidewalkHighwayCapUtility"/>, which returns false
    ///         for every class except <see cref="RoadClass.Highway"/>. Measured on the junction bench:
    ///         the city contains one highway and its interior streets are all 10 m wide, so the band
    ///         was cut at essentially nothing. The remaining exits left the kerb marching straight
    ///         across the mouth of the road - 732 raised sidewalk vertices standing on a carriageway,
    ///         in 229 separate 8 m clusters ringing the city at XZ ~ +/-250, which is its perimeter.
    ///     </para>
    ///     <para>
    ///         A class test cannot be the right shape for this. What makes a band stop is that a road
    ///         is physically THERE, and that is a property of the geometry, not of a label: a local
    ///         street leaving the city needs the same gap as a highway leaving it, and a road joining
    ///         two blocks needs one too.
    ///     </para>
    /// </remarks>
    internal static class RoadBandCrossingUtility
    {
        /// <summary>Extra width beyond the carriageway, so a cut clears the kerb line too.</summary>
        private const float ClearanceMeters = 0.5f;

        /// <summary>How finely a band is walked when looking for a crossing. 0.25 m is well inside
        /// the narrowest band the settings can produce.</summary>
        private const float SampleMeters = 0.25f;

        /// <summary>
        ///     True when <paramref name="roadPoints"/> passes through the band between
        ///     <paramref name="outerPoint"/> (lot side) and <paramref name="innerPoint"/> (road side).
        /// </summary>
        /// <remarks>
        ///     A road "passes through" when its carriageway reaches the band's mid-line <em>and</em>
        ///     the band's far side is still on the same side of that road as the near side. The second
        ///     half is what separates a road crossing the band from a road merely running alongside it:
        ///     a road parallel to the band is within half a width of the mid-line for its whole length,
        ///     but the band never ends up on its far side, so it is not a crossing.
        /// </remarks>
        internal static bool Crosses(
            Vector2 outerPoint,
            Vector2 innerPoint,
            IReadOnlyList<RoadPolyline> roads,
            float halfWidthMeters)
        {
            if (roads == null || roads.Count == 0 || halfWidthMeters <= 0f)
                return false;

            var toOuter = outerPoint - innerPoint;
            var spanLength = toOuter.magnitude;
            if (spanLength < 0.01f)
                return false;

            var mid = (outerPoint + innerPoint) * 0.5f;
            var reach = halfWidthMeters + ClearanceMeters;
            var reachSq = reach * reach;

            var steps = Mathf.Clamp(Mathf.CeilToInt(spanLength / SampleMeters), 2, 24);
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                // Nearest approach of this road to the band's mid-line.
                var midDistanceSq = NearestDistanceSq(road.pointsXZ, mid);
                if (midDistanceSq > reachSq)
                    continue;                                    // road is clear of the band here

                // The band must end up on the far side of the road. Walk the band and take the
                // greatest signed distance reached; if it changes sign the road is threaded through.
                var innerSide = SignedDistance(road.pointsXZ, innerPoint);
                for (var s = 1; s <= steps; s++)
                {
                    var t = s / (float)steps;
                    var sample = Vector2.Lerp(innerPoint, outerPoint, t);
                    var side = SignedDistance(road.pointsXZ, sample);
                    if (side == 0f || innerSide == 0f)
                        continue;
                    if (side * innerSide < 0f)
                        return true;                             // crossed to the other side
                }
            }

            return false;
        }

        /// <summary>
        ///     Splits a band run at every crossing, and splits the matching road-side run at the same
        ///     indices so the two stay in lockstep one vertex per station.
        /// </summary>
        /// <remarks>
        ///     Both runs are cut at the same station indices and each surviving run is closed with the
        ///     crossing point itself, so a cut band ends flush against the carriageway rather than
        ///     stopping at the last station before it. An empty result means the whole run is road.
        /// </remarks>
        internal static List<List<Vector2>> SplitAtCrossings(
            IReadOnlyList<Vector2> outerRun,
            IReadOnlyList<Vector2> innerRun,
            IReadOnlyList<RoadPolyline> roads,
            float halfWidthMeters,
            List<List<Vector2>> outerResults,
            List<List<Vector2>> innerResults)
        {
            outerResults.Clear();
            innerResults.Clear();
            if (outerRun == null || outerRun.Count < 2 || innerRun == null)
                return outerResults;

            var count = Mathf.Min(outerRun.Count, innerRun.Count);
            var currentOuter = new List<Vector2>(32);
            var currentInner = new List<Vector2>(32);

            for (var i = 0; i < count; i++)
            {
                if (Crosses(outerRun[i], innerRun[i], roads, halfWidthMeters))
                {
                    // Close the run being cut with this station, so it reaches the road edge.
                    AppendIfNew(currentOuter, outerRun[i]);
                    AppendIfNew(currentInner, innerRun[i]);
                    Flush(outerResults, innerResults, ref currentOuter, ref currentInner);
                    continue;
                }

                AppendIfNew(currentOuter, outerRun[i]);
                AppendIfNew(currentInner, innerRun[i]);
            }

            Flush(outerResults, innerResults, ref currentOuter, ref currentInner);
            return outerResults;
        }

        private static void Flush(
            List<List<Vector2>> outerResults,
            List<List<Vector2>> innerResults,
            ref List<Vector2> outer,
            ref List<Vector2> inner)
        {
            if (outer.Count >= 2 && inner.Count >= 2)
            {
                outerResults.Add(outer);
                innerResults.Add(inner);
            }

            outer = new List<Vector2>(32);
            inner = new List<Vector2>(32);
        }

        private static void AppendIfNew(List<Vector2> run, Vector2 point)
        {
            if (run.Count > 0 && (run[^1] - point).sqrMagnitude < 0.0001f)
                return;
            run.Add(point);
        }

        private static float NearestDistanceSq(IReadOnlyList<Vector2> polyline, Vector2 point)
        {
            var best = float.MaxValue;
            for (var i = 0; i < polyline.Count - 1; i++)
            {
                var d = DistanceSqToSegment(point, polyline[i], polyline[i + 1]);
                if (d < best)
                    best = d;
            }

            return best;
        }

        /// <summary>
        ///     Signed distance to the nearest segment: positive on the LEFT of the segment's direction,
        ///     negative on the right. Only the sign matters here, and it is stable along a polyline
        ///     because the nearest segment is the one the point faces.
        /// </summary>
        private static float SignedDistance(IReadOnlyList<Vector2> polyline, Vector2 point)
        {
            var best = float.MaxValue;
            var sign = 0f;

            for (var i = 0; i < polyline.Count - 1; i++)
            {
                var a = polyline[i];
                var b = polyline[i + 1];
                var d = DistanceSqToSegment(point, a, b);
                if (d >= best)
                    continue;

                best = d;
                var ab = b - a;
                var cross = ab.x * (point.y - a.y) - ab.y * (point.x - a.x);
                sign = cross >= 0f ? 1f : -1f;
            }

            return best == float.MaxValue ? 0f : sign * Mathf.Sqrt(best);
        }

        private static float DistanceSqToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f)
                return (point - a).sqrMagnitude;

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lenSq);
            return (point - (a + ab * t)).sqrMagnitude;
        }
    }
}
