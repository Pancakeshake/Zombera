// P14 R9 - certifies rail-over-road overpass spans at grade-separated regional road crossings.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class WorldRailPlanner
    {
        private const int MaxRoadOverpasses = 16;
        private const float RoadOverpassEndClearMeters = 4f;
        private const float RoadOverpassMinLengthMeters = 8f;
        private const float RoadOverpassMaxLengthMeters = 60f;
        private const float RoadOverpassStructureToleranceMeters = 1f;

        private static WorldRailPlan AddRoadOverpasses(WorldRailPlan plan, IReadOnlyList<RoadPolyline> roads,
            LandformField field)
        {
            if (plan == null || field == null || roads == null || plan.Links.Count == 0)
                return plan;

            var links = new List<WorldRailLink>(plan.Links.Count);
            var added = 0;
            var changedLinks = 0;
            foreach (var link in plan.Links)
            {
                var additions = CollectRoadCrossingSpans(link, roads, field);
                if (additions.Count == 0)
                {
                    links.Add(link);
                    continue;
                }

                var overpasses = MergeRoadOverpasses(link, additions);
                var growth = overpasses.Count - link.RoadOverpasses.Count;
                if (growth > 0)
                {
                    added += growth;
                    changedLinks++;
                }
                links.Add(new WorldRailLink(link.FromSiteId, link.ToSiteId, link.Centerline, link.Bridges,
                    overpasses, link.Tunnels, link.Viaducts));
            }

            System.Console.WriteLine("[W11] rail road overpasses: " + added + " spans on " + changedLinks + " links");
            return new WorldRailPlan(new List<WorldRailStation>(plan.Stations), links, plan.Omissions,
                plan.IsInterchangePlan);
        }

        private static List<OverpassSpan> CollectRoadCrossingSpans(WorldRailLink link, IReadOnlyList<RoadPolyline> roads,
            LandformField field)
        {
            var spans = new List<OverpassSpan>();
            var line = link.Centerline;
            if (line == null || line.Count < 2)
                return spans;
            for (var i = 0; i < line.Count - 1; i++)
            {
                var a = XZ(line[i]);
                var b = XZ(line[i + 1]);
                if ((b - a).sqrMagnitude < 0.0001f)
                    continue;
                foreach (var road in roads)
                    if (TryFindRoadCrossing(link, i, a, b, road, field, out var span))
                        spans.Add(span);
            }
            return spans;
        }

        private static bool TryFindRoadCrossing(WorldRailLink link, int segment, Vector2 a, Vector2 b,
            RoadPolyline road, LandformField field, out OverpassSpan span)
        {
            span = default;
            if (road?.pointsXZ is not { Count: >= 2 })
                return false;
            for (var j = 1; j < road.pointsXZ.Count; j++)
            {
                if (!TryIntersection(a, b, road.pointsXZ[j - 1], road.pointsXZ[j], out var point, out var t))
                    continue;
                if (InsideExistingStructure(link, point))
                    continue;
                var railY = Mathf.Lerp(link.Centerline[segment].y, link.Centerline[segment + 1].y, t);
                var ground = LandformFieldSampling.SampleBilinear(field, point.x, point.y);
                if (railY - ground < RoadOverpassMinimumRailClearance)
                    continue;
                if (!TrySpanEnds(link.Centerline, segment, point,
                        road.widthMeters * 0.5f + RoadOverpassEndClearMeters, out var first, out var last))
                    continue;
                span = new OverpassSpan(first, last);
                return true;
            }
            return false;
        }

        private static bool TryIntersection(Vector2 a, Vector2 b, Vector2 c, Vector2 d,
            out Vector2 point, out float t)
        {
            point = default;
            t = 0f;
            if (!SegmentsCross(a, b, c, d))
                return false;
            var rail = b - a;
            var road = d - c;
            t = Cross(c - a, road) / Cross(rail, road);
            point = a + rail * t;
            return true;
        }

        private static bool InsideExistingStructure(WorldRailLink link, Vector2 point)
        {
            var toleranceSq = RoadOverpassStructureToleranceMeters * RoadOverpassStructureToleranceMeters;
            foreach (var span in link.Bridges)
                if (DistanceSqToSegment(point, span.StartXZ, span.EndXZ) <= toleranceSq)
                    return true;
            foreach (var span in link.RoadOverpasses)
                if (DistanceSqToSegment(point, span.StartXZ, span.EndXZ) <= toleranceSq)
                    return true;
            return false;
        }

        private static float DistanceSqToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var run = b - a;
            var lengthSq = run.sqrMagnitude;
            if (lengthSq < 0.0001f)
                return (point - a).sqrMagnitude;
            var t = Mathf.Clamp01(Vector2.Dot(point - a, run) / lengthSq);
            return (point - (a + run * t)).sqrMagnitude;
        }

        private static bool TrySpanEnds(IReadOnlyList<Vector3> line, int segment, Vector2 point, float reach,
            out int first, out int last)
        {
            var reachSq = reach * reach;
            first = -1;
            last = -1;
            for (var i = segment; i >= 0; i--)
            {
                if ((XZ(line[i]) - point).sqrMagnitude < reachSq)
                    continue;
                first = i;
                break;
            }
            for (var i = segment + 1; i < line.Count; i++)
            {
                if ((XZ(line[i]) - point).sqrMagnitude < reachSq)
                    continue;
                last = i;
                break;
            }
            if (first < 0 || last < 0 || last <= first)
                return false;
            var length = Vector2.Distance(XZ(line[first]), XZ(line[last]));
            return length >= RoadOverpassMinLengthMeters && length <= RoadOverpassMaxLengthMeters;
        }

        private static List<WorldRailBridge> MergeRoadOverpasses(WorldRailLink link, List<OverpassSpan> additions)
        {
            var spans = new List<OverpassSpan>(link.RoadOverpasses.Count + additions.Count);
            foreach (var existing in link.RoadOverpasses)
                spans.Add(ToSpan(link.Centerline, existing));
            spans.AddRange(additions);
            MergeSpans(spans, link.Centerline);
            if (spans.Count > MaxRoadOverpasses)
                spans.RemoveRange(MaxRoadOverpasses, spans.Count - MaxRoadOverpasses);

            var overpasses = new List<WorldRailBridge>(spans.Count);
            foreach (var span in spans)
                overpasses.Add(new WorldRailBridge(XZ(link.Centerline[span.First]), XZ(link.Centerline[span.Last])));
            return overpasses;
        }

        private static OverpassSpan ToSpan(IReadOnlyList<Vector3> line, WorldRailBridge bridge)
        {
            var first = NearestVertex(line, bridge.StartXZ);
            var last = NearestVertex(line, bridge.EndXZ);
            return first <= last ? new OverpassSpan(first, last) : new OverpassSpan(last, first);
        }

        private static int NearestVertex(IReadOnlyList<Vector3> line, Vector2 point)
        {
            var nearest = 0;
            var best = float.PositiveInfinity;
            for (var i = 0; i < line.Count; i++)
            {
                var delta = XZ(line[i]) - point;
                if (delta.sqrMagnitude >= best)
                    continue;
                best = delta.sqrMagnitude;
                nearest = i;
            }
            return nearest;
        }

        private static void MergeSpans(List<OverpassSpan> spans, IReadOnlyList<Vector3> line)
        {
            spans.Sort(CompareSpans);
            var write = 0;
            for (var read = 1; read < spans.Count; read++)
            {
                var length = Vector2.Distance(XZ(line[spans[write].First]), XZ(line[spans[read].Last]));
                if (spans[read].First <= spans[write].Last + 1 && length <= RoadOverpassMaxLengthMeters)
                {
                    spans[write] = new OverpassSpan(spans[write].First,
                        Mathf.Max(spans[write].Last, spans[read].Last));
                    continue;
                }
                write++;
                spans[write] = spans[read];
            }
            if (spans.Count > write + 1)
                spans.RemoveRange(write + 1, spans.Count - write - 1);
        }

        private static int CompareSpans(OverpassSpan a, OverpassSpan b) =>
            a.First != b.First ? a.First.CompareTo(b.First) : a.Last.CompareTo(b.Last);

        private readonly struct OverpassSpan
        {
            public readonly int First;
            public readonly int Last;

            public OverpassSpan(int first, int last)
            {
                First = first;
                Last = last;
            }
        }
    }
}
