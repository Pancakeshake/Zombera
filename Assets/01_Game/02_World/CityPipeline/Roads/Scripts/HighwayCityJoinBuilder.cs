using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     One highway terminal that has been joined to a city polyline. The mesh plan consumes this
    ///     directly: it names the city road/segment/station the terminal sits on and the highway's
    ///     half-width, so the join can be solved as a real junction instead of being re-derived from
    ///     endpoint proximity.
    /// </summary>
    public readonly struct HighwayCityJoin
    {
        public HighwayCityJoin(
            int highwayRoadIndex,
            bool atHighwayStart,
            int cityRoadIndex,
            int citySegmentIndex,
            float cityStationMeters,
            Vector2 positionXZ,
            float highwayHalfWidthMeters,
            bool mergedIntoJunction = false)
        {
            HighwayRoadIndex = highwayRoadIndex;
            AtHighwayStart = atHighwayStart;
            CityRoadIndex = cityRoadIndex;
            CitySegmentIndex = citySegmentIndex;
            CityStationMeters = cityStationMeters;
            PositionXZ = positionXZ;
            HighwayHalfWidthMeters = highwayHalfWidthMeters;
            MergedIntoJunction = mergedIntoJunction;
        }

        /// <summary>Index into the roads list of the highway whose terminal this is.</summary>
        public int HighwayRoadIndex { get; }

        /// <summary>True when the joined terminal is the highway's first point.</summary>
        public bool AtHighwayStart { get; }

        public int CityRoadIndex { get; }

        /// <summary>Segment of the city polyline that contains the join point, after vertex insertion.</summary>
        public int CitySegmentIndex { get; }

        /// <summary>Distance along the city polyline from its first point to the join.</summary>
        public float CityStationMeters { get; }

        public Vector2 PositionXZ { get; }

        public float HighwayHalfWidthMeters { get; }

        /// <summary>
        ///     True when the join fell inside an existing junction's paved mouth, so its highway arm was
        ///     added to that junction instead of creating a second T whose fill would overlap and fight.
        /// </summary>
        public bool MergedIntoJunction { get; }

        public HighwayCityJoin WithMergedIntoJunction(bool merged) =>
            new(HighwayRoadIndex, AtHighwayStart, CityRoadIndex, CitySegmentIndex, CityStationMeters,
                PositionXZ, HighwayHalfWidthMeters, merged);
    }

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
    ///         THROUGH WELDS ARE STILL LEFT ALONE; DEAD ENDS ARE NOT. A welded end used to be skipped
    ///         before the city search, on the argument that "a highway end near another highway end is a
    ///         highway chain junction". That is true only when one segment ENDS and the next STARTS there:
    ///         the route continues through the point. At a blunt stop both segments END there (or both
    ///         START), the route does not continue, and the two 12 m strips overlap for tens of metres at a
    ///         shallow angle instead of meeting a city road. Those shared dead ends now join the city like
    ///         any other dead end, and each joined terminal is emitted as a <see cref="HighwayCityJoin" />.
    ///     </para>
    ///     <para>
    ///         Idempotent by construction: after a join the terminal is exactly on the city polyline, so a
    ///         second pass measures 0 m and does nothing. <see cref="CollectJoins" /> reconstructs the same
    ///         records from already-joined geometry, which is what lets the stage-2A asphalt rebuild re-solve
    ///         the plan (and re-pave the joins) without the original <see cref="JoinResult" /> in hand.
    ///     </para>
    /// </remarks>
    public static partial class HighwayCityJoinBuilder
    {
        /// <summary>Two highway ends closer than this are one highway-highway junction (same radius as the sim).</summary>
        public const float WeldRadiusMeters = 0.5f;

        /// <summary>An end already this close to a city polyline is joined.</summary>
        public const float JoinToleranceMeters = 0.5f;

        /// <summary>
        ///     A join this close to an existing T snaps onto that T's own vertex, so there is one
        ///     junction instead of two 1.6-4.8 m apart with an unpaved band between their fills.
        /// </summary>
        public const float JunctionSnapMeters = 6f;

        /// <summary>
        ///     Safety cap: an end farther than this from any city road is left alone and reported, rather than
        ///     dragging a highway across a city that was never near it.
        /// </summary>
        public const float MaxJoinMeters = 250f;

        /// <summary>
        ///     A welded group farther than this from any city road is a genuine open-country highway
        ///     continuation and is left exactly as welded. Every observed weld group sits at 30.0-30.001 m;
        ///     34 m is that maximum plus 4 m, and no open-country end lies between it and
        ///     <see cref="MaxJoinMeters" />.
        /// </summary>
        public const float WeldGroupJoinMeters = 34f;

        public readonly struct JoinResult
        {
            public JoinResult(
                int joins,
                int moved,
                int welded,
                int unjoined,
                float maxMeters,
                float totalMeters,
                IReadOnlyList<HighwayCityJoin> records)
            {
                Joins = joins;
                Moved = moved;
                Welded = welded;
                Unjoined = unjoined;
                MaxMeters = maxMeters;
                TotalMeters = totalMeters;
                Records = records ?? new List<HighwayCityJoin>(0);
            }

            /// <summary>Every joined highway terminal, including ones already on the city line.</summary>
            public int Joins { get; }

            /// <summary>Terminals this pass actually moved onto the city line.</summary>
            public int Moved { get; }

            /// <summary>Highway ends skipped because they weld to another highway end as a THROUGH chain.</summary>
            public int Welded { get; }

            /// <summary>Dead ends with no city road within <see cref="MaxJoinMeters" />.</summary>
            public int Unjoined { get; }

            public float MaxMeters { get; }

            public float TotalMeters { get; }

            public IReadOnlyList<HighwayCityJoin> Records { get; }
        }

        private readonly struct NearestHit
        {
            public NearestHit(int roadIndex, int segmentIndex, Vector2 point, float distance)
            {
                RoadIndex = roadIndex;
                SegmentIndex = segmentIndex;
                Point = point;
                Distance = distance;
            }

            public int RoadIndex { get; }
            public int SegmentIndex { get; }
            public Vector2 Point { get; }
            public float Distance { get; }
        }

        private readonly struct HighwayEnd
        {
            public HighwayEnd(int roadIndex, RoadPolyline road, bool isStart, Vector2 point)
            {
                RoadIndex = roadIndex;
                Road = road;
                IsStart = isStart;
                Point = point;
            }

            public int RoadIndex { get; }
            public RoadPolyline Road { get; }
            public bool IsStart { get; }
            public Vector2 Point { get; }
        }

        private enum WeldKind : byte
        {
            None,
            Through,
            DeadEnd
        }

        /// <summary>
        ///     Snaps every highway dead end onto the nearest city road. Returns what it changed and every
        ///     join it left the network in.
        /// </summary>
        public static JoinResult Apply(RoadNetworkRuntime network)
        {
            if (network == null || network.Roads == null)
                return default;

            var roads = network.Roads;
            var ends = BuildEnds(roads, out var cityCount);
            if (ends.Count == 0 || cityCount == 0)
                return default;

            var tally = new JoinTally();
            ApplyGroups(roads, ends, ref tally);

            var records = CollectJoins(roads);
            return new JoinResult(records.Count, tally.Moved, tally.Welded, tally.Unjoined,
                tally.MaxMeters, tally.TotalMeters, records);
        }

        /// <summary>
        ///     The joins the current geometry already expresses. Idempotent: any highway terminal within
        ///     <see cref="JoinToleranceMeters" /> of a city road is a join, whether this pass added it or a
        ///     previous build did. A welded chain produces one record per terminal, because the short
        ///     final piece keeps both members welded to the same inserted city vertex.
        /// </summary>
        public static List<HighwayCityJoin> CollectJoins(IReadOnlyList<RoadPolyline> roads)
        {
            var result = new List<HighwayCityJoin>();
            var ends = BuildEnds(roads, out var cityCount);
            if (ends.Count == 0 || cityCount == 0)
                return result;

            for (var e = 0; e < ends.Count; e++)
            {
                var end = ends[e];
                if (!TryFindNearestCity(roads, end.Point, out var hit))
                    continue;
                if (hit.Distance > JoinToleranceMeters)
                    continue;

                var city = roads[hit.RoadIndex];
                if (IsStraightContinuation(end, city.pointsXZ))
                    continue;

                var station = StationAt(city.pointsXZ, hit.SegmentIndex, hit.Point);
                var halfWidth = Mathf.Max(1f, ResolveWidth(end.Road)) * 0.5f;
                result.Add(new HighwayCityJoin(
                    end.RoadIndex,
                    end.IsStart,
                    hit.RoadIndex,
                    hit.SegmentIndex,
                    station,
                    hit.Point,
                    halfWidth));
            }

            return result;
        }

        private static bool IsStraightContinuation(HighwayEnd end, IReadOnlyList<Vector2> cityPoints)
        {
            var highway = end.Road.pointsXZ;
            var highwayOutward = (highway[end.IsStart ? 1 : highway.Count - 2] - end.Point).normalized;
            if ((cityPoints[0] - end.Point).sqrMagnitude <= 0.0001f)
                return Vector2.Dot((cityPoints[1] - end.Point).normalized, highwayOutward) < -0.995f;
            if ((cityPoints[^1] - end.Point).sqrMagnitude <= 0.0001f)
                return Vector2.Dot((cityPoints[^2] - end.Point).normalized, highwayOutward) < -0.995f;

            return false;
        }

        /// <summary>
        ///     The city polyline's direction of travel and its opposite at a station. Used to give a join T
        ///     the through road's two arms, because the city road has no endpoint at the join.
        /// </summary>
        public static bool TryGetCityTangent(
            RoadPolyline city,
            float stationMeters,
            out Vector2 forward,
            out Vector2 backward)
        {
            forward = default;
            backward = default;
            var points = city?.pointsXZ;
            if (points == null || points.Count < 2)
                return false;

            var travelled = 0f;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var segment = Vector2.Distance(points[i], points[i + 1]);
                if (stationMeters <= travelled + segment || i == points.Count - 2)
                {
                    var direction = points[i + 1] - points[i];
                    if (direction.sqrMagnitude < 1e-8f)
                        return false;
                    forward = direction.normalized;
                    backward = -forward;
                    return true;
                }

                travelled += segment;
            }

            return false;
        }

        private static List<HighwayEnd> BuildEnds(
            IReadOnlyList<RoadPolyline> roads,
            out int cityRoadCount)
        {
            var ends = new List<HighwayEnd>(32);
            cityRoadCount = 0;
            if (roads == null)
                return ends;

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                if (road.roadClass != RoadClass.Highway)
                {
                    cityRoadCount++;
                    continue;
                }

                ends.Add(new HighwayEnd(i, road, true, road.pointsXZ[0]));
                ends.Add(new HighwayEnd(i, road, false, road.pointsXZ[^1]));
            }

            return ends;
        }

        /// <summary>
        ///     Adds the city entry point as a NEW terminal and leaves the old terminal in place as a bend.
        ///     Only the short final piece moves, so the long last segment keeps the line the terrain was
        ///     carved to. A terminal already on the point is left alone (second-pass idempotence).
        /// </summary>
        private static bool AppendTerminal(HighwayEnd end, Vector2 point)
        {
            var points = end.Road.pointsXZ;
            if (end.IsStart)
            {
                if ((points[0] - point).sqrMagnitude <= 1e-8f)
                    return false;
                points.Insert(0, point);
                return true;
            }

            if ((points[^1] - point).sqrMagnitude <= 1e-8f)
                return false;
            points.Add(point);
            return true;
        }

        private static bool TryFindNearestCity(
            IReadOnlyList<RoadPolyline> roads,
            Vector2 point,
            out NearestHit hit)
        {
            hit = default;
            var found = false;
            var bestDistance = float.MaxValue;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2 || road.roadClass == RoadClass.Highway)
                    continue;

                var points = road.pointsXZ;
                for (var i = 0; i < points.Count - 1; i++)
                {
                    var projection = ProjectPointOnSegment(point, points[i], points[i + 1], out var distance);
                    if (distance >= bestDistance)
                        continue;
                    bestDistance = distance;
                    hit = new NearestHit(r, i, projection, distance);
                    found = true;
                }
            }

            return found;
        }

        private static float StationAt(IReadOnlyList<Vector2> points, int segmentIndex, Vector2 point)
        {
            var station = 0f;
            for (var i = 0; i < segmentIndex && i < points.Count - 1; i++)
                station += Vector2.Distance(points[i], points[i + 1]);
            if (segmentIndex >= 0 && segmentIndex < points.Count - 1)
                station += Vector2.Distance(points[segmentIndex], point);
            return station;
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

        private static float ResolveWidth(RoadPolyline road) =>
            road.widthMeters > 0f ? road.widthMeters : 10f;
    }
}
