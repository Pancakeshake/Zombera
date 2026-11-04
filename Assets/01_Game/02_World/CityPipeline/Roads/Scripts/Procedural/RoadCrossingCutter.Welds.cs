using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Welded-terminal exemption for <see cref="RoadCrossingCutter" />. A highway dead end that stops
    ///     on another highway's bend is a joined terminal, not a crossing: the carrier's strip covers
    ///     the arm, so cutting there reopens a full-carriageway slot on the carrier's new final piece.
    /// </summary>
    /// <remarks>
    ///     The exemption needs BOTH a vertex of the road being cut and an ENDPOINT of the crossing road
    ///     within the weld radius. A true through-crossing has neither, and a highway ending on another
    ///     highway's interior segment has no shared vertex, so both still cut exactly as before. City
    ///     roads are excluded on purpose: a city arm ending on a highway is a real crossing.
    /// </remarks>
    public static partial class RoadCrossingCutter
    {
        /// <summary>Highway terminals this close are welded (same radius as the join builder and the sim).</summary>
        private const float WeldMeters = 0.5f;

        private static bool IsWeldedHighwayTerminal(
            IReadOnlyList<RoadPolyline> roads,
            int selfIndex,
            int otherIndex,
            IReadOnlyList<Vector2> other,
            Vector2 crossing)
        {
            if (roads[selfIndex] == null || roads[selfIndex].roadClass != RoadClass.Highway ||
                roads[otherIndex] == null || roads[otherIndex].roadClass != RoadClass.Highway)
                return false;

            if (!NearVertex(roads[selfIndex].pointsXZ, crossing))
                return false;

            return Vector2.Distance(crossing, other[0]) <= WeldMeters ||
                   Vector2.Distance(crossing, other[^1]) <= WeldMeters;
        }

        private static bool NearVertex(IReadOnlyList<Vector2> points, Vector2 point)
        {
            if (points == null)
                return false;
            for (var i = 0; i < points.Count; i++)
                if (Vector2.Distance(points[i], point) <= WeldMeters)
                    return true;
            return false;
        }

        /// <summary>Distance from a point to a segment (used by the join-fill outline test).</summary>
        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-8f)
                return Vector2.Distance(point, a);
            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lenSq);
            return Vector2.Distance(point, a + ab * t);
        }
    }
}
