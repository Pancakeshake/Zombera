using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Join-aware half of <see cref="JunctionRegistry"/>: turns the highway terminals the join builder
    ///     recorded into junction records. Split out so the endpoint/crossing detector stays under the
    ///     repository's file-length budget.
    /// </summary>
    public static partial class JunctionRegistry
    {
        /// <summary>
        ///     Turns each group of co-located joins into one T, or appends its highway arm to the existing
        ///     junction whose paved outline already contains the join.
        /// </summary>
        private static void AppendJoins(
            List<JunctionRecord> results,
            JunctionRecord[] detected,
            List<HighwayCityJoin> pipelineJoins,
            IReadOnlyList<RoadPolyline> roads,
            out List<HighwayCityJoin> joins)
        {
            joins = new List<HighwayCityJoin>(pipelineJoins.Count);
            var groups = new List<List<HighwayCityJoin>>(8);
            for (var i = 0; i < pipelineJoins.Count; i++)
            {
                var join = pipelineJoins[i];
                var group = FindGroup(groups, join);
                if (group == null)
                {
                    group = new List<HighwayCityJoin>(2);
                    groups.Add(group);
                }

                group.Add(join);
            }

            for (var g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                var position = group[0].PositionXZ;
                var targetIndex = FindPavedMouth(detected, roads, position);
                if (targetIndex >= 0)
                {
                    results[targetIndex] = AppendJoinArms(results[targetIndex], group, roads);
                    for (var j = 0; j < group.Count; j++)
                        joins.Add(group[j].WithMergedIntoJunction(true));
                    continue;
                }

                results.Add(BuildJoinJunction(group, roads));
                joins.AddRange(group);
            }
        }

        private static List<HighwayCityJoin> FindGroup(
            List<List<HighwayCityJoin>> groups,
            HighwayCityJoin join)
        {
            for (var g = 0; g < groups.Count; g++)
            {
                var first = groups[g][0];
                if (first.CityRoadIndex != join.CityRoadIndex)
                    continue;
                if ((first.PositionXZ - join.PositionXZ).sqrMagnitude > 0.01f)
                    continue;
                return groups[g];
            }

            return null;
        }

        /// <summary>
        ///     The detected junction whose convex arm hull contains the join point. That hull is the
        ///     junction's paved mouth before any join is added, so "inside the mouth" is tested against the
        ///     surface the join would otherwise overlap.
        /// </summary>
        private static int FindPavedMouth(
            JunctionRecord[] detected,
            IReadOnlyList<RoadPolyline> roads,
            Vector2 position)
        {
            for (var i = 0; i < detected.Length; i++)
            {
                var junction = detected[i];
                if (junction.Kind == JunctionKind.Corner)
                    continue;
                if (!JunctionApproachUtility.TryGetArms(junction, roads, null, out var approaches, out _))
                    continue;

                var polygon = RoadJunctionGeometry.TryBuildPolygon(junction.PositionXZ, approaches);
                if (polygon == null || polygon.Count < 3)
                    continue;
                if (PointInPolygon(position, polygon))
                    return i;
            }

            return -1;
        }

        private static JunctionRecord AppendJoinArms(
            JunctionRecord junction,
            List<HighwayCityJoin> group,
            IReadOnlyList<RoadPolyline> roads)
        {
            var oldDirs = junction.OutwardDirs ?? System.Array.Empty<Vector2>();
            var oldCount = oldDirs.Length;
            var dirs = new Vector2[oldCount + group.Count];
            var arms = new JunctionArm[dirs.Length];
            var widths = new float[dirs.Length];
            var reaches = new float[dirs.Length];
            var fallbackHalf = junction.RoadWidthMeters > 0f
                ? junction.RoadWidthMeters * 0.5f
                : DefaultRoadWidthMeters * 0.5f;

            for (var i = 0; i < oldCount; i++)
            {
                dirs[i] = oldDirs[i];
                arms[i] = junction.Arms != null && i < junction.Arms.Length
                    ? junction.Arms[i]
                    : JunctionApproachUtility.AttributeArm(junction.PositionXZ, oldDirs[i], roads);
                widths[i] = junction.ArmHalfWidths != null && i < junction.ArmHalfWidths.Length
                    ? junction.ArmHalfWidths[i]
                    : fallbackHalf;
                reaches[i] = junction.ArmReaches != null && i < junction.ArmReaches.Length
                    ? junction.ArmReaches[i]
                    : 0f;
            }

            for (var g = 0; g < group.Count; g++)
            {
                var join = group[g];
                var index = oldCount + g;
                dirs[index] = ResolveHighwayOutward(join, roads);
                arms[index] = new JunctionArm(
                    join.HighwayRoadIndex,
                    atEnd: !join.AtHighwayStart,
                    terminalJoin: true);
                widths[index] = join.HighwayHalfWidthMeters;
            }

            ExtendCityArmsForJoin(reaches, dirs, junction.PositionXZ, group[0], roads, oldCount);

            var width = junction.RoadWidthMeters;
            for (var g = 0; g < group.Count; g++)
                width = Mathf.Max(width, group[g].HighwayHalfWidthMeters * 2f);
            return new JunctionRecord(junction.PositionXZ, junction.Kind, dirs, width, arms, widths, reaches);
        }

        /// <summary>
        ///     A merged join can be inside an existing junction's paved mouth yet offset from its centre.
        ///     The crossing cutter centres the city cut on the JOIN, so the mouth has to reach far enough
        ///     along the city road to meet it; otherwise the far edge of the cut is left unpaved. Measure
        ///     the real cut (the same probe <see cref="BuildJoinJunction" /> uses) and lengthen only the
        ///     city through-arm that points at the join. Standalone joins already do this; this is the
        ///     merged-join half of the same rule.
        /// </summary>
        private static void ExtendCityArmsForJoin(
            float[] reaches,
            Vector2[] dirs,
            Vector2 centre,
            HighwayCityJoin join,
            IReadOnlyList<RoadPolyline> roads,
            int armCount)
        {
            MeasureCityCut(join, roads, out var backward, out var forward);
            if (forward <= 0f && backward <= 0f)
                return;

            HighwayCityJoinBuilder.TryGetCityTangent(roads[join.CityRoadIndex], join.CityStationMeters,
                out var cityForward, out _);
            var toJoin = join.PositionXZ - centre;
            for (var i = 0; i < armCount && i < dirs.Length; i++)
            {
                // TryBuildPolygon places an arm's tip along -OutwardDir (ApproachDir is the inward
                // direction), so the mouth reaches toward the join when the join is opposite the
                // outward direction.
                var along = -Vector2.Dot(toJoin, dirs[i]);
                if (along <= 0.5f)
                    continue;

                // Which side of the join this arm points at: forward is toward the city polyline's end.
                var extent = Vector2.Dot(-dirs[i], cityForward) >= 0f ? forward : backward;
                if (extent <= 0f)
                    continue;

                // MeasureCityCut pads each extent by 0.5 m; back that off so the fill abuts the cut
                // rather than overlapping the surviving strip.
                reaches[i] = Mathf.Max(reaches[i], along + extent - 0.4f);
            }
        }

        private static JunctionRecord BuildJoinJunction(
            List<HighwayCityJoin> group,
            IReadOnlyList<RoadPolyline> roads)
        {
            var city = roads[group[0].CityRoadIndex];
            var cityHalf = city.widthMeters > 0.01f ? city.widthMeters * 0.5f : DefaultRoadWidthMeters * 0.5f;
            var hasTangent = HighwayCityJoinBuilder.TryGetCityTangent(
                city, group[0].CityStationMeters, out var forward, out var backward);

            var count = (hasTangent ? 2 : 0) + group.Count;
            var dirs = new Vector2[count];
            var arms = new JunctionArm[count];
            var widths = new float[count];
            var reaches = new float[count];
            var maxHighwayHalf = 0f;
            for (var g = 0; g < group.Count; g++)
                maxHighwayHalf = Mathf.Max(maxHighwayHalf, group[g].HighwayHalfWidthMeters);

            // The city cut is measured along the city centreline, so a shallow highway, or a cut that
            // merges with a nearby true crossing, can be much longer than 2 * highwayHalf - and it is not
            // necessarily centred on the join (the join's own collinear vertex shifts it forward). Measure
            // the actual gap the crossing cutter will leave and take each city arm out to its end, so the
            // fill covers exactly the cut instead of a guessed apron.
            MeasureCityCut(group[0], roads, out var backwardReach, out var forwardReach);
            var cityReach = Mathf.Max(1f, 2f * maxHighwayHalf);
            forwardReach = Mathf.Max(cityReach, forwardReach);
            backwardReach = Mathf.Max(cityReach, backwardReach);

            var cursor = 0;
            if (hasTangent)
            {
                // TryBuildPolygon places an arm's tip along ApproachDir = -OutwardDir, so the reach for
                // the forward gap belongs on the arm whose OUTWARD direction is backward. Swapping here
                // is what makes the fill cover the forward part of the cut, not the already-covered side.
                dirs[cursor] = forward;
                arms[cursor] = new JunctionArm(-1, false);
                widths[cursor] = cityHalf;
                reaches[cursor] = backwardReach;
                cursor++;
                dirs[cursor] = backward;
                arms[cursor] = new JunctionArm(-1, false);
                widths[cursor] = cityHalf;
                reaches[cursor] = forwardReach;
                cursor++;
            }

            if (System.Environment.GetEnvironmentVariable("ROADS1B_DEBUG") == "1" &&
                Vector2.Distance(group[0].PositionXZ, new Vector2(4663f, 6764f)) < 1f)
            {
                System.Console.WriteLine("DBG join " + group[0].PositionXZ +
                    " station=" + group[0].CityStationMeters.ToString("0.0") +
                    " fwd=" + forwardReach.ToString("0.0") + " back=" + backwardReach.ToString("0.0") +
                    " dir=((" + forward.x.ToString("0.0") + "," + forward.y.ToString("0.0") + ")" +
                    " first=" + city.pointsXZ[0] + " last=" + city.pointsXZ[^1] + ")" +
                    " r0=" + reaches[0].ToString("0.0") + " r1=" + reaches[1].ToString("0.0") +
                    " d0=(" + dirs[0].x.ToString("0.0") + "," + dirs[0].y.ToString("0.0") + ")" +
                    " d1=(" + dirs[1].x.ToString("0.0") + "," + dirs[1].y.ToString("0.0") + ")");
            }

            var width = cityHalf * 2f;
            for (var g = 0; g < group.Count; g++)
            {
                var join = group[g];
                dirs[cursor] = ResolveHighwayOutward(join, roads);
                arms[cursor] = new JunctionArm(
                    join.HighwayRoadIndex,
                    atEnd: !join.AtHighwayStart,
                    terminalJoin: true);
                widths[cursor] = join.HighwayHalfWidthMeters;
                reaches[cursor] = 0f;
                cursor++;
                width = Mathf.Max(width, join.HighwayHalfWidthMeters * 2f);
            }

            return new JunctionRecord(
                group[0].PositionXZ, JunctionKind.T, dirs, width, arms, widths, reaches,
                isHighwayMouth: true);
        }

        /// <summary>
        ///     The gap the crossing cutter will leave on the join's city road, expressed as reach along
        ///     the city's forward and backward tangents from the join. Measured by running the real cutter
        ///     on the same city polyline with these join records, so it matches the emitted strips rather
        ///     than a formula that ignores nearby crossings.
        /// </summary>
        private static void MeasureCityCut(
            HighwayCityJoin join,
            IReadOnlyList<RoadPolyline> roads,
            out float backward,
            out float forward)
        {
            backward = 0f;
            forward = 0f;
            var city = roads[join.CityRoadIndex];
            var points = city.pointsXZ;

            // A tiny probe fill identifies this point as a standalone join T to the cutter, so the
            // measurement sees the same cut policy the built city strip will: the highway terminal is not
            // cut, and the city cut stays centred. A 2 m square is enough for the inside test.
            var outline = new List<Vector2>(4)
            {
                join.PositionXZ + new Vector2(-1f, -1f),
                join.PositionXZ + new Vector2(1f, -1f),
                join.PositionXZ + new Vector2(1f, 1f),
                join.PositionXZ + new Vector2(-1f, 1f)
            };
            var probes = new List<RoadJunctionFill>(1)
            {
                new(join.PositionXZ, outline, JunctionKind.T, RoadClass.Highway,
                    join.HighwayHalfWidthMeters, Vector2.right)
            };
            var pieces = RoadCrossingCutter.SplitAtCrossings(
                points, roads, join.CityRoadIndex, probes);
            if (pieces.Count == 0)
                return;

            var total = PolylineLength(points);
            var bounds = new List<(double Lo, double Hi)>(pieces.Count);
            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                if (piece.Count < 2)
                    continue;
                var lo = StationOf(points, piece[0]);
                var hi = StationOf(points, piece[^1]);
                if (hi < lo) (lo, hi) = (hi, lo);
                bounds.Add((lo, hi));
            }

            bounds.Sort((a, b) => a.Lo.CompareTo(b.Lo));
            var cursor = 0.0;
            for (var i = 0; i < bounds.Count; i++)
            {
                var lo = bounds[i].Lo;
                var hi = bounds[i].Hi;
                if (lo > cursor + 1e-6)
                {
                    if (join.CityStationMeters >= cursor - 0.5 && join.CityStationMeters <= lo + 0.5)
                    {
                        forward = (float)(lo - join.CityStationMeters) + 0.5f;
                        backward = (float)(join.CityStationMeters - cursor) + 0.5f;
                        return;
                    }
                }

                cursor = Mathf.Max((float)cursor, (float)hi);
            }

            if (join.CityStationMeters >= cursor - 0.5 && total > cursor + 1e-6)
            {
                forward = (float)(total - join.CityStationMeters) + 0.5f;
                backward = (float)(join.CityStationMeters - cursor) + 0.5f;
            }
        }

        private static double StationOf(IReadOnlyList<Vector2> points, Vector2 point)
        {
            var best = double.MaxValue;
            var station = 0.0;
            var travelled = 0.0;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var a = points[i];
                var b = points[i + 1];
                var ab = b - a;
                var lenSq = ab.sqrMagnitude;
                if (lenSq < 1e-10f)
                    continue;
                var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lenSq);
                var q = a + ab * t;
                var d = (point - q).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    station = travelled + Mathf.Sqrt(lenSq) * t;
                }

                travelled += Mathf.Sqrt(lenSq);
            }

            return station;
        }

        private static float PolylineLength(IReadOnlyList<Vector2> points)
        {
            var total = 0f;
            for (var i = 1; i < points.Count; i++)
                total += Vector2.Distance(points[i - 1], points[i]);
            return total;
        }

        private static Vector2 ResolveHighwayOutward(HighwayCityJoin join, IReadOnlyList<RoadPolyline> roads)
        {
            var points = roads[join.HighwayRoadIndex].pointsXZ;
            return join.AtHighwayStart
                ? (points[1] - points[0]).normalized
                : (points[^2] - points[^1]).normalized;
        }

        private static bool PointInPolygon(Vector2 point, IReadOnlyList<Vector2> polygon)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }

            return inside;
        }
    }
}
