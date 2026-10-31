using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Joins world-planned (artifact) highway dead ends to the city road network.
    /// </summary>
    /// <remarks>
    ///     WHY THIS EXISTS. The world-builder anchors an inter-city highway at the
    ///     <c>HighwayEntryXZ</c> face midpoint of the site's arterial-core plateau
    ///     (<c>InterCityHighwayPlanner.ResolveSiteAnchor</c> → <c>ResolveEdgePointOnFace</c>), computed from
    ///     <c>0.55 * site half extent + flat margin</c>. The city's arterial ring is built independently from
    ///     the region hub at <c>0.72 * max(halfWidth, halfDepth)</c>. The two are different numbers for every
    ///     site, so the imported highway terminates in a block short of (or beyond) the ring and
    ///     <c>roadDataGaps</c> records a <c>highway_city_join</c> gap. Measured on the live dump: 26 dead ends
    ///     at 1.00-33.60 m, with repeated exact values (4.00 x5, 17.60 x2, 15.00 x6) that follow the two
    ///     formulas rather than noise.
    ///     <para>
    ///         The join is owned here, at the point where artifact highways enter the city network: the
    ///         highway is authoritative (its routed interior and the terrain it carved must not move), so its
    ///         TERMINAL vertex is snapped onto the nearest point of the nearest city polyline. That point is
    ///         inserted as an explicit vertex on the city road, which makes the junction a shared vertex for
    ///         the splitter instead of a geometric coincidence. The terminal is only shortened by the offset
    ///         (max 33.6 m on the live dump); no new road is drawn and nothing is added outside the pad, so no
    ///         new crossing of a lot or water is introduced.
    ///     </para>
    ///     <para>
    ///         Idempotent by construction: after a join the terminal is exactly on the city polyline, so a
    ///         second pass measures 0 m and does nothing. Highway-highway continuations are never touched —
    ///         an end within <see cref="WeldRadiusMeters" /> of another highway end is a junction in the
    ///         highway chain, not a dead end.
    ///     </para>
    /// </remarks>
    public static class HighwayCityJoinBuilder
    {
        /// <summary>Two highway ends closer than this are one highway-highway junction (same radius as the sim).</summary>
        public const float WeldRadiusMeters = 0.5f;

        /// <summary>An end already this close to a city polyline is joined.</summary>
        public const float JoinToleranceMeters = 0.5f;

        /// <summary>
        ///     Safety cap: an end farther than this from any city road is left alone and reported, rather than
        ///     dragging a highway across a city that was never near it.
        /// </summary>
        public const float MaxJoinMeters = 250f;

        public readonly struct JoinResult
        {
            public JoinResult(int joins, int welded, int unjoined, float maxMeters, float totalMeters)
            {
                Joins = joins;
                Welded = welded;
                Unjoined = unjoined;
                MaxMeters = maxMeters;
                TotalMeters = totalMeters;
            }

            /// <summary>Highway dead ends terminated on the city network.</summary>
            public int Joins { get; }

            /// <summary>Highway ends skipped because they weld to another highway end.</summary>
            public int Welded { get; }

            /// <summary>Dead ends with no city road within <see cref="MaxJoinMeters" />.</summary>
            public int Unjoined { get; }

            public float MaxMeters { get; }

            public float TotalMeters { get; }
        }

        private readonly struct NearestHit
        {
            public NearestHit(RoadPolyline road, int segmentIndex, Vector2 point, float distance)
            {
                Road = road;
                SegmentIndex = segmentIndex;
                Point = point;
                Distance = distance;
            }

            public RoadPolyline Road { get; }
            public int SegmentIndex { get; }
            public Vector2 Point { get; }
            public float Distance { get; }
        }

        private readonly struct HighwayEnd
        {
            public HighwayEnd(RoadPolyline road, bool isStart, Vector2 point)
            {
                Road = road;
                IsStart = isStart;
                Point = point;
            }

            public RoadPolyline Road { get; }
            public bool IsStart { get; }
            public Vector2 Point { get; }
        }

        /// <summary>
        ///     Snaps every highway dead end onto the nearest city road. Returns what it changed.
        /// </summary>
        public static JoinResult Apply(RoadNetworkRuntime network)
        {
            if (network == null || network.Roads == null)
                return default;

            var highways = new List<RoadPolyline>();
            var cityRoads = new List<RoadPolyline>();
            for (var i = 0; i < network.Roads.Count; i++)
            {
                var road = network.Roads[i];
                if (road == null || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                if (road.roadClass == RoadClass.Highway)
                    highways.Add(road);
                else
                    cityRoads.Add(road);
            }

            if (highways.Count == 0 || cityRoads.Count == 0)
                return default;

            var ends = new List<HighwayEnd>(highways.Count * 2);
            for (var i = 0; i < highways.Count; i++)
            {
                var road = highways[i];
                ends.Add(new HighwayEnd(road, true, road.pointsXZ[0]));
                ends.Add(new HighwayEnd(road, false, road.pointsXZ[road.pointsXZ.Count - 1]));
            }

            var joins = 0;
            var welded = 0;
            var unjoined = 0;
            var maxMeters = 0f;
            var totalMeters = 0f;

            for (var e = 0; e < ends.Count; e++)
            {
                var end = ends[e];
                if (IsWelded(ends, e))
                {
                    welded++;
                    continue;
                }

                if (!TryFindNearest(cityRoads, end.Point, out var hit))
                    continue;

                if (hit.Distance <= JoinToleranceMeters)
                    continue;

                if (hit.Distance > MaxJoinMeters)
                {
                    unjoined++;
                    continue;
                }

                InsertVertex(hit.Road, hit.SegmentIndex, hit.Point);
                if (end.IsStart)
                    end.Road.pointsXZ[0] = hit.Point;
                else
                    end.Road.pointsXZ[end.Road.pointsXZ.Count - 1] = hit.Point;

                joins++;
                totalMeters += hit.Distance;
                if (hit.Distance > maxMeters)
                    maxMeters = hit.Distance;
            }

            return new JoinResult(joins, welded, unjoined, maxMeters, totalMeters);
        }

        private static bool IsWelded(List<HighwayEnd> ends, int index)
        {
            var point = ends[index].Point;
            for (var i = 0; i < ends.Count; i++)
            {
                if (i == index)
                    continue;
                if ((ends[i].Point - point).sqrMagnitude <= WeldRadiusMeters * WeldRadiusMeters)
                    return true;
            }

            return false;
        }

        private static bool TryFindNearest(List<RoadPolyline> roads, Vector2 point, out NearestHit hit)
        {
            hit = default;
            var found = false;
            var bestDistance = float.MaxValue;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road.pointsXZ;
                for (var i = 0; i < points.Count - 1; i++)
                {
                    var projection = ProjectPointOnSegment(point, points[i], points[i + 1], out var distance);
                    if (distance >= bestDistance)
                        continue;
                    bestDistance = distance;
                    hit = new NearestHit(road, i, projection, distance);
                    found = true;
                }
            }

            return found;
        }

        private static Vector2 ProjectPointOnSegment(Vector2 point, Vector2 a, Vector2 b, out float distance)
        {
            var ab = b - a;
            var lengthSquared = ab.sqrMagnitude;
            if (lengthSquared <= 1e-8f)
            {
                distance = (point - a).magnitude;
                return a;
            }

            var t = Vector2.Dot(point - a, ab) / lengthSquared;
            t = Mathf.Clamp01(t);
            var projection = a + ab * t;
            distance = (point - projection).magnitude;
            return projection;
        }

        private static void InsertVertex(RoadPolyline road, int segmentIndex, Vector2 point)
        {
            var points = road.pointsXZ;
            // Do not duplicate an existing vertex (idempotence of the insertion itself).
            if ((points[segmentIndex] - point).sqrMagnitude <= 1e-8f ||
                (points[segmentIndex + 1] - point).sqrMagnitude <= 1e-8f)
                return;
            points.Insert(segmentIndex + 1, point);
        }
    }
}
