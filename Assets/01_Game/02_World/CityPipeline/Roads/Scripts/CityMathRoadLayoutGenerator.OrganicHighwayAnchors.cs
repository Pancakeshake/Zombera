using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    // Highway candidates are open street ends with room for a straight continuation.
    public static partial class CityMathRoadLayoutGenerator
    {
        internal static List<(Vector2 Terminal, Vector2 Outward)> CollectOrganicHighwayAnchors(
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, RoadNetworkSettings settings,
            float highwayWidth = 0f, InlandWaterFootprintPlan water = null) =>
            CollectOrganicHighwayAnchors(layout, resolved, settings,
                BuildOrganicStreetLayout(layout, resolved, settings, water),
                highwayWidth > 0f ? highwayWidth : settings != null ? settings.ResolveWidthMeters(RoadClass.Highway) : 12f);

        /// <summary>
        ///     Last-resort anchors for a planner with no usable open street end: the city's own open street ends,
        ///     taken from the UNREPAIRED layout so they are endpoints of the network the city is emitted with.
        /// </summary>
        /// <remarks>
        ///     Separate from <see cref="CollectOrganicHighwayAnchors" /> on purpose: the city's own exit and region
        ///     highway generation calls that one, and giving it street ends it never had reshapes every town the
        ///     planner could not anchor. Only the inter-city terminal needs this fallback.
        /// </remarks>
        internal static List<(Vector2 Terminal, Vector2 Outward)> CollectOrganicHighwayFallbackAnchors(
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, RoadNetworkSettings settings,
            InlandWaterFootprintPlan water = null)
        {
            var anchors = new List<(Vector2 Terminal, Vector2 Outward)>();
            CollectStreetEndFallback(
                BuildOrganicStreetLayout(layout, resolved, settings, water, repairNetwork: false),
                layout.centerXZ, anchors);
            return anchors;
        }

        private static List<(Vector2 Terminal, Vector2 Outward)> CollectOrganicHighwayAnchors(
            CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, RoadNetworkSettings settings,
            OrganicStreetLayout streets, float highwayWidth)
        {
            var anchors = new List<(Vector2 Terminal, Vector2 Outward)>();
            if (streets == null)
                return anchors;

            var half = new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters);
            var bounds = new Rect(layout.centerXZ - half, half * 2f);
            var localWidth = ResolveUnifiedCityRoadWidthMeters(settings);
            var inset = CityMathBlockLayoutGenerator.ResolveDistrictBlockInsetMeters(settings);
            var outlines = new List<List<Vector2>>(streets.Blocks.Count);
            foreach (var block in streets.Blocks)
                outlines.Add(block.IsResidentialFrontage || block.IsHarborFrontage ? block.Outline :
                    CityNamedAreaPolygonUtility.InsetConvexClockwise(block.Outline, inset));
            foreach (var (terminal, inward) in CollectCulDeSacCandidates(streets, new HashSet<Vector2>()))
            {
                var outward = (terminal - inward).normalized;
                var radial = (terminal - layout.centerXZ).normalized;
                if (Vector2.Dot(outward, radial) < 0.25f)
                    continue;

                var length = ResolveOrganicRayExitDistance(bounds, terminal, outward);
                var end = terminal + outward * (Mathf.Max(length, 0f) + 12f);
                if (!OrganicHighwayLeadIsClear(streets, outlines, terminal, end, localWidth, highwayWidth) ||
                    !OrganicCoastSegmentIsDry(streets.Coast, terminal, end, highwayWidth * 0.5f))
                    continue;

                anchors.Add((terminal, outward));
            }

            // No open end had room for a clear continuation.
            return anchors;
        }

        /// <summary>Last-resort highway anchors: the open (degree-one) ends of the generated streets.</summary>
        private static void CollectStreetEndFallback(
            OrganicStreetLayout streets, Vector2 center, List<(Vector2 Terminal, Vector2 Outward)> anchors)
        {
            if (streets == null)
                return;
            var degrees = new Dictionary<Vector2, int>();
            foreach (var (start, end) in streets.Streets)
            {
                AddDegree(start);
                AddDegree(end);
            }
            foreach (var road in streets.DetailStreets)
            {
                if (road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                AddDegree(road.pointsXZ[0]);
                AddDegree(road.pointsXZ[^1]);
            }

            var seen = new HashSet<Vector2>();
            foreach (var (start, end) in streets.Streets)
            {
                AddEnd(start, end);
                AddEnd(end, start);
            }
            foreach (var road in streets.DetailStreets)
            {
                if (road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;
                AddEnd(road.pointsXZ[0], road.pointsXZ[1]);
                AddEnd(road.pointsXZ[^1], road.pointsXZ[^2]);
            }

            void AddDegree(Vector2 point)
            {
                degrees.TryGetValue(point, out var count);
                degrees[point] = count + 1;
            }

            void AddEnd(Vector2 terminal, Vector2 inward)
            {
                if (degrees[terminal] != 1 || !seen.Add(terminal))
                    return;
                var radial = (terminal - center).normalized;
                if (radial.sqrMagnitude < 0.5f)
                    return;
                var outward = (terminal - inward).normalized;
                // A blocked end has no room to continue along its own street; the lead still leaves town
                // radially, which is where the highway has to go.
                if (Vector2.Dot(outward, radial) < 0.25f)
                    outward = radial;
                anchors.Add((terminal, outward));
            }
        }

        internal static float ResolveOrganicRayExitDistance(Rect bounds, Vector2 origin, Vector2 outward)
        {
            var x = ResolveOrganicRayAxisDistance(bounds.xMin, bounds.xMax, origin.x, outward.x);
            var z = ResolveOrganicRayAxisDistance(bounds.yMin, bounds.yMax, origin.y, outward.y);
            return Mathf.Min(x, z);
        }

        private static float ResolveOrganicRayAxisDistance(float min, float max, float origin, float direction)
        {
            if (Mathf.Abs(direction) < 0.0001f)
                return float.PositiveInfinity;

            return ((direction > 0f ? max : min) - origin) / direction;
        }

        private static bool OrganicHighwayLeadIsClear(
            OrganicStreetLayout streets, List<List<Vector2>> outlines,
            Vector2 terminal, Vector2 end, float localWidth, float highwayWidth)
        {
            foreach (var outline in outlines)
                if (!OrganicSegmentClearsOutline(outline, terminal, end, highwayWidth * 0.5f))
                    return false;

            var roadClearance = (localWidth + highwayWidth) * 0.5f;
            foreach (var (a, b) in streets.Streets)
                if (!a.Equals(terminal) && !b.Equals(terminal) &&
                    OrganicSegmentsTooClose(terminal, end, a, b, roadClearance))
                    return false;
            foreach (var road in streets.DetailStreets)
                if (!OrganicSegmentClearOfRoad(road, terminal, end, roadClearance))
                    return false;
            return true;
        }

        internal static bool TryPickOrganicHighwayAnchor(
            IReadOnlyList<(Vector2 Terminal, Vector2 Outward)> anchors, Vector2 center, Vector2 toward,
            int rank, out Vector2 anchor, out Vector2 outward)
        {
            anchor = outward = default;
            if (rank < 0 || rank >= anchors.Count)
                return false;

            var direction = (toward - center).normalized;
            var ordered = new List<(int Index, float Score)>(anchors.Count);
            for (var i = 0; i < anchors.Count; i++)
                ordered.Add((i, OrganicHighwayAnchorScore(anchors[i], center, direction)));
            ordered.Sort((a, b) =>
            {
                var order = b.Score.CompareTo(a.Score);
                return order != 0 ? order : a.Index.CompareTo(b.Index);
            });
            (anchor, outward) = anchors[ordered[rank].Index];
            return true;
        }

        private static float OrganicHighwayAnchorScore(
            (Vector2 Terminal, Vector2 Outward) anchor, Vector2 center, Vector2 direction)
        {
            var radial = (anchor.Terminal - center).normalized;
            var alignment = 0.60f * Vector2.Dot(radial, direction) + 0.40f * Vector2.Dot(anchor.Outward, direction);
            // Prefer an edge street over a longer approach through undeveloped city land.
            return alignment + Mathf.Min(0.15f, Vector2.Distance(anchor.Terminal, center) * 0.00008f);
        }
    }
}
