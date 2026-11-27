using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Shapes streets and frontage around the same fitted rivers used to carve the terrain.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float RiverStreetSetback = 15f;
        private const float RiverParcelSetback = 22f;
        private const float RiverfrontStreetOffset = 36f;
        private const float RiverfrontLotDepth = 27f;
        private const int OrganicRiverfrontRow = 106;
        private const float MinOrganicBridgeSpacingMeters = 300f;
        private const int MaxOrganicRiverBridges = 6;

        private readonly struct OrganicRiverSegment
        {
            public OrganicRiverSegment(InlandWaterFootprintPlan.Point start, InlandWaterFootprintPlan.Point end)
            {
                Start = start.CenterXZ;
                End = end.CenterXZ;
                StartWidth = Mathf.Max(start.TargetWetHalfWidthMeters, start.ResolveRenderedHalfWidth());
                EndWidth = Mathf.Max(end.TargetWetHalfWidthMeters, end.ResolveRenderedHalfWidth());
            }

            public Vector2 Start { get; }
            public Vector2 End { get; }
            public float StartWidth { get; }
            public float EndWidth { get; }
            public float Width => Mathf.Max(StartWidth, EndWidth);
        }

        private readonly struct OrganicRiverRoad
        {
            public OrganicRiverRoad(List<Vector2> points, RoadPolyline source = null)
            {
                Points = points;
                Source = source;
            }

            public List<Vector2> Points { get; }
            public RoadPolyline Source { get; }
        }

        internal static bool HasNearbyOrganicRiver(InlandWaterFootprintPlan water, Rect siteBounds)
        {
            if (water == null)
                return false;

            foreach (var feature in water.Features)
                if (feature.IsRiver && OrganicRiverOverlaps(feature, siteBounds))
                    return true;
            return false;
        }

        private static bool OrganicRiverOverlaps(InlandWaterFootprintPlan.Feature feature, Rect bounds)
        {
            for (var i = 1; i < feature.Points.Count; i++)
            {
                var segment = new OrganicRiverSegment(feature.Points[i - 1], feature.Points[i]);
                if (OrganicRiverSegmentOverlaps(segment, bounds, RiverfrontStreetOffset + RiverfrontLotDepth))
                    return true;
            }
            return false;
        }

        private static bool OrganicRiverSegmentOverlaps(OrganicRiverSegment segment, Rect bounds, float margin)
        {
            var low = Vector2.Min(segment.Start, segment.End);
            var high = Vector2.Max(segment.Start, segment.End);
            var radius = segment.Width + margin;
            return low.x - radius <= bounds.xMax && high.x + radius >= bounds.xMin &&
                   low.y - radius <= bounds.yMax && high.y + radius >= bounds.yMin;
        }

        internal static void ApplyOrganicRiverfront(
            OrganicStreetLayout streets, CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved,
            RoadNetworkSettings settings, InlandWaterFootprintPlan water)
        {
            if (streets == null || water == null)
                return;

            var half = new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters);
            var bounds = new Rect(layout.centerXZ - half, half * 2f);
            var rivers = CollectOrganicCityRivers(water, bounds);
            if (rivers.Count == 0)
                return;

            var width = ResolveUnifiedCityRoadWidthMeters(settings);
            var setback = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
            var original = ReadOrganicRiverRoads(streets);
            var bridges = SelectOrganicRiverBridges(original, rivers, bounds.center);
            var roads = TrimOrganicRiverRoads(original, bridges, rivers);
            var banks = BuildOrganicBankRoads(water, rivers, roads, bounds, width);
            WriteOrganicRiverRoads(streets, roads, banks, rivers, width);
            ShapeOrganicRiverLots(streets, rivers, banks, bounds, width, setback);
        }

        private static List<OrganicRiverSegment> CollectOrganicCityRivers(InlandWaterFootprintPlan water, Rect bounds)
        {
            var result = new List<OrganicRiverSegment>();
            foreach (var feature in water.Features)
            {
                if (!feature.IsRiver)
                    continue;
                for (var i = 1; i < feature.Points.Count; i++)
                {
                    var segment = new OrganicRiverSegment(feature.Points[i - 1], feature.Points[i]);
                    if (OrganicRiverSegmentOverlaps(segment, bounds, RiverfrontStreetOffset + RiverfrontLotDepth))
                        result.Add(segment);
                }
            }
            return result;
        }

        private static List<OrganicRiverRoad> ReadOrganicRiverRoads(OrganicStreetLayout streets)
        {
            var roads = new List<OrganicRiverRoad>(streets.Streets.Count + streets.DetailStreets.Count);
            foreach (var (start, end) in streets.Streets)
                roads.Add(new OrganicRiverRoad(new List<Vector2> { start, end }));
            foreach (var detail in streets.DetailStreets)
                roads.Add(new OrganicRiverRoad(detail.pointsXZ, detail));
            return roads;
        }

        private static List<List<Vector2>> SelectOrganicRiverBridges(
            List<OrganicRiverRoad> roads, List<OrganicRiverSegment> rivers, Vector2 center)
        {
            var candidates = new List<(List<Vector2> Path, Vector2 Mid, float Score)>();
            var nodes = BuildOrganicRiverNodes(roads);
            var visited = new HashSet<int>();
            for (var i = 0; i < roads.Count; i++)
            {
                if (!OrganicRoadTouchesRiver(roads[i].Points, rivers, RiverStreetSetback) || !visited.Add(i))
                    continue;
                var path = new List<Vector2>(roads[i].Points);
                ExtendOrganicRiverBridge(path, roads, nodes, rivers, visited);
                path.Reverse();
                ExtendOrganicRiverBridge(path, roads, nodes, rivers, visited);
                AddOrganicRiverBridgeCandidate(candidates, path, rivers, center);
            }

            candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
            // The river-town target is a bridge every 400-600 m through the crossing; a city gets
            // one per reach instead of the old hard two, which left 1.5 km of river unbridged.
            var bridges = new List<List<Vector2>>(MaxOrganicRiverBridges);
            var mids = new List<Vector2>(MaxOrganicRiverBridges);
            foreach (var item in candidates)
            {
                var crowded = false;
                for (var i = 0; i < mids.Count; i++)
                    if ((item.Mid - mids[i]).sqrMagnitude <
                        MinOrganicBridgeSpacingMeters * MinOrganicBridgeSpacingMeters)
                    {
                        crowded = true;
                        break;
                    }
                if (crowded)
                    continue;
                bridges.Add(item.Path);
                mids.Add(item.Mid);
                if (bridges.Count == MaxOrganicRiverBridges)
                    break;
            }
            return bridges;
        }

        private static Dictionary<Vector2, List<int>> BuildOrganicRiverNodes(List<OrganicRiverRoad> roads)
        {
            var nodes = new Dictionary<Vector2, List<int>>();
            for (var i = 0; i < roads.Count; i++)
            {
                AddOrganicRiverNode(nodes, roads[i].Points[0], i);
                AddOrganicRiverNode(nodes, roads[i].Points[^1], i);
            }
            return nodes;
        }

        private static void AddOrganicRiverNode(Dictionary<Vector2, List<int>> nodes, Vector2 point, int road)
        {
            if (!nodes.TryGetValue(point, out var arms))
                nodes[point] = arms = new List<int>(4);
            arms.Add(road);
        }

        private static void ExtendOrganicRiverBridge(
            List<Vector2> path, List<OrganicRiverRoad> roads, Dictionary<Vector2, List<int>> nodes,
            List<OrganicRiverSegment> rivers, HashSet<int> visited)
        {
            for (var count = 0; count < 10 && OrganicPointInRiver(path[^1], rivers, RiverStreetSetback); count++)
            {
                var next = FindOrganicRiverBridgeArm(path, roads, nodes, visited);
                if (next < 0)
                    return;

                visited.Add(next);
                var points = roads[next].Points;
                if (points[0].Equals(path[^1]))
                    for (var i = 1; i < points.Count; i++)
                        path.Add(points[i]);
                else
                    for (var i = points.Count - 2; i >= 0; i--)
                        path.Add(points[i]);
            }
        }

        private static int FindOrganicRiverBridgeArm(
            List<Vector2> path, List<OrganicRiverRoad> roads,
            Dictionary<Vector2, List<int>> nodes, HashSet<int> visited)
        {
            var tip = path[^1];
            var forward = (tip - path[^2]).normalized;
            var score = 0.79f;
            var best = -1;
            foreach (var road in nodes[tip])
            {
                if (visited.Contains(road))
                    continue;
                var points = roads[road].Points;
                var next = points[0].Equals(tip) ? points[1] : points[^2];
                var alignment = Vector2.Dot(forward, (next - tip).normalized);
                if (alignment <= score)
                    continue;
                score = alignment;
                best = road;
            }
            return best;
        }

        private static void AddOrganicRiverBridgeCandidate(
            List<(List<Vector2> Path, Vector2 Mid, float Score)> candidates,
            List<Vector2> path, List<OrganicRiverSegment> rivers, Vector2 center)
        {
            if (OrganicPointInRiver(path[0], rivers, RiverStreetSetback) ||
                OrganicPointInRiver(path[^1], rivers, RiverStreetSetback))
                return;
            if (!ClipOrganicRoadRuns(path, rivers, 0f, inside: true, out var wet) || wet.Count != 1)
                return;

            var span = wet[0];
            var length = Vector2.Distance(span[0], span[^1]);
            if (length < 4f || length > 150f || !OrganicBridgeReachesBothBanks(span, path, rivers))
                return;

            var mid = (span[0] + span[^1]) * 0.5f;
            candidates.Add((path, mid, -length - Vector2.Distance(mid, center) * 0.045f));
        }

        private static bool OrganicBridgeReachesBothBanks(
            List<Vector2> wet, List<Vector2> path, List<OrganicRiverSegment> rivers)
        {
            var center = (wet[0] + wet[^1]) * 0.5f;
            var nearest = FindClosestOrganicRiver(center, rivers, out _);
            var axis = nearest.End - nearest.Start;
            return OrganicCross(axis, path[0] - nearest.Start) * OrganicCross(axis, path[^1] - nearest.Start) < 0f;
        }

        private static List<(OrganicRiverRoad Road, bool Bridge)> TrimOrganicRiverRoads(
            List<OrganicRiverRoad> original, List<List<Vector2>> bridges, List<OrganicRiverSegment> rivers)
        {
            var result = new List<(OrganicRiverRoad Road, bool Bridge)>(original.Count);
            foreach (var road in original)
            {
                if (bridges.Exists(path => OrganicPathIncludesRoad(path, road.Points)))
                    continue;
                if (!ClipOrganicRoadRuns(road.Points, rivers, RiverStreetSetback, inside: false, out var dry))
                {
                    result.Add((road, false));
                    continue;
                }
                foreach (var part in dry)
                    result.Add((new OrganicRiverRoad(part), false));
            }
            foreach (var bridge in bridges)
                result.Add((new OrganicRiverRoad(bridge), true));
            return result;
        }

        private static bool OrganicPathIncludesRoad(List<Vector2> path, List<Vector2> points)
        {
            var first = path.IndexOf(points[0]);
            var last = path.IndexOf(points[^1]);
            return first >= 0 && last >= 0 && Mathf.Abs(first - last) == points.Count - 1;
        }
    }
}
