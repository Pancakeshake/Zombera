using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // CityLotFlow partial: long lotless spans are cut where the network still links their ends within a short detour.
    public static partial class CityLotFlow
    {
        private const float LotlessSpanMinMeters = 80f;
        private const float LotlessDetourFactor = 3f;
        private const float LotlessDetourSlackMeters = 200f;

        private struct LotlessSpan
        {
            public int Road;
            public int First;
            public int Last;
            public float Length;
        }

        private static bool CutLotlessSpans(List<RoadPolyline> roads, List<Rect> lots)
        {
            if (roads == null || lots == null)
                return false;
            var spans = LotlessSpanCandidates(roads, lots);
            if (spans.Count == 0)
                return false;
            spans.Sort((left, right) => right.Length.CompareTo(left.Length));
            var graph = new LotlessGraph(roads);
            var removed = new bool[roads.Count][];
            var cut = false;
            for (var i = 0; i < spans.Count; i++)
                cut |= AcceptLotlessSpan(spans[i], roads, graph, removed);
            if (!cut)
                return false;
            SplitLotlessRoads(roads, removed);
            return true;
        }

        private static List<LotlessSpan> LotlessSpanCandidates(List<RoadPolyline> roads, List<Rect> lots)
        {
            var spans = new List<LotlessSpan>();
            for (var r = 0; r < roads.Count; r++)
                AddRoadSpans(roads[r], r, lots, spans);
            DropJoinedSpans(spans, roads);
            return spans;
        }

        private static void AddRoadSpans(RoadPolyline road, int index, List<Rect> lots, List<LotlessSpan> spans)
        {
            if (LotlessProtected(road))
                return;
            var points = road.pointsXZ;
            var halfWidth = Mathf.Max(3f, 0.5f * road.widthMeters);
            var start = -1;
            var length = 0f;
            for (var segment = 1; segment <= points.Count; segment++)
            {
                if (segment < points.Count &&
                    !FrontsLot(points[segment - 1], points[segment], halfWidth, lots))
                {
                    if (start < 0)
                    {
                        start = segment;
                        length = 0f;
                    }

                    length += Vector2.Distance(points[segment - 1], points[segment]);
                    continue;
                }

                if (start >= 0 && length >= LotlessSpanMinMeters)
                    spans.Add(new LotlessSpan { Road = index, First = start, Last = segment - 1, Length = length });
                start = -1;
            }
        }

        private static void DropJoinedSpans(List<LotlessSpan> spans, List<RoadPolyline> roads)
        {
            var kept = 0;
            for (var i = 0; i < spans.Count; i++)
                if (!SpanJoinedInMiddle(spans[i], roads))
                    spans[kept++] = spans[i];
            spans.RemoveRange(kept, spans.Count - kept);
        }

        private static bool SpanJoinedInMiddle(LotlessSpan span, List<RoadPolyline> roads)
        {
            var points = roads[span.Road].pointsXZ;
            for (var r = 0; r < roads.Count; r++)
                if (r != span.Road && RoadEndJoinsMiddle(roads[r], points, span))
                    return true;
            return false;
        }

        private static bool RoadEndJoinsMiddle(RoadPolyline road, List<Vector2> spanPoints, LotlessSpan span)
        {
            var points = road.pointsXZ;
            if (points == null || points.Count == 0)
                return false;
            if (EndJoinsMiddle(points[0], spanPoints, span))
                return true;
            var last = points[points.Count - 1];
            return points.Count > 1 && Vector2.Distance(last, points[0]) > 1e-3f &&
                   EndJoinsMiddle(last, spanPoints, span);
        }

        private static bool EndJoinsMiddle(Vector2 end, List<Vector2> points, LotlessSpan span)
        {
            if (Vector2.Distance(end, points[span.First - 1]) <= RoadJoinMeters ||
                Vector2.Distance(end, points[span.Last]) <= RoadJoinMeters)
                return false;
            for (var s = span.First; s <= span.Last; s++)
                if (PointSegmentDistance(end, points[s - 1], points[s]) <= RoadJoinMeters)
                    return true;
            return false;
        }

        private static bool AcceptLotlessSpan(LotlessSpan span, List<RoadPolyline> roads, LotlessGraph graph,
            bool[][] removed)
        {
            SetSpanRemoved(graph, span, true);
            var cutoff = LotlessDetourFactor * span.Length + LotlessDetourSlackMeters;
            if (!graph.Within(graph.NodeOf(span.Road, span.First - 1), graph.NodeOf(span.Road, span.Last), cutoff))
            {
                SetSpanRemoved(graph, span, false);
                return false;
            }

            var mask = removed[span.Road] ??= new bool[roads[span.Road].pointsXZ.Count];
            for (var s = span.First; s <= span.Last; s++)
                mask[s] = true;
            return true;
        }

        private static void SetSpanRemoved(LotlessGraph graph, LotlessSpan span, bool removed)
        {
            for (var s = span.First; s <= span.Last; s++)
                graph.SetRemoved(span.Road, s, removed);
        }

        private static void SplitLotlessRoads(List<RoadPolyline> roads, bool[][] removed)
        {
            var count = roads.Count;
            var emptied = new HashSet<RoadPolyline>();
            for (var r = 0; r < count; r++)
                if (removed[r] != null && !SplitLotlessRoad(roads, r, removed[r]))
                    emptied.Add(roads[r]);
            roads.RemoveAll(emptied.Contains);
        }

        // Returns false when no piece of the road is kept (the whole road was a cut span).
        private static bool SplitLotlessRoad(List<RoadPolyline> roads, int index, bool[] removed)
        {
            var road = roads[index];
            var points = road.pointsXZ;
            var profile = road.profileY != null && road.profileY.Count == points.Count ? road.profileY : null;
            var start = -1;
            var replace = true;
            for (var segment = 1; segment <= points.Count; segment++)
            {
                if (segment < points.Count && !removed[segment])
                {
                    if (start < 0)
                        start = segment - 1;
                    continue;
                }

                if (start < 0)
                    continue;
                replace = AddLotlessPiece(roads, road, points, profile, start, segment - 1, replace);
                start = -1;
            }

            return !replace;
        }

        private static bool AddLotlessPiece(List<RoadPolyline> roads, RoadPolyline road, List<Vector2> points,
            List<float> profile, int start, int end, bool replace)
        {
            if (end <= start)
                return replace;
            var count = end - start + 1;
            var piecePoints = points.GetRange(start, count);
            var pieceProfile = profile?.GetRange(start, count);
            if (replace)
            {
                road.pointsXZ = piecePoints;
                if (pieceProfile != null)
                    road.profileY = pieceProfile;
                return false;
            }

            var piece = CopyLotlessRoad(road, NextId(roads, road.id / 10000 * 10000));
            piece.pointsXZ = piecePoints;
            piece.profileY = pieceProfile;
            roads.Add(piece);
            return false;
        }

        private static RoadPolyline CopyLotlessRoad(RoadPolyline source, int id) =>
            new()
            {
                id = id,
                roadClass = source.roadClass,
                widthMeters = source.widthMeters,
                preserveWorldPath = source.preserveWorldPath,
                curvedMarkers = source.curvedMarkers,
                isOrganicRiverBridge = source.isOrganicRiverBridge,
                isOrganicHarborAccess = source.isOrganicHarborAccess,
                isShoreAccess = source.isShoreAccess,
                isDirtTrack = source.isDirtTrack,
                isRegionalConnector = source.isRegionalConnector,
                isGradeKeptForAccess = source.isGradeKeptForAccess,
                isStreetGradeLane = source.isStreetGradeLane, isServiceLane = source.isServiceLane,
                turnaroundRadiusMeters = source.turnaroundRadiusMeters
            };
    }
}
