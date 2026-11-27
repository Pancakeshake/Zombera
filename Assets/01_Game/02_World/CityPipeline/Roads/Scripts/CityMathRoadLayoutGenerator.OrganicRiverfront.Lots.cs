using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Leaves dry convex blocks and points the replacement parcels inland from their street.
    public static partial class CityMathRoadLayoutGenerator
    {
        private static void ShapeOrganicRiverLots(
            OrganicStreetLayout streets, List<OrganicRiverSegment> rivers, List<List<Vector2>> banks,
            Rect bounds, float width, float setback)
        {
            var blocks = new List<OrganicStreetBlock>(streets.Blocks.Count);
            foreach (var block in streets.Blocks)
                TrimOrganicRiverBlock(blocks, block, rivers, banks, width, setback);

            streets.Blocks.Clear();
            streets.Blocks.AddRange(blocks);
            var index = 0;
            foreach (var road in banks)
                AddOrganicBankFrontage(streets, bounds, road, rivers, width, setback, ref index);
        }

        private static void TrimOrganicRiverBlock(
            List<OrganicStreetBlock> result, OrganicStreetBlock block, List<OrganicRiverSegment> rivers,
            List<List<Vector2>> banks, float width, float setback)
        {
            var bankClearance = Mathf.Max(RiverfrontLotDepth, ResidentialParcelDepth) + setback + 0.5f;
            var crossesBank = OrganicOutlineTouchesBankRoad(block.Outline, banks, bankClearance);
            if (!crossesBank && !OrganicOutlineTouchesWater(block.Outline, rivers, RiverParcelSetback))
            {
                result.Add(block);
                return;
            }

            var reserve = crossesBank
                ? Mathf.Max(RiverfrontStreetOffset, RiverParcelSetback + width) + bankClearance
                : RiverParcelSetback;
            AddDryOrganicRiverBlock(result, block, rivers, reserve, 1f);
            AddDryOrganicRiverBlock(result, block, rivers, reserve, -1f);
        }

        private static bool OrganicOutlineTouchesBankRoad(
            List<Vector2> outline, List<List<Vector2>> banks, float clearance)
        {
            foreach (var bank in banks)
                if (OrganicBankEntersBlock(bank, outline, clearance))
                    return true;
            return false;
        }

        private static bool OrganicBankEntersBlock(List<Vector2> bank, List<Vector2> outline, float clearance)
        {
            for (var i = 1; i < bank.Count; i++)
                if (!OrganicSegmentClearsOutline(outline, bank[i - 1], bank[i], clearance))
                    return true;
            return false;
        }

        private static bool OrganicOutlineTouchesWater(
            List<Vector2> outline, List<OrganicRiverSegment> rivers, float clearance)
        {
            for (var i = 0; i < outline.Count; i++)
                if (OrganicSegmentTouchesRiver(outline[i], outline[(i + 1) % outline.Count], rivers, clearance))
                    return true;
            foreach (var river in rivers)
                if (CityNamedAreaPolygonUtility.ContainsPoint(outline, river.Start))
                    return true;
            return false;
        }

        private static void AddDryOrganicRiverBlock(
            List<OrganicStreetBlock> blocks, OrganicStreetBlock block,
            List<OrganicRiverSegment> rivers, float reserve, float side)
        {
            var bounds = CityNamedAreaPolygonUtility.ComputeBounds(block.Outline);
            var outline = new List<Vector2>(block.Outline);
            foreach (var segment in rivers)
            {
                if (!OrganicRiverSegmentOverlaps(segment, bounds, reserve) ||
                    !OrganicRiverOverlapsProjection(segment, outline, reserve))
                    continue;
                var direction = (segment.End - segment.Start).normalized;
                if (direction.sqrMagnitude < 0.1f)
                    continue;
                var normal = new Vector2(-direction.y, direction.x) * side;
                outline = ClipOrganicRiverPolygon(outline, normal, Vector2.Dot(normal, segment.Start) + segment.Width + reserve);
                if (outline.Count < 3)
                    return;
            }
            if (outline.Count < 3 || CityNamedAreaPolygonUtility.ComputePolygonArea(outline) < 200f ||
                OrganicOutlineTouchesWater(outline, rivers, RiverParcelSetback - 0.1f))
                return;
            var clipped = BuildClippedOrganicRiverBlock(block, outline);
            if (clipped != null)
                blocks.Add(clipped);
        }

        private static bool OrganicRiverOverlapsProjection(
            OrganicRiverSegment segment, List<Vector2> outline, float margin)
        {
            var axis = segment.End - segment.Start;
            var length = axis.magnitude;
            if (length < 0.1f)
                return false;
            axis /= length;
            var minimum = float.PositiveInfinity;
            var maximum = float.NegativeInfinity;
            foreach (var point in outline)
            {
                var t = Vector2.Dot(point - segment.Start, axis);
                minimum = Mathf.Min(minimum, t);
                maximum = Mathf.Max(maximum, t);
            }
            return minimum <= length + margin && maximum >= -margin;
        }

        private static List<Vector2> ClipOrganicRiverPolygon(List<Vector2> input, Vector2 normal, float threshold)
        {
            var result = new List<Vector2>(input.Count + 1);
            var previous = input[^1];
            var priorDistance = Vector2.Dot(normal, previous) - threshold;
            foreach (var point in input)
            {
                var distance = Vector2.Dot(normal, point) - threshold;
                if ((priorDistance < 0f) != (distance < 0f))
                    AppendDistinctPointXZ(result, Vector2.Lerp(previous, point, priorDistance / (priorDistance - distance)));
                if (distance >= 0f)
                    AppendDistinctPointXZ(result, point);
                previous = point;
                priorDistance = distance;
            }
            if (result.Count > 1 && (result[0] - result[^1]).sqrMagnitude < 0.001f)
                result.RemoveAt(result.Count - 1);
            return result;
        }

        private static OrganicStreetBlock BuildClippedOrganicRiverBlock(OrganicStreetBlock source, List<Vector2> outline)
        {
            var target = new OrganicStreetBlock(source.GridX, source.GridZ, outline)
            {
                IsResidentialFrontage = source.IsResidentialFrontage
            };
            var frontage = false;
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                if (OrganicRiverEdgeMatches(a, b, source.ExteriorEdges))
                    target.ExteriorEdges.Add((a, b));
                if (!OrganicRiverEdgeMatches(a, b, source.Outline) || OrganicRiverEdgeMatches(a, b, source.OpenEdges))
                    target.OpenEdges.Add((a, b));
                else if ((b - a).sqrMagnitude >= 8f * 8f)
                    frontage = true;
            }
            return frontage ? target : null;
        }

        private static bool OrganicRiverEdgeMatches(Vector2 a, Vector2 b, List<Vector2> polygon)
        {
            for (var i = 0; i < polygon.Count; i++)
                if (OrganicRiverEdgeMatches(a, b, polygon[i], polygon[(i + 1) % polygon.Count]))
                    return true;
            return false;
        }

        private static bool OrganicRiverEdgeMatches(Vector2 a, Vector2 b, List<(Vector2 Start, Vector2 End)> edges)
        {
            foreach (var (start, end) in edges)
                if (OrganicRiverEdgeMatches(a, b, start, end))
                    return true;
            return false;
        }

        private static bool OrganicRiverEdgeMatches(Vector2 a, Vector2 b, Vector2 start, Vector2 end) =>
            CityPerimeterBandGeometry.DistancePointToSegment(a, start, end) < 0.1f &&
            CityPerimeterBandGeometry.DistancePointToSegment(b, start, end) < 0.1f;

        private static void AddOrganicBankFrontage(
            OrganicStreetLayout streets, Rect bounds, List<Vector2> road,
            List<OrganicRiverSegment> rivers, float width, float setback, ref int index)
        {
            var knots = CollectOrganicFrontageKnots(streets, road);
            for (var i = 1; i < knots.Count; i++)
            {
                var span = SliceOrganicRiverPath(road, knots[i - 1], knots[i]);
                for (var j = 1; j < span.Count; j++)
                    AddOrganicBankFrontageSpan(streets, bounds, span[j - 1], span[j], rivers, width, setback, ref index);
            }
        }

        private static List<OrganicRiverKnot> CollectOrganicFrontageKnots(OrganicStreetLayout streets, List<Vector2> road)
        {
            var knots = OrganicRiverEndKnots(road);
            foreach (var (start, end) in streets.Streets)
                AddOrganicRiverIntersections(road, new List<Vector2> { start, end }, knots);
            foreach (var detail in streets.DetailStreets)
                AddOrganicRiverIntersections(road, detail.pointsXZ, knots);
            SortOrganicRiverKnots(knots);
            return knots;
        }

        private static void AddOrganicBankFrontageSpan(
            OrganicStreetLayout streets, Rect bounds, Vector2 a, Vector2 b,
            List<OrganicRiverSegment> rivers, float width, float setback, ref int index)
        {
            var vector = b - a;
            var length = vector.magnitude;
            var margin = Mathf.Max(6f, width);
            if (length - 2f * margin < 20f)
                return;

            var direction = vector / length;
            var normal = new Vector2(-direction.y, direction.x);
            var middle = (a + b) * 0.5f;
            FindClosestOrganicRiver(middle, rivers, out var center);
            if (Vector2.Dot(normal, middle - center) < 0f)
                (a, b, direction, normal) = (b, a, -direction, -normal);

            var start = a + direction * margin;
            var end = b - direction * margin;
            var count = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(start, end) / 28f));
            for (var i = 0; i < count; i++)
                TryAddStreetSideParcel(streets, bounds, Vector2.Lerp(start, end, i / (float)count),
                    Vector2.Lerp(start, end, (i + 1f) / count), normal, normal,
                    width, setback, OrganicRiverfrontRow, ref index, minimumDepth: RiverfrontLotDepth);
        }
    }
}
