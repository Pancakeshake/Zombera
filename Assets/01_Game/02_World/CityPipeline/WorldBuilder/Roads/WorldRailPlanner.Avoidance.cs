using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Round-7 rail avoidance and dry-span audit: reroute around tall fills, keep bridges only over water.
    public static partial class WorldRailPlanner
    {
        private static int _dryBridgeCount;
        private static float _dryBridgeLengthMeters;
        private static int _dryBridgeDropped;

        private sealed class RailAvoidance
        {
            private readonly bool[] _blocked;

            public RailAvoidance(int width, int height) => _blocked = new bool[width * height];

            public bool IsBlocked(int index) => _blocked[index];

            public void Block(int index) => _blocked[index] = true;
        }

        private static WorldRailLink RetryAroundTallFill(RailRouteSearch search, in RailAlignment route,
            WorldRailLink link, List<WorldRailLink> existing)
        {
            var avoid = BuildFillAvoidance(search, link);
            var retry = TryRouteGrid(in route, search.DryGrid, allowBridges: false, avoid: avoid) ??
                        TryRouteGrid(in route, search.BridgeGrid, allowBridges: true, avoid: avoid);
            var safe = retry != null && IsSafeLink(existing, retry) &&
                       WorstLandFill(search, retry) < WorstLandFill(search, link);
            return safe ? retry : null;
        }

        private static RailAvoidance BuildFillAvoidance(RailRouteSearch search, WorldRailLink link)
        {
            const float reachMeters = 1000f;
            const float stationClearMeters = 300f;
            var grid = search.DryGrid;
            var avoid = new RailAvoidance(grid.Width, grid.Height);
            var origin = search.Landforms.OriginXZ;
            var cell = grid.CellSizeMeters;
            var points = link.Centerline;
            var start = new Vector2(points[0].x, points[0].z);
            var end = new Vector2(points[^1].x, points[^1].z);
            var minX = float.PositiveInfinity;
            var minZ = float.PositiveInfinity;
            var maxX = float.NegativeInfinity;
            var maxZ = float.NegativeInfinity;
            foreach (var point in points)
            {
                minX = Mathf.Min(minX, point.x);
                minZ = Mathf.Min(minZ, point.z);
                maxX = Mathf.Max(maxX, point.x);
                maxZ = Mathf.Max(maxZ, point.z);
            }
            var firstX = Mathf.Max(0, Mathf.FloorToInt((minX - reachMeters - origin.x) / cell));
            var lastX = Mathf.Min(grid.Width - 1, Mathf.FloorToInt((maxX + reachMeters - origin.x) / cell));
            var firstZ = Mathf.Max(0, Mathf.FloorToInt((minZ - reachMeters - origin.y) / cell));
            var lastZ = Mathf.Min(grid.Height - 1, Mathf.FloorToInt((maxZ + reachMeters - origin.y) / cell));
            var reachSq = reachMeters * reachMeters;
            var clearSq = stationClearMeters * stationClearMeters;
            for (var z = firstZ; z <= lastZ; z++)
            for (var x = firstX; x <= lastX; x++)
            {
                var center = new Vector2(origin.x + (x + 0.5f) * cell, origin.y + (z + 0.5f) * cell);
                if (IsWaterAt(search.Hydrology, center.x, center.y) ||
                    (center - start).sqrMagnitude <= clearSq || (center - end).sqrMagnitude <= clearSq)
                    continue;
                var nearestSq = float.PositiveInfinity;
                var deck = 0f;
                foreach (var point in points)
                {
                    var dx = point.x - center.x;
                    var dz = point.z - center.y;
                    var distanceSq = dx * dx + dz * dz;
                    if (distanceSq >= nearestSq)
                        continue;
                    nearestSq = distanceSq;
                    deck = point.y;
                }
                if (nearestSq > reachSq)
                    continue;
                var ground = LandformFieldSampling.SampleBilinear(search.Landforms, center.x, center.y);
                if (deck - ground > RailMaximumViaduct)
                    avoid.Block(z * grid.Width + x);
            }
            return avoid;
        }

        private static WorldRailPlan FilterPlanDryBridges(WorldRailPlan plan, HydrologyPlan hydrology,
            LandformField field)
        {
            ResetDryBridgeMetrics();
            var links = new List<WorldRailLink>(plan.Links.Count);
            foreach (var link in plan.Links)
            {
                var kept = new List<WorldRailBridge>(link.Bridges.Count);
                foreach (var bridge in link.Bridges)
                {
                    if (SpanOverWater(hydrology, field, bridge))
                    {
                        kept.Add(bridge);
                        continue;
                    }
                    _dryBridgeCount++;
                    _dryBridgeLengthMeters += Vector2.Distance(bridge.StartXZ, bridge.EndXZ);
                    _dryBridgeDropped++;
                }
                links.Add(new WorldRailLink(link.FromSiteId, link.ToSiteId, link.Centerline, kept,
                    link.RoadOverpasses, link.Tunnels, link.Viaducts));
            }
            return new WorldRailPlan(new List<WorldRailStation>(plan.Stations), links, plan.Omissions,
                plan.IsInterchangePlan);
        }

        private static bool SpanOverWater(HydrologyPlan hydrology, LandformField field, WorldRailBridge bridge)
        {
            var length = Vector2.Distance(bridge.StartXZ, bridge.EndXZ);
            // Two metres, not eight: a one-cell pothole between the samples of a short span is water the
            // gate sees, and an eight-metre step can drop that span as dry.
            var steps = Mathf.Max(1, Mathf.CeilToInt(length / 2f));
            // The viewer reads terrain below sea as water; a drained coastal basin needs the same
            // span or its bridge record is dropped and the rail draws across open water.
            var sea = SeaLevelOf(hydrology);
            for (var i = 0; i <= steps; i++)
            {
                var point = Vector2.Lerp(bridge.StartXZ, bridge.EndXZ, i / (float)steps);
                if (TrySampleRailWater(hydrology, point, out var water, out _) &&
                    (water.Class != WorldWaterClass.None || water.DepthMeters > 0f))
                    return true;
                if (field != null && LandformFieldSampling.SampleBilinear(field, point.x, point.y) <= sea)
                    return true;
            }
            return false;
        }

        private static void ResetDryBridgeMetrics()
        {
            _dryBridgeCount = 0;
            _dryBridgeLengthMeters = 0f;
            _dryBridgeDropped = 0;
        }
    }
}
