using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // The town lot pass trims blocks to the dry, buildable ground. The street layout around them is
    // bigger than that ground (a village plan spans the full organic grid), so keep only the streets
    // that serve a surviving block. Ghost grids, lake-rim dock chains and outlying stubs with no town
    // then never reach the map or the street-network count.
    public static partial class CityLotFlow
    {
        private const float RoadServesBlockMeters = 50f;
    // A segment this close to another road's centreline meets it (SegmentNearEdges samples every 12 m).
    private const float RoadJoinMeters = 8f;

        public static void TrimRoadsToBlocks(List<CityNamedArea> blocks, List<RoadPolyline> roads)
        {
            if (roads == null || roads.Count == 0)
                return;
            if (blocks == null || blocks.Count == 0)
            {
                roads.Clear();
                return;
            }

            var edges = new List<(Vector2 A, Vector2 B)>(blocks.Count * 4);
            var bounds = new List<Rect>(blocks.Count);
            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                var outline = block.outlineXZ;
                if (outline == null || outline.Length < 3)
                    continue;
                for (var p = 0; p < outline.Length; p++)
                    edges.Add((outline[p], outline[(p + 1) % outline.Length]));
                bounds.Add(block.boundsXZ);
            }

            var kept = new List<RoadPolyline>(roads.Count);
            var links = new List<RoadPolyline>();
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;
                if (road.isOrganicRiverBridge || RoadServesAnyBlock(road, bounds, edges) ||
                    (road.isShoreAccess && ShoreAccessNearTown(road, bounds)))
                    kept.Add(road);
                else if (road.id is >= 580000 and < 590000)
                    links.Add(road);
            }

            KeepReachableLinks(kept, links);
            roads.Clear();
            roads.AddRange(kept);
            // P19 R16f: a local street keeps its span from the first to the last segment that serves a block or joins
            // another road; the dead-end tail past it claimed a later town's ground (s1 SmallTown_9 lost 120 lots).
            var streets = roads.FindAll(road => !road.isOrganicRiverBridge);
            var joinable = roads.FindAll(road => !road.isOrganicRiverBridge || BridgeLinks(streets, road));
            foreach (var road in roads)
            {
                if (KeptWhole(road) || !DeadTails(joinable, road, edges, out var first, out var last)) continue;
                if (road.profileY != null && road.profileY.Count == road.pointsXZ.Count)
                    road.profileY = road.profileY.GetRange(first - 1, last - first + 2);
                road.pointsXZ = road.pointsXZ.GetRange(first - 1, last - first + 2);
            }
        }

        // P19 R16f2: a bridge is a junction only when both ends meet a street; a stub whose far span was trimmed is not (s1 SmallTown_9).
        private static bool BridgeLinks(List<RoadPolyline> streets, RoadPolyline bridge)
        {
            var points = bridge.pointsXZ;
            var near = OtherRoadEdges(streets, bridge);
            return SegmentNearEdges(points[0], points[0], near, RoadJoinMeters) &&
                   SegmentNearEdges(points[points.Count - 1], points[points.Count - 1], near, RoadJoinMeters);
        }

        private static bool KeptWhole(RoadPolyline road) => road.roadClass == RoadClass.Arterial || road.isOrganicRiverBridge ||
            road.isOrganicHarborAccess || road.isShoreAccess || road.isRegionalConnector || road.isGradeKeptForAccess;

        // shortcut: roads are cut in list order, so two dead tails that cross can keep each other; iterate if that shows up.
        private static bool DeadTails(List<RoadPolyline> roads, RoadPolyline road, List<(Vector2 A, Vector2 B)> edges,
            out int first, out int last)
        {
            var points = road.pointsXZ;
            var reach = RoadServesBlockMeters + Mathf.Max(0f, road.widthMeters);
            List<(Vector2 A, Vector2 B)> joins = null;
            bool Keep(int i) => SegmentNearEdges(points[i - 1], points[i], edges, reach) ||
                                SegmentNearEdges(points[i - 1], points[i], joins ??= OtherRoadEdges(roads, road), RoadJoinMeters);
            for (first = 1; first < points.Count && !Keep(first); first++) { }
            for (last = points.Count - 1; last > first && !Keep(last); last--) { }
            return first < points.Count && (first > 1 || last < points.Count - 1);
        }

        // P19 R21g: a plan link (JoinStreetComponents) crosses open land to an island, so it serves no block; keep it
        // while a chain of links reaches a kept street. A chain that reaches none is an orphan stub.
        private static void KeepReachableLinks(List<RoadPolyline> kept, List<RoadPolyline> links)
        {
            var pending = links;
            while (pending.Count > 0)
            {
                var joined = pending.FindAll(link => TouchesStreet(kept, link));
                if (joined.Count == 0)
                    return;
                kept.AddRange(joined);
                pending = pending.FindAll(link => !joined.Contains(link));
            }
        }

        private static bool TouchesStreet(List<RoadPolyline> streets, RoadPolyline road)
        {
            var points = road.pointsXZ;
            var near = OtherRoadEdges(streets, road);
            return SegmentNearEdges(points[0], points[0], near, RoadJoinMeters) ||
                   SegmentNearEdges(points[points.Count - 1], points[points.Count - 1], near, RoadJoinMeters);
        }

        private static List<(Vector2 A, Vector2 B)> OtherRoadEdges(List<RoadPolyline> roads, RoadPolyline road)
        {
            var near = Expanded(RoadBounds(road.pointsXZ), RoadJoinMeters);
            var joins = new List<(Vector2 A, Vector2 B)>();
            foreach (var other in roads)
                if (other != road && near.Overlaps(RoadBounds(other.pointsXZ)))
                    for (var p = 1; p < other.pointsXZ.Count; p++) joins.Add((other.pointsXZ[p - 1], other.pointsXZ[p]));
            return joins;
        }

        private static bool ShoreAccessNearTown(RoadPolyline road, List<Rect> bounds)
        {
            var roadBounds = RoadBounds(road.pointsXZ);
            for (var i = 0; i < bounds.Count; i++)
                if (Expanded(bounds[i], 250f).Overlaps(roadBounds))
                    return true;
            return false;
        }

        private static bool RoadServesAnyBlock(RoadPolyline road, List<Rect> bounds,
            List<(Vector2 A, Vector2 B)> edges)
        {
            var points = road.pointsXZ;
            var reach = RoadServesBlockMeters + Mathf.Max(0f, road.widthMeters);
            for (var b = 0; b < bounds.Count; b++)
            {
                if (!Expanded(bounds[b], reach).Overlaps(RoadBounds(points)))
                    continue;
                for (var i = 1; i < points.Count; i++)
                    if (SegmentNearEdges(points[i - 1], points[i], edges, reach))
                        return true;
            }

            return false;
        }

        private static bool SegmentNearEdges(Vector2 a, Vector2 b,
            List<(Vector2 A, Vector2 B)> edges, float reach)
        {
            var samples = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / 12f));
            for (var s = 0; s <= samples; s++)
            {
                var point = Vector2.Lerp(a, b, s / (float)samples);
                for (var e = 0; e < edges.Count; e++)
                    if (PointSegmentDistance(point, edges[e].A, edges[e].B) <= reach)
                        return true;
            }

            return false;
        }

        private static Rect RoadBounds(List<Vector2> points)
        {
            var min = points[0];
            var max = points[0];
            for (var i = 1; i < points.Count; i++)
            {
                min = Vector2.Min(min, points[i]);
                max = Vector2.Max(max, points[i]);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static Rect Expanded(Rect rect, float margin) =>
            Rect.MinMaxRect(rect.xMin - margin, rect.yMin - margin, rect.xMax + margin, rect.yMax + margin);

        private static float PointSegmentDistance(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }
    }
}
