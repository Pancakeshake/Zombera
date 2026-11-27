using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Cuts block faces along any street that enters them. A graze trims the corner; a crossing street
    // splits the block. Streets stay untouched, so the network keeps its junctions, and the cut edges
    // become frontage on the street that made them.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float BlockFaceMinAreaMeters = 20f;
        private const float BlockFaceGuardMeters = 0.5f;
        private const float BlockFaceMinRunMeters = 0.5f;

        private readonly struct BlockCutSegment
        {
            public BlockCutSegment(Vector2 start, Vector2 end, float halfWidth)
            {
                Start = start;
                End = end;
                HalfWidth = halfWidth;
            }

            public Vector2 Start { get; }
            public Vector2 End { get; }
            public float HalfWidth { get; }
        }

        private static void CutBlocksAgainstStreets(OrganicStreetLayout streets)
        {
            if (streets == null || streets.Blocks.Count == 0)
                return;
            var segments = CollectBlockCutSegments(streets);
            if (segments.Count == 0)
                return;
            var result = new List<OrganicStreetBlock>(streets.Blocks.Count + 8);
            foreach (var block in streets.Blocks)
            {
                var pieces = new List<OrganicStreetBlock>(2) { block };
                foreach (var segment in segments)
                {
                    if (!SegmentNearOutline(segment, block.Outline, 2f))
                        continue;
                    var next = new List<OrganicStreetBlock>(pieces.Count + 1);
                    foreach (var piece in pieces)
                    {
                        if (LongestInteriorRun(segment, piece.Outline) < BlockFaceMinRunMeters)
                        {
                            next.Add(piece);
                            continue;
                        }

                        var half = Mathf.Max(1f, segment.HalfWidth + 1f);
                        var high = ClipToHalfPlane(piece.Outline, segment.Start,
                            new Vector2(-(segment.End.y - segment.Start.y), segment.End.x - segment.Start.x)
                                .normalized, half);
                        var low = ClipToHalfPlane(piece.Outline, segment.Start,
                            new Vector2(segment.End.y - segment.Start.y, -(segment.End.x - segment.Start.x))
                                .normalized, half);
                        var added = false;
                        AddPiece(high);
                        AddPiece(low);
                        if (!added)
                            next.Add(piece);

                        void AddPiece(List<Vector2> polygon)
                        {
                            if (CityNamedAreaPolygonUtility.ComputePolygonArea(polygon) < BlockFaceMinAreaMeters)
                                return;
                            next.Add(BuildCutBlock(piece, polygon, segment, half));
                            added = true;
                        }
                    }

                    pieces = next;
                }

                result.AddRange(pieces);
            }

            streets.Blocks.Clear();
            streets.Blocks.AddRange(result);
        }

        private static List<BlockCutSegment> CollectBlockCutSegments(OrganicStreetLayout streets)
        {
            var segments = new List<BlockCutSegment>(streets.DetailStreets.Count * 2);
            foreach (var road in streets.DetailStreets)
            {
                var points = road.pointsXZ;
                if (points == null)
                    continue;
                var half = Mathf.Max(1f, road.widthMeters * 0.5f);
                for (var i = 1; i < points.Count; i++)
                    if ((points[i] - points[i - 1]).sqrMagnitude > 1f)
                        segments.Add(new BlockCutSegment(points[i - 1], points[i], half));
            }

            return segments;
        }

        private static bool SegmentNearOutline(in BlockCutSegment segment, List<Vector2> outline, float margin)
        {
            var min = Vector2.Min(segment.Start, segment.End) - Vector2.one * margin;
            var max = Vector2.Max(segment.Start, segment.End) + Vector2.one * margin;
            foreach (var point in outline)
            {
                if (point.x < min.x || point.x > max.x || point.y < min.y || point.y > max.y)
                    continue;
                return true;
            }

            var bounds = CityNamedAreaPolygonUtility.ComputeBounds(outline);
            return max.x >= bounds.xMin && max.y >= bounds.yMin &&
                   min.x <= bounds.xMax && min.y <= bounds.yMax;
        }

        private static float LongestInteriorRun(in BlockCutSegment segment, List<Vector2> outline)
        {
            var length = Vector2.Distance(segment.Start, segment.End);
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / 2f));
            var run = 0f;
            var longest = 0f;
            for (var i = 0; i <= steps; i++)
            {
                var point = Vector2.Lerp(segment.Start, segment.End, i / (float)steps);
                var inside = CityNamedAreaPolygonUtility.ContainsPoint(outline, point) &&
                             DistanceToOutline(outline, point) > BlockFaceGuardMeters;
                if (!inside)
                {
                    longest = Mathf.Max(longest, run);
                    run = 0f;
                    continue;
                }

                run += length / steps;
            }

            return Mathf.Max(longest, run);
        }

        private static OrganicStreetBlock BuildCutBlock(OrganicStreetBlock source, List<Vector2> outline,
            in BlockCutSegment segment, float half)
        {
            var block = new OrganicStreetBlock(source.GridX, source.GridZ, outline)
            {
                IsResidentialFrontage = source.IsResidentialFrontage,
                IsHarborFrontage = source.IsHarborFrontage
            };
            CopyEdges(source.ExteriorEdges, block.ExteriorEdges, outline);
            CopyEdges(source.OpenEdges, block.OpenEdges, outline);
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                if (!EdgeFacesSegment(a, b, segment, half + 1.2f))
                    continue;
                block.ExteriorEdges.Add((a, b));
                block.OpenEdges.Add((a, b));
            }

            return block;
        }

        private static void CopyEdges(List<(Vector2 Start, Vector2 End)> source,
            List<(Vector2 Start, Vector2 End)> destination, List<Vector2> outline)
        {
            foreach (var edge in source)
                if (DistanceToOutline(outline, edge.Start) < 0.6f &&
                    DistanceToOutline(outline, edge.End) < 0.6f)
                    destination.Add(edge);
        }

        private static bool EdgeFacesSegment(Vector2 a, Vector2 b, in BlockCutSegment segment, float reach)
        {
            var direction = b - a;
            var length = direction.magnitude;
            if (length < 0.5f)
                return false;
            direction /= length;
            var street = segment.End - segment.Start;
            if (street.sqrMagnitude < 1f)
                return false;
            street.Normalize();
            return Mathf.Abs(Vector2.Dot(direction, street)) >= 0.86f &&
                   PointSegmentDistance((a + b) * 0.5f, segment.Start, segment.End) <= reach;
        }

        private static List<Vector2> ClipToHalfPlane(
            List<Vector2> polygon, Vector2 origin, Vector2 normal, float offset)
        {
            var result = new List<Vector2>(polygon.Count + 2);
            var previous = polygon[polygon.Count - 1];
            var previousInside = Vector2.Dot(previous - origin, normal) >= offset;
            for (var i = 0; i < polygon.Count; i++)
            {
                var current = polygon[i];
                var currentInside = Vector2.Dot(current - origin, normal) >= offset;
                if (currentInside != previousInside)
                {
                    var delta = Vector2.Dot(current - previous, normal);
                    var t = Mathf.Abs(delta) < 0.0001f
                        ? 0.5f
                        : (offset - Vector2.Dot(previous - origin, normal)) / delta;
                    result.Add(Vector2.Lerp(previous, current, Mathf.Clamp01(t)));
                }

                if (currentInside)
                    result.Add(current);
                previous = current;
                previousInside = currentInside;
            }

            return result;
        }

        private static float DistanceToOutline(List<Vector2> outline, Vector2 point)
        {
            var best = float.PositiveInfinity;
            for (var i = 0; i < outline.Count; i++)
                best = Mathf.Min(best, PointSegmentDistance(point, outline[i],
                    outline[(i + 1) % outline.Count]));
            return best;
        }

        private static Vector2 ClosestPointOnSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-9f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return a + delta * t;
        }

        private static float PointSegmentDistance(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-9f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }
    }
}
