using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: city streets that front no lot are trimmed (stubs, dead tails, loops hanging by one point).
    public static partial class CityLotFlow
    {
        private const float LotFrontReachMeters = 15f;
        private const float LotFrontStepMeters = 6f;
        private const float LotlessAttachMergeMeters = 16f;
        private const int LotlessTrimPasses = 8;

        public static void TrimLotlessStreets(IReadOnlyList<CityGroundLot> lots, List<RoadPolyline> roads)
        {
            if (lots == null || roads == null)
                return;

            var lotRects = LotRects(lots);
            RunLotlessPasses(roads, lotRects);
            if (CutLotlessSpans(roads, lotRects))
                RunLotlessPasses(roads, lotRects);
            JoinNearMissEnds(roads, lotRects);
        }

        private static void RunLotlessPasses(List<RoadPolyline> roads, List<Rect> lotRects)
        {
            for (var pass = 0; pass < LotlessTrimPasses; pass++)
            {
                var stubs = DropLotlessStubs(roads, lotRects);
                var tails = TrimLotlessTails(roads, lotRects);
                if (!stubs && !tails)
                    break;
            }

            DropLotlessLoops(roads, lotRects);
        }

        private static List<Rect> LotRects(IReadOnlyList<CityGroundLot> lots)
        {
            var rects = new List<Rect>(lots.Count);
            for (var i = 0; i < lots.Count; i++)
            {
                var bounds = lots[i]?.Bounds;
                if (bounds == null || bounds.Length != 4)
                    continue;
                rects.Add(Rect.MinMaxRect(bounds[0], bounds[1], bounds[2], bounds[3]));
            }

            return rects;
        }

        private static bool LotlessProtected(RoadPolyline road) =>
            road.pointsXZ == null || road.pointsXZ.Count < 2 || KeptWhole(road) ||
            road.roadClass == RoadClass.Highway || road.isDirtTrack ||
            (road.id >= 580000 && road.id < 590000);

        private static bool FrontsLot(Vector2 a, Vector2 b, float halfWidth, List<Rect> lots)
        {
            var reach = halfWidth + LotFrontReachMeters;
            var bounds = Expanded(SegmentBounds(a, b), reach);
            for (var i = 0; i < lots.Count; i++)
                if (bounds.Overlaps(lots[i]) && SegmentFrontsLot(a, b, lots[i], reach))
                    return true;
            return false;
        }

        private static bool SegmentFrontsLot(Vector2 a, Vector2 b, Rect lot, float reach)
        {
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b) / LotFrontStepMeters));
            for (var s = 0; s <= steps; s++)
                if (PointRectDistance(Vector2.Lerp(a, b, s / (float)steps), lot) <= reach)
                    return true;
            return false;
        }

        private static float PointRectDistance(Vector2 point, Rect rect) =>
            Vector2.Distance(point,
                new Vector2(Mathf.Clamp(point.x, rect.xMin, rect.xMax), Mathf.Clamp(point.y, rect.yMin, rect.yMax)));

        private static Rect SegmentBounds(Vector2 a, Vector2 b) =>
            Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

        private static bool FrontsAnyLot(RoadPolyline road, List<Rect> lots)
        {
            var halfWidth = Mathf.Max(3f, 0.5f * road.widthMeters);
            var points = road.pointsXZ;
            for (var i = 1; i < points.Count; i++)
                if (FrontsLot(points[i - 1], points[i], halfWidth, lots))
                    return true;
            return false;
        }

        private static bool FreeEnd(List<RoadPolyline> roads, RoadPolyline road, Vector2 end) =>
            !SegmentNearEdges(end, end, OtherRoadEdges(roads, road), RoadJoinMeters);

        private static bool DropLotlessStubs(List<RoadPolyline> roads, List<Rect> lots)
        {
            var kept = new List<RoadPolyline>(roads.Count);
            for (var i = 0; i < roads.Count; i++)
                if (!LotlessStub(roads, roads[i], lots))
                    kept.Add(roads[i]);

            if (kept.Count == roads.Count)
                return false;
            roads.Clear();
            roads.AddRange(kept);
            return true;
        }

        private static bool LotlessStub(List<RoadPolyline> roads, RoadPolyline road, List<Rect> lots)
        {
            if (LotlessProtected(road) || FrontsAnyLot(road, lots))
                return false;
            var points = road.pointsXZ;
            return FreeEnd(roads, road, points[0]) || FreeEnd(roads, road, points[points.Count - 1]);
        }

        private static bool TrimLotlessTails(List<RoadPolyline> roads, List<Rect> lots)
        {
            var changed = false;
            for (var i = 0; i < roads.Count; i++)
                changed |= TrimLotlessTail(roads, roads[i], lots);
            return changed;
        }

        private static bool TrimLotlessTail(List<RoadPolyline> roads, RoadPolyline road, List<Rect> lots)
        {
            if (LotlessProtected(road))
                return false;
            var points = road.pointsXZ;
            var halfWidth = Mathf.Max(3f, 0.5f * road.widthMeters);
            var first = FirstFrontingSegment(points, halfWidth, lots);
            if (first < 0)
                return false;
            var last = LastFrontingSegment(points, halfWidth, lots);
            var edges = OtherRoadEdges(roads, road);
            var start = FreeEnd(roads, road, points[0]) ? FirstJoinedPoint(points, first, edges) : 0;
            var end = FreeEnd(roads, road, points[points.Count - 1]) ? LastJoinedPoint(points, last, edges) : points.Count - 1;
            if (start == 0 && end == points.Count - 1)
                return false;
            if (road.profileY != null && road.profileY.Count == points.Count)
                road.profileY = road.profileY.GetRange(start, end - start + 1);
            road.pointsXZ = points.GetRange(start, end - start + 1);
            return true;
        }

        // A free tail that passes a junction is cut just past it, not back to the last lot (P12 R106). The segment's
        // near-lot end is skipped so a junction at the last fronting point does not keep the whole bare segment.
        private static int LastJoinedPoint(List<Vector2> points, int last, List<(Vector2 A, Vector2 B)> edges)
        {
            for (var i = points.Count - 1; i > last; i--)
                if (SegmentNearEdges(Vector2.MoveTowards(points[i - 1], points[i], 2f * RoadJoinMeters), points[i], edges, RoadJoinMeters))
                    return i;
            return last;
        }

        private static int FirstJoinedPoint(List<Vector2> points, int first, List<(Vector2 A, Vector2 B)> edges)
        {
            for (var i = 1; i < first; i++)
                if (SegmentNearEdges(points[i - 1], Vector2.MoveTowards(points[i], points[i - 1], 2f * RoadJoinMeters), edges, RoadJoinMeters))
                    return i - 1;
            return first - 1;
        }

        private static int FirstFrontingSegment(List<Vector2> points, float halfWidth, List<Rect> lots)
        {
            for (var i = 1; i < points.Count; i++)
                if (FrontsLot(points[i - 1], points[i], halfWidth, lots))
                    return i;
            return -1;
        }

        private static int LastFrontingSegment(List<Vector2> points, float halfWidth, List<Rect> lots)
        {
            for (var i = points.Count - 1; i >= 1; i--)
                if (FrontsLot(points[i - 1], points[i], halfWidth, lots))
                    return i;
            return -1;
        }

        private static void DropLotlessLoops(List<RoadPolyline> roads, List<Rect> lots)
        {
            var lotless = LotlessRoads(roads, lots);
            if (lotless.Count == 0)
                return;
            var drop = new HashSet<RoadPolyline>();
            var components = LotlessComponents(lotless);
            for (var c = 0; c < components.Count; c++)
                if (HangsByAtMostOnePoint(roads, components[c]))
                    drop.UnionWith(components[c]);
            roads.RemoveAll(drop.Contains);
        }

        private static List<RoadPolyline> LotlessRoads(List<RoadPolyline> roads, List<Rect> lots)
        {
            var lotless = new List<RoadPolyline>();
            for (var i = 0; i < roads.Count; i++)
                if (!LotlessProtected(roads[i]) && !FrontsAnyLot(roads[i], lots))
                    lotless.Add(roads[i]);
            return lotless;
        }

        private static List<List<RoadPolyline>> LotlessComponents(List<RoadPolyline> lotless)
        {
            var parent = Parents(lotless);
            var components = new List<List<RoadPolyline>>();
            var slots = new Dictionary<int, int>();
            for (var i = 0; i < lotless.Count; i++)
            {
                var root = parent[i];
                if (!slots.TryGetValue(root, out var slot))
                {
                    slot = components.Count;
                    slots[root] = slot;
                    components.Add(new List<RoadPolyline>());
                }

                components[slot].Add(lotless[i]);
            }

            return components;
        }

        private static int[] Parents(List<RoadPolyline> lotless)
        {
            var parent = new int[lotless.Count];
            for (var i = 0; i < parent.Length; i++)
                parent[i] = i;
            for (var a = 0; a < lotless.Count; a++)
                JoinLater(lotless, parent, a);
            for (var i = 0; i < parent.Length; i++)
                parent[i] = Find(parent, i);
            return parent;
        }

        private static void JoinLater(List<RoadPolyline> lotless, int[] parent, int a)
        {
            for (var b = a + 1; b < lotless.Count; b++)
                if (LotlessJoin(lotless[a], lotless[b]))
                    parent[Find(parent, a)] = Find(parent, b);
        }

        private static bool LotlessJoin(RoadPolyline a, RoadPolyline b) =>
            EndNearEdges(a, EdgesOf(b)) || EndNearEdges(b, EdgesOf(a));

        private static bool EndNearEdges(RoadPolyline road, List<(Vector2 A, Vector2 B)> edges)
        {
            var points = road.pointsXZ;
            return SegmentNearEdges(points[0], points[0], edges, RoadJoinMeters) ||
                   SegmentNearEdges(points[points.Count - 1], points[points.Count - 1], edges, RoadJoinMeters);
        }

        private static bool HangsByAtMostOnePoint(List<RoadPolyline> roads, List<RoadPolyline> component) =>
            DistinctPoints(Attachments(component, RoadsOutside(roads, component))) <= 1;

        private static List<RoadPolyline> RoadsOutside(List<RoadPolyline> roads, List<RoadPolyline> component)
        {
            var outside = new List<RoadPolyline>(roads.Count - component.Count);
            for (var i = 0; i < roads.Count; i++)
                if (!component.Contains(roads[i]))
                    outside.Add(roads[i]);
            return outside;
        }

        private static List<Vector2> Attachments(List<RoadPolyline> component, List<RoadPolyline> outside)
        {
            var attachments = new List<Vector2>();
            var componentEdges = EdgesOf(component);
            var outsideEdges = EdgesOf(outside);
            for (var i = 0; i < component.Count; i++)
                AddEndsNear(attachments, component[i], outsideEdges);
            for (var i = 0; i < outside.Count; i++)
                AddEndsNear(attachments, outside[i], componentEdges);
            return attachments;
        }

        private static void AddEndsNear(List<Vector2> attachments, RoadPolyline road,
            List<(Vector2 A, Vector2 B)> edges)
        {
            var points = road.pointsXZ;
            if (points == null || points.Count < 2)
                return;
            if (SegmentNearEdges(points[0], points[0], edges, RoadJoinMeters))
                attachments.Add(points[0]);
            var last = points[points.Count - 1];
            if (SegmentNearEdges(last, last, edges, RoadJoinMeters))
                attachments.Add(last);
        }

        private static List<(Vector2 A, Vector2 B)> EdgesOf(List<RoadPolyline> roads)
        {
            var edges = new List<(Vector2 A, Vector2 B)>();
            for (var r = 0; r < roads.Count; r++)
                AddRoadEdges(edges, roads[r]);
            return edges;
        }

        private static List<(Vector2 A, Vector2 B)> EdgesOf(RoadPolyline road)
        {
            var edges = new List<(Vector2 A, Vector2 B)>();
            AddRoadEdges(edges, road);
            return edges;
        }

        private static void AddRoadEdges(List<(Vector2 A, Vector2 B)> edges, RoadPolyline road)
        {
            for (var p = 1; p < road.pointsXZ.Count; p++)
                edges.Add((road.pointsXZ[p - 1], road.pointsXZ[p]));
        }

        private static int DistinctPoints(List<Vector2> points)
        {
            var merged = new List<Vector2>();
            for (var i = 0; i < points.Count; i++)
                if (!NearAnyPoint(merged, points[i]))
                    merged.Add(points[i]);
            return merged.Count;
        }

        private static bool NearAnyPoint(List<Vector2> points, Vector2 point)
        {
            for (var i = 0; i < points.Count; i++)
                if (Vector2.Distance(points[i], point) < LotlessAttachMergeMeters)
                    return true;
            return false;
        }
    }
}
