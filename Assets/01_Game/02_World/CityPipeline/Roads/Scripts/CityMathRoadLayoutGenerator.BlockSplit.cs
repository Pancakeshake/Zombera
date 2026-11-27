using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Splits an organic block that grew past the design's block span with a new local street, so
    // lots sit on a street instead of filling one huge polygon from a single frontage.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float MaxOrganicBlockSpanMeters = 120f;
        private const float MinSplitBlockAreaMeters = 300f;

        private static void SplitLargeOrganicBlocks(OrganicStreetLayout streets, float width)
        {
            if (streets == null || streets.Blocks.Count == 0)
                return;
            var result = new List<OrganicStreetBlock>(streets.Blocks.Count + 8);
            foreach (var block in streets.Blocks)
            {
                if (block.IsHarborFrontage || !SplittableOrganicBlock(block))
                {
                    result.Add(block);
                    continue;
                }
                SplitOrganicBlock(streets, block, width, result);
            }
            streets.Blocks.Clear();
            streets.Blocks.AddRange(result);
        }

        /// <summary>Splits overlong organic faces for the block generator; street joins stay production-only.</summary>
        internal static void SplitOrganicBlocksForBuild(OrganicStreetLayout streets, RoadNetworkSettings settings) =>
            SplitLargeOrganicBlocks(streets, ResolveUnifiedCityRoadWidthMeters(settings));

        private static bool SplittableOrganicBlock(OrganicStreetBlock block)
        {
            var bounds = CityNamedAreaPolygonUtility.ComputeBounds(block.Outline);
            return Mathf.Max(bounds.width, bounds.height) > MaxOrganicBlockSpanMeters;
        }

        private static void SplitOrganicBlock(OrganicStreetLayout streets, OrganicStreetBlock block,
            float width, List<OrganicStreetBlock> result)
        {
            var bounds = CityNamedAreaPolygonUtility.ComputeBounds(block.Outline);
            var alongX = bounds.width >= bounds.height;
            var span = alongX ? bounds.width : bounds.height;
            var pieces = Mathf.Max(2, Mathf.CeilToInt(span / MaxOrganicBlockSpanMeters));
            var polygons = new List<List<Vector2>> { new List<Vector2>(block.Outline) };
            for (var piece = 1; piece < pieces; piece++)
            {
                var cut = (alongX ? bounds.xMin : bounds.yMin) + span * piece / pieces;
                AddOrganicSplitStreet(streets, bounds, alongX, cut, width);
                var next = new List<List<Vector2>>(polygons.Count + 1);
                foreach (var polygon in polygons)
                {
                    var high = ClipOrganicRiverPolygon(polygon, alongX ? Vector2.right : Vector2.up, cut);
                    var low = ClipOrganicRiverPolygon(polygon, alongX ? Vector2.left : Vector2.down, -cut);
                    if (high.Count >= 3 && CityNamedAreaPolygonUtility.ComputePolygonArea(high) >= MinSplitBlockAreaMeters)
                        next.Add(high);
                    if (low.Count >= 3 && CityNamedAreaPolygonUtility.ComputePolygonArea(low) >= MinSplitBlockAreaMeters)
                        next.Add(low);
                }
                polygons = next;
            }

            if (polygons.Count <= 1)
            {
                result.Add(block);
                return;
            }
            foreach (var polygon in polygons)
            {
                var split = CloneSplitOrganicBlock(block, polygon, bounds, alongX, pieces);
                if (split != null)
                    result.Add(split);
            }
        }

        private static void AddOrganicSplitStreet(OrganicStreetLayout streets, Rect bounds,
            bool alongX, float cut, float width)
        {
            // The block outline is inset from the street centreline; overshoot meets both boundary streets.
            var overshoot = Mathf.Max(6f, width);
            var start = alongX
                ? new Vector2(cut, bounds.yMin - overshoot)
                : new Vector2(bounds.xMin - overshoot, cut);
            var end = alongX
                ? new Vector2(cut, bounds.yMax + overshoot)
                : new Vector2(bounds.xMax + overshoot, cut);
            streets.Streets.Add((start, end));
        }

        private static OrganicStreetBlock CloneSplitOrganicBlock(OrganicStreetBlock source, List<Vector2> outline,
            Rect bounds, bool alongX, int pieces)
        {
            var span = alongX ? bounds.width : bounds.height;
            var target = new OrganicStreetBlock(source.GridX, source.GridZ, outline)
            {
                IsResidentialFrontage = source.IsResidentialFrontage,
                IsHarborFrontage = source.IsHarborFrontage
            };
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                if (IsEdgeOnOrganicEdges(a, b, source.ExteriorEdges))
                    target.ExteriorEdges.Add((a, b));
                if (IsEdgeOnOrganicEdges(a, b, source.OpenEdges) || OnOrganicCutLine(a, b, bounds, alongX, span, pieces))
                    target.OpenEdges.Add((a, b));
            }
            return target;
        }

        private static bool IsEdgeOnOrganicEdges(Vector2 a, Vector2 b,
            List<(Vector2 Start, Vector2 End)> edges)
        {
            for (var i = 0; i < edges.Count; i++)
                if (PointSegmentDistance(a, edges[i].Start, edges[i].End) < 0.5f &&
                    PointSegmentDistance(b, edges[i].Start, edges[i].End) < 0.5f)
                    return true;
            return false;
        }

        private static bool OnOrganicCutLine(Vector2 a, Vector2 b, Rect bounds, bool alongX, float span, int pieces)
        {
            for (var piece = 1; piece < pieces; piece++)
            {
                var cut = (alongX ? bounds.xMin : bounds.yMin) + span * piece / pieces;
                var axisA = alongX ? a.x : a.y;
                var axisB = alongX ? b.x : b.y;
                if (Mathf.Abs(axisA - cut) < 0.5f && Mathf.Abs(axisB - cut) < 0.5f)
                    return true;
            }
            return false;
        }
    }
}
