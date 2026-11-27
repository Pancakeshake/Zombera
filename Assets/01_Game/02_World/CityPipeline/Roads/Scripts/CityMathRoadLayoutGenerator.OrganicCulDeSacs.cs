using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Adds residential turnarounds on unused street ends in the open land around a city.
    public static partial class CityMathRoadLayoutGenerator
    {
        private static void AddOrganicCulDeSacs(
            OrganicStreetLayout streets, CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, float width)
        {
            var reach = ResolveOrganicReach(layout, resolved);
            if (Mathf.Min(reach.x, reach.y) < 65f)
                return;

            var candidates = CollectCulDeSacCandidates(streets, ResolveOrganicApproachAnchors(layout, resolved));
            var rng = CreateDerivedRng(resolved.Seed, 877);
            var target = Mathf.Min(3, 1 + streets.Blocks.Count / 10);
            for (var i = 0; i < 24 && candidates.Count > 0 && target > 0; i++)
            {
                var index = rng.Next(candidates.Count);
                var (start, inward) = candidates[index];
                candidates[index] = candidates[^1];
                candidates.RemoveAt(candidates.Count - 1);
                if (TryAddOrganicCulDeSac(streets, start, inward, width, layout.centerXZ, reach, rng))
                    target--;
            }
        }

        private static HashSet<Vector2> ResolveOrganicApproachAnchors(
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved)
        {
            var anchors = new HashSet<Vector2>();
            foreach (var direction in new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left })
                if (TryResolveOrganicHighwayAnchor(layout, resolved, layout.centerXZ + direction, out var anchor, out _))
                    anchors.Add(anchor);
            return anchors;
        }

        private static List<(Vector2 Start, Vector2 Inward)> CollectCulDeSacCandidates(
            OrganicStreetLayout streets, HashSet<Vector2> anchors)
        {
            var ends = new Dictionary<Vector2, int>();
            foreach (var (start, end) in streets.Streets)
            {
                CountEnd(start);
                CountEnd(end);
            }
            foreach (var road in streets.DetailStreets)
            {
                CountEnd(road.pointsXZ[0]);
                CountEnd(road.pointsXZ[^1]);
            }

            var candidates = new List<(Vector2 Start, Vector2 Inward)>();
            foreach (var (start, end) in streets.Streets)
            {
                if (ends[start] == 1 && !anchors.Contains(start))
                    candidates.Add((start, end));
                if (ends[end] == 1 && !anchors.Contains(end))
                    candidates.Add((end, start));
            }
            return candidates;

            void CountEnd(Vector2 point)
            {
                ends.TryGetValue(point, out var count);
                ends[point] = count + 1;
            }
        }

        private static bool TryAddOrganicCulDeSac(
            OrganicStreetLayout streets, Vector2 start, Vector2 inward,
            float width, Vector2 center, Vector2 reach, System.Random rng)
        {
            var direction = (start - inward).normalized;
            var radius = Mathf.Max(7.5f, width * 0.85f);
            var length = Mathf.Max(24f, radius * 2.5f) + (float)rng.NextDouble() * 20f;
            var end = start + direction * length;
            var offset = end - center;
            if (Mathf.Abs(offset.x) + radius > reach.x || Mathf.Abs(offset.y) + radius > reach.y)
                return false;

            if (!OrganicSegmentClearOfDevelopment(streets, start, end, width + 2f, allowedStart: start) ||
                !OrganicSegmentClearOfDevelopment(streets, end, end, radius + width * 0.5f + 2f))
                return false;

            streets.DetailStreets.Add(new RoadPolyline
            {
                roadClass = RoadClass.Local,
                widthMeters = width,
                turnaroundRadiusMeters = radius,
                pointsXZ = new List<Vector2> { start, end }
            });
            return true;
        }

        private static bool OrganicSegmentClearOfDevelopment(
            OrganicStreetLayout streets, Vector2 start, Vector2 end, float clearance,
            Vector2? allowedStart = null, Vector2? allowedEnd = null)
        {
            TrimOrganicClearanceAtJunction(ref start, ref end, clearance, allowedStart, allowedEnd);

            foreach (var (roadStart, roadEnd) in streets.Streets)
                if (OrganicSegmentsTooClose(start, end, roadStart, roadEnd, clearance))
                    return false;

            foreach (var road in streets.DetailStreets)
                if (!OrganicSegmentClearOfRoad(road, start, end, clearance))
                    return false;

            return OrganicSegmentClearOfBlocks(streets.Blocks, start, end, clearance);
        }

        private static void TrimOrganicClearanceAtJunction(
            ref Vector2 start, ref Vector2 end, float clearance, Vector2? allowedStart, Vector2? allowedEnd)
        {
            // The actual road can meet the edge at a node. Check its clearance past the junction mouth.
            var trimStart = allowedStart.HasValue && start.Equals(allowedStart.Value);
            var trimEnd = allowedEnd.HasValue && end.Equals(allowedEnd.Value);
            var segment = end - start;
            var length = segment.magnitude;
            var trim = clearance * 1.5f;
            if (length <= trim * (trimStart && trimEnd ? 2f : 1f) + 0.01f)
                return;

            if (trimStart)
                start += segment / length * trim;
            if (trimEnd)
                end -= segment / length * trim;
        }

        private static bool OrganicSegmentClearOfRoad(RoadPolyline road, Vector2 start, Vector2 end, float clearance)
        {
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                if (OrganicSegmentsTooClose(start, end, road.pointsXZ[i - 1], road.pointsXZ[i], clearance))
                    return false;
            }

            if (road.turnaroundRadiusMeters <= 0f)
                return true;

            var distance = CityPerimeterBandGeometry.DistancePointToSegment(road.pointsXZ[^1], start, end);
            return distance >= road.turnaroundRadiusMeters + clearance * 0.5f;
        }

        private static bool OrganicSegmentClearOfBlocks(
            List<OrganicStreetBlock> blocks, Vector2 start, Vector2 end, float clearance)
        {
            foreach (var block in blocks)
                if (!OrganicSegmentClearsOutline(block.Outline, start, end, clearance))
                    return false;
            return true;
        }

        private static bool OrganicSegmentClearsOutline(
            List<Vector2> outline, Vector2 start, Vector2 end, float clearance)
        {
            if (CityNamedAreaPolygonUtility.ContainsPoint(outline, start) ||
                CityNamedAreaPolygonUtility.ContainsPoint(outline, end))
                return false;

            for (var i = 0; i < outline.Count; i++)
                if (OrganicSegmentsTooClose(start, end, outline[i], outline[(i + 1) % outline.Count], clearance))
                    return false;
            return true;
        }

        private static bool OrganicSegmentsTooClose(Vector2 start, Vector2 end, Vector2 a, Vector2 b, float clearance)
        {
            if (OrganicSegmentBoundsAreSeparated(start, end, a, b, clearance))
                return false;
            return OrganicSegmentsCross(start, end, a, b) ||
                   CityPerimeterBandGeometry.DistancePointToSegment(start, a, b) < clearance ||
                   CityPerimeterBandGeometry.DistancePointToSegment(end, a, b) < clearance ||
                   CityPerimeterBandGeometry.DistancePointToSegment(a, start, end) < clearance ||
                   CityPerimeterBandGeometry.DistancePointToSegment(b, start, end) < clearance;
        }

        /// <summary>
        ///     Conservative broad phase: true only when the two segments' axis-aligned boxes are farther
        ///     apart than <paramref name="clearance"/> plus a double-precision safety margin, so no point
        ///     distance or crossing test below can succeed. Widening only by a margin keeps the exact
        ///     float result of the full test for every segment the narrow phase still evaluates.
        /// </summary>
        private static bool OrganicSegmentBoundsAreSeparated(
            Vector2 start, Vector2 end, Vector2 a, Vector2 b, float clearance)
        {
            if (clearance <= 0f)
                return false;
            const double safety = 1e-4;
            var limit = (double)clearance + safety;
            var startMinX = System.Math.Min(start.x, end.x);
            var startMaxX = System.Math.Max(start.x, end.x);
            var startMinY = System.Math.Min(start.y, end.y);
            var startMaxY = System.Math.Max(start.y, end.y);
            var otherMinX = System.Math.Min(a.x, b.x);
            var otherMaxX = System.Math.Max(a.x, b.x);
            var otherMinY = System.Math.Min(a.y, b.y);
            var otherMaxY = System.Math.Max(a.y, b.y);
            return startMaxX + limit < otherMinX ||
                   otherMaxX + limit < startMinX ||
                   startMaxY + limit < otherMinY ||
                   otherMaxY + limit < startMinY;
        }

        private static bool OrganicSegmentsCross(Vector2 start, Vector2 end, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var segment = end - start;
            return (OrganicCross(segment, a - start) < 0f) != (OrganicCross(segment, b - start) < 0f) &&
                   (OrganicCross(ab, start - a) < 0f) != (OrganicCross(ab, end - a) < 0f);
        }

        private static float OrganicCross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
