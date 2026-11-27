using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Maintains shared endpoint knots where riverfront streets meet the original grid.
    public static partial class CityMathRoadLayoutGenerator
    {
        private readonly struct OrganicRiverKnot
        {
            public OrganicRiverKnot(int segment, float t, Vector2 point)
            {
                Segment = segment;
                T = t;
                Point = point;
            }

            public int Segment { get; }
            public float T { get; }
            public Vector2 Point { get; }
        }

        private static bool OrganicRoadTouchesRiver(
            List<Vector2> path, List<OrganicRiverSegment> rivers, float setback)
        {
            for (var i = 1; i < path.Count; i++)
                if (OrganicSegmentTouchesRiver(path[i - 1], path[i], rivers, setback))
                    return true;
            return false;
        }

        private static bool OrganicSegmentTouchesRiver(
            Vector2 start, Vector2 end, List<OrganicRiverSegment> rivers, float setback)
        {
            foreach (var river in rivers)
                if (OrganicSegmentsTooClose(start, end, river.Start, river.End, river.Width + setback))
                    return true;
            return false;
        }

        private static bool OrganicPointInRiver(Vector2 point, List<OrganicRiverSegment> rivers, float setback)
        {
            foreach (var river in rivers)
            {
                var reach = river.Width + setback;
                if (point.x < Mathf.Min(river.Start.x, river.End.x) - reach ||
                    point.x > Mathf.Max(river.Start.x, river.End.x) + reach ||
                    point.y < Mathf.Min(river.Start.y, river.End.y) - reach ||
                    point.y > Mathf.Max(river.Start.y, river.End.y) + reach)
                    continue;
                var delta = river.End - river.Start;
                var t = ResolveRiverSegmentProjection(delta, point - river.Start);
                var width = Mathf.Lerp(river.StartWidth, river.EndWidth, t) + setback;
                if ((point - Vector2.Lerp(river.Start, river.End, t)).sqrMagnitude < width * width)
                    return true;
            }
            return false;
        }

        private static OrganicRiverSegment FindClosestOrganicRiver(
            Vector2 point, List<OrganicRiverSegment> rivers, out Vector2 center)
        {
            var closest = rivers[0];
            var distance = float.PositiveInfinity;
            center = default;
            foreach (var river in rivers)
            {
                var t = ResolveRiverSegmentProjection(river.End - river.Start, point - river.Start);
                var onRiver = Vector2.Lerp(river.Start, river.End, t);
                var candidate = (point - onRiver).sqrMagnitude;
                if (candidate >= distance)
                    continue;
                center = onRiver;
                distance = candidate;
                closest = river;
            }
            return closest;
        }

        private static float ResolveRiverSegmentProjection(Vector2 segment, Vector2 position)
        {
            var length = segment.sqrMagnitude;
            return length > 0.0001f ? Mathf.Clamp01(Vector2.Dot(segment, position) / length) : 0f;
        }

        private static bool ClipOrganicRoadRuns(
            List<Vector2> path, List<OrganicRiverSegment> rivers, float setback, bool inside,
            out List<List<Vector2>> runs)
        {
            runs = new List<List<Vector2>>();
            if (!OrganicRoadTouchesRiver(path, rivers, setback))
                return false;

            var state = OrganicPointInRiver(path[0], rivers, setback) == inside;
            var run = state ? new List<Vector2> { path[0] } : null;
            for (var i = 1; i < path.Count; i++)
                ClipOrganicRoadSegment(path[i - 1], path[i], rivers, setback, inside, runs, ref run, ref state);
            FinishOrganicRiverRun(runs, run);
            return true;
        }

        private static void ClipOrganicRoadSegment(
            Vector2 start, Vector2 end, List<OrganicRiverSegment> rivers, float setback, bool inside,
            List<List<Vector2>> runs, ref List<Vector2> run, ref bool state)
        {
            var stepCount = OrganicSegmentTouchesRiver(start, end, rivers, setback)
                ? Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(start, end) / 2f))
                : 1;
            var previous = start;
            for (var j = 1; j <= stepCount; j++)
            {
                var point = Vector2.Lerp(start, end, j / (float)stepCount);
                var next = OrganicPointInRiver(point, rivers, setback) == inside;
                if (next != state)
                {
                    var cut = FindOrganicRiverBoundary(previous, point, rivers, setback, inside == state);
                    if (state)
                    {
                        run.Add(cut);
                        FinishOrganicRiverRun(runs, run);
                    }
                    run = next ? new List<Vector2> { cut } : null;
                    state = next;
                }
                previous = point;
            }
            if (state)
                run.Add(end);
        }

        private static Vector2 FindOrganicRiverBoundary(
            Vector2 a, Vector2 b, List<OrganicRiverSegment> rivers, float setback, bool aInside)
        {
            for (var i = 0; i < 8; i++)
            {
                var middle = (a + b) * 0.5f;
                if (OrganicPointInRiver(middle, rivers, setback) == aInside)
                    a = middle;
                else
                    b = middle;
            }
            return aInside ? b : a;
        }

        private static void FinishOrganicRiverRun(List<List<Vector2>> runs, List<Vector2> run)
        {
            if (run?.Count > 1 && (run.Count > 2 || (run[0] - run[^1]).sqrMagnitude > 0.04f))
                runs.Add(run);
        }

        private static List<List<Vector2>> BuildOrganicBankRoads(
            InlandWaterFootprintPlan water, List<OrganicRiverSegment> rivers,
            List<(OrganicRiverRoad Road, bool Bridge)> roads, Rect bounds, float width)
        {
            var results = new List<List<Vector2>>();
            foreach (var feature in water.Features)
            {
                if (!feature.IsRiver || !OrganicRiverOverlaps(feature, bounds))
                    continue;
                TryAddOrganicBankRoad(results, feature, rivers, roads, bounds, width, 1f);
                TryAddOrganicBankRoad(results, feature, rivers, roads, bounds, width, -1f);
            }
            return results;
        }

        private static void TryAddOrganicBankRoad(
            List<List<Vector2>> results, InlandWaterFootprintPlan.Feature feature, List<OrganicRiverSegment> rivers,
            List<(OrganicRiverRoad Road, bool Bridge)> roads, Rect bounds, float width, float side)
        {
            foreach (var candidate in BuildOrganicBankRuns(feature, bounds, side, width))
            {
                var runs = ClipOrganicRoadRuns(candidate, rivers, RiverParcelSetback + width * 0.5f,
                    inside: false, out var dry) ? dry : new List<List<Vector2>> { candidate };
                foreach (var path in runs)
                    AddConnectedOrganicBankRoad(results, path, roads);
            }
        }

        private static List<List<Vector2>> BuildOrganicBankRuns(
            InlandWaterFootprintPlan.Feature feature, Rect bounds, float side, float width)
        {
            var points = feature.Points;
            var result = new List<List<Vector2>>();
            List<Vector2> run = null;
            for (var i = 0; i < points.Count; i++)
            {
                var p = points[i];
                var axis = (points[Mathf.Min(i + 1, points.Count - 1)].CenterXZ -
                            points[Mathf.Max(0, i - 1)].CenterXZ).normalized;
                var normal = new Vector2(-axis.y, axis.x) * side;
                var offset = Mathf.Max(p.TargetWetHalfWidthMeters, p.ResolveRenderedHalfWidth()) +
                             Mathf.Max(RiverfrontStreetOffset, RiverParcelSetback + width);
                var point = p.CenterXZ + normal * offset;
                if (OrganicPointNearBounds(point, bounds, 120f))
                {
                    run ??= new List<Vector2>();
                    AppendDistinctPointXZ(run, point);
                    continue;
                }
                FinishOrganicRiverRun(result, run);
                run = null;
            }
            FinishOrganicRiverRun(result, run);
            return result;
        }

        private static bool OrganicPointNearBounds(Vector2 point, Rect bounds, float margin) =>
            point.x >= bounds.xMin - margin && point.x <= bounds.xMax + margin &&
            point.y >= bounds.yMin - margin && point.y <= bounds.yMax + margin;

        private static void AddConnectedOrganicBankRoad(
            List<List<Vector2>> results, List<Vector2> path, List<(OrganicRiverRoad Road, bool Bridge)> roads)
        {
            var joins = new List<OrganicRiverKnot>();
            foreach (var (road, _) in roads)
                AddOrganicRiverIntersections(path, road.Points, joins);
            SortOrganicRiverKnots(joins);
            if (joins.Count < 2 || (joins[0].Point - joins[^1].Point).sqrMagnitude < 70f * 70f)
                return;

            results.Add(SliceOrganicRiverPath(path, joins[0], joins[^1]));
        }

        private static void AddOrganicRiverIntersections(
            List<Vector2> path, List<Vector2> other, List<OrganicRiverKnot> knots)
        {
            for (var i = 0; i + 1 < path.Count; i++)
                AddOrganicRiverIntersections(path[i], path[i + 1], i, other, knots);
        }

        private static void AddOrganicRiverIntersections(
            Vector2 a, Vector2 b, int segment, List<Vector2> other, List<OrganicRiverKnot> knots)
        {
            for (var j = 1; j < other.Count; j++)
                if (TryOrganicRiverIntersection(a, b, other[j - 1], other[j], out var t, out var point))
                    knots.Add(new OrganicRiverKnot(segment, t, point));
        }

        private static void AddOrganicRiverRoadJoins(List<Vector2> road, List<Vector2> bank, List<OrganicRiverKnot> knots)
        {
            for (var i = 1; i < road.Count; i++)
                AddOrganicRiverRoadJoins(road[i - 1], road[i], i - 1, bank, knots);
        }

        private static void AddOrganicRiverRoadJoins(
            Vector2 start, Vector2 end, int segment, List<Vector2> bank, List<OrganicRiverKnot> knots)
        {
            for (var j = 1; j < bank.Count; j++)
                if (TryOrganicRiverIntersection(bank[j - 1], bank[j], start, end, out _, out var point))
                    knots.Add(new OrganicRiverKnot(segment, ResolveRiverSegmentProjection(end - start, point - start), point));
        }

        private static bool TryOrganicRiverIntersection(
            Vector2 a, Vector2 b, Vector2 c, Vector2 d, out float t, out Vector2 point)
        {
            var ab = b - a;
            var cd = d - c;
            var determinant = OrganicCross(ab, cd);
            t = 0f;
            point = default;
            if (Mathf.Abs(determinant) < 0.0001f)
                return false;
            var delta = c - a;
            t = OrganicCross(delta, cd) / determinant;
            var u = OrganicCross(delta, ab) / determinant;
            if (t < -0.0001f || t > 1.0001f || u < -0.0001f || u > 1.0001f)
                return false;
            t = Mathf.Clamp01(t);
            point = u <= 0.0001f ? c : u >= 0.9999f ? d :
                t <= 0.0001f ? a : t >= 0.9999f ? b : Vector2.Lerp(a, b, t);
            return true;
        }

        private static void SortOrganicRiverKnots(List<OrganicRiverKnot> knots)
        {
            knots.Sort((a, b) => (a.Segment + a.T).CompareTo(b.Segment + b.T));
            for (var i = knots.Count - 1; i > 0; i--)
                if ((knots[i].Point - knots[i - 1].Point).sqrMagnitude < 0.04f)
                    knots.RemoveAt(i);
        }

        private static List<Vector2> SliceOrganicRiverPath(
            List<Vector2> path, OrganicRiverKnot a, OrganicRiverKnot b)
        {
            var result = new List<Vector2> { a.Point };
            for (var i = a.Segment + 1; i <= b.Segment; i++)
                AppendDistinctPointXZ(result, path[i]);
            AppendDistinctPointXZ(result, b.Point);
            return result;
        }

        private static void WriteOrganicRiverRoads(
            OrganicStreetLayout streets, List<(OrganicRiverRoad Road, bool Bridge)> roads,
            List<List<Vector2>> bankRoads, List<OrganicRiverSegment> rivers, float width)
        {
            streets.Streets.Clear();
            streets.DetailStreets.Clear();
            foreach (var (road, bridge) in roads)
                WriteSplitOrganicRiverRoad(streets, road, bridge, bankRoads, rivers, width);
            foreach (var bank in bankRoads)
            {
                var knots = CollectOrganicBankJoins(bank, roads);
                for (var i = 1; i < knots.Count; i++)
                    WriteOrganicRiverRoad(streets, SliceOrganicRiverPath(bank, knots[i - 1], knots[i]), null, false, width);
            }
            RemoveIsolatedOrganicRiverSlivers(streets, rivers);
        }

        private static void RemoveIsolatedOrganicRiverSlivers(
            OrganicStreetLayout streets, List<OrganicRiverSegment> rivers)
        {
            var counts = new Dictionary<Vector2, int>();
            foreach (var (start, end) in streets.Streets)
            {
                Count(start);
                Count(end);
            }
            foreach (var detail in streets.DetailStreets)
            {
                Count(detail.pointsXZ[0]);
                Count(detail.pointsXZ[^1]);
            }
            streets.Streets.RemoveAll(road => IsSliver(road.Start, road.End));
            streets.DetailStreets.RemoveAll(road => road.pointsXZ.Count == 2 && !road.isOrganicRiverBridge &&
                IsSliver(road.pointsXZ[0], road.pointsXZ[^1]));

            void Count(Vector2 point)
            {
                counts.TryGetValue(point, out var total);
                counts[point] = total + 1;
            }

            bool IsSliver(Vector2 start, Vector2 end) =>
                (end - start).sqrMagnitude < 50f * 50f && counts[start] == 1 && counts[end] == 1 &&
                (OrganicPointInRiver(start, rivers, RiverStreetSetback + 0.1f) ||
                 OrganicPointInRiver(end, rivers, RiverStreetSetback + 0.1f));
        }

        private static List<OrganicRiverKnot> CollectOrganicBankJoins(
            List<Vector2> path, List<(OrganicRiverRoad Road, bool Bridge)> roads)
        {
            var knots = OrganicRiverEndKnots(path);
            foreach (var (road, _) in roads)
                AddOrganicRiverIntersections(path, road.Points, knots);
            SortOrganicRiverKnots(knots);
            return knots;
        }

        private static List<OrganicRiverKnot> OrganicRiverEndKnots(List<Vector2> path) =>
            new() { new(0, 0f, path[0]), new(path.Count - 2, 1f, path[^1]) };

        private static void WriteSplitOrganicRiverRoad(
            OrganicStreetLayout streets, OrganicRiverRoad road, bool bridge, List<List<Vector2>> bankRoads,
            List<OrganicRiverSegment> rivers, float width)
        {
            var path = road.Points;
            if (!bridge && bankRoads.Count == 0 && road.Source != null)
            {
                streets.DetailStreets.Add(road.Source);
                return;
            }
            var knots = OrganicRiverEndKnots(path);
            foreach (var bank in bankRoads)
                AddOrganicRiverRoadJoins(path, bank, knots);
            SortOrganicRiverKnots(knots);
            if (!bridge && knots.Count == 2 && road.Source != null)
            {
                streets.DetailStreets.Add(road.Source);
                return;
            }
            for (var i = 1; i < knots.Count; i++)
            {
                var a = knots[i - 1];
                var b = knots[i];
                if (!bridge && OrganicRiverStub(path, a, b, i, knots.Count, rivers))
                    continue;
                var split = SliceOrganicRiverPath(path, a, b);
                var wet = bridge && ClipOrganicRoadRuns(split, rivers, 0f, inside: true, out var wetRuns) && wetRuns.Count > 0;
                WriteOrganicRiverRoad(streets, split, i == knots.Count - 1 ? road.Source : null, wet, width);
            }
        }

        private static bool OrganicRiverStub(
            List<Vector2> path, OrganicRiverKnot a, OrganicRiverKnot b, int index, int count,
            List<OrganicRiverSegment> rivers)
        {
            if (count <= 2 || (b.Point - a.Point).sqrMagnitude > 70f * 70f)
                return false;
            return (index == 1 && OrganicPointInRiver(path[0], rivers, RiverStreetSetback + 0.1f)) ||
                   (index == count - 1 && OrganicPointInRiver(path[^1], rivers, RiverStreetSetback + 0.1f));
        }

        private static void WriteOrganicRiverRoad(
            OrganicStreetLayout streets, List<Vector2> points, RoadPolyline source, bool bridge, float width)
        {
            if (points.Count < 2)
                return;
            if (points.Count == 2 && !bridge && source == null)
            {
                streets.Streets.Add((points[0], points[1]));
                return;
            }
            streets.DetailStreets.Add(new RoadPolyline
            {
                roadClass = RoadClass.Local,
                widthMeters = width,
                curvedMarkers = source?.curvedMarkers ?? false,
                turnaroundRadiusMeters = source?.turnaroundRadiusMeters ?? 0f,
                preserveWorldPath = true,
                isOrganicRiverBridge = bridge,
                pointsXZ = points
            });
        }
    }
}
