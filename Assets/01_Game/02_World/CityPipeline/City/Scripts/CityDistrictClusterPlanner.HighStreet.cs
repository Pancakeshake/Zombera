using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    // P16 R23: city stores sat off the main streets (21-28% of commercial lots fronted one, housing 16%), because every store
    // after the downtown anchor went to the block furthest from the others. Now the first share of stores goes to blocks on
    // an arterial street, still spread along it; the rest keep the old spread pick, so loot stays across the city.
    // No arterial street passed: districts are as before, byte for byte.
    public static partial class CityDistrictClusterPlanner
    {
        private const float HighStreetStoreShare = 0.6f;
        private const float HighStreetTouchMeters = 15f;
        private const float HighStreetSampleMeters = 10f;

        // R23 r2: a city's central housing blocks on an arterial keep shop fronts on it (the lot builder reads the points).
        private const float ShopStripRadius = 0.35f;
        private const float ShopStripReachMeters = 30f;

        private static List<BlockNode> HighStreetBlocks(List<BlockNode> candidates, IReadOnlyList<RoadPolyline> streets)
        {
            var onMain = new List<BlockNode>();
            var samples = ArterialSamples(streets);
            if (samples.Count == 0)
                return onMain;
            foreach (var node in candidates)
                if (NearAny(node.block.boundsXZ, samples))
                    onMain.Add(node);
            return onMain;
        }

        private static void MarkShopStrips(IReadOnlyList<CityNamedArea> blocks, Vector2 cityCenter, IReadOnlyList<RoadPolyline> streets)
        {
            var samples = ArterialSamples(streets);
            if (samples.Count == 0)
                return;
            var far = 0f;
            foreach (var block in blocks)
                far = Mathf.Max(far, Vector2.Distance(block.centerXZ, cityCenter));
            foreach (var block in blocks)
            {
                if (block.districtType != CityDistrictType.Residential || Vector2.Distance(block.centerXZ, cityCenter) > ShopStripRadius * far)
                    continue;
                var near = samples.FindAll(p => Gap(block.boundsXZ, p) < ShopStripReachMeters);
                if (near.Count > 0)
                    block.highStreetPoints = near;
            }
        }

        private static List<Vector2> ArterialSamples(IReadOnlyList<RoadPolyline> streets)
        {
            var samples = new List<Vector2>();
            if (streets == null)
                return samples;
            foreach (var road in streets)
                if (road != null && road.roadClass == RoadClass.Arterial && road.pointsXZ != null)
                    SampleRoad(road.pointsXZ, samples);
            return samples;
        }

        private static float Gap(Rect bounds, Vector2 p) =>
            Vector2.Distance(p, new Vector2(Mathf.Clamp(p.x, bounds.xMin, bounds.xMax), Mathf.Clamp(p.y, bounds.yMin, bounds.yMax)));

        private static void SampleRoad(List<Vector2> points, List<Vector2> samples)
        {
            for (var i = 1; i < points.Count; i++)
            {
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(points[i - 1], points[i]) / HighStreetSampleMeters));
                for (var s = 0; s <= steps; s++)
                    samples.Add(Vector2.Lerp(points[i - 1], points[i], s / (float)steps));
            }
        }

        private static bool NearAny(Rect bounds, List<Vector2> samples)
        {
            foreach (var p in samples)
                if (Gap(bounds, p) < HighStreetTouchMeters)
                    return true;
            return false;
        }
    }
}
