using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // The one-way driveway enters heading toward the road end and exits heading back.
    public static partial class WorldRegionalSitePlanner
    {
        private const float BusEntryStation = -24f;
        private const float BusExitStation = -8f;
        private const float BusWalkStation = -20f;
        private const float BusBerthDepth = 14f;

        private static void BusBayPaths(Vector2 frontage, Vector2 axis, Vector2 side, float width,
            out Vector2[] entry, out Vector2[] exit, out Vector2 platform, out Vector2 shelter)
        {
            var radius = RegionalBusVehicleLayout.BayTurnRadiusMeters;
            var berthDepth = Mathf.Max(BusBerthDepth, width * 0.5f + 6f);
            var top = berthDepth + 6f;
            var berthStation = BusEntryStation + radius;
            Vector2 Point(float x, float z) => frontage + axis * x + side * z;

            var inbound = new List<Vector2> { Point(BusEntryStation, 0f) };
            AddBayArc(inbound, Point(BusEntryStation, radius), axis, side, -90f, 0f, radius);
            inbound.Add(Point(berthStation, berthDepth - 3f));
            inbound.Add(Point(berthStation, berthDepth));
            entry = inbound.ToArray();

            var outbound = new List<Vector2> { entry[^1], Point(berthStation, top) };
            AddBayArc(outbound, Point(berthStation + radius, top), axis, side, 180f, 0f, radius);
            outbound.Add(Point(berthStation + radius * 2f, radius));
            AddBayArc(outbound, Point(BusExitStation, radius), axis, side, 0f, -90f, radius);
            exit = outbound.ToArray();

            var walkwayStation = berthStation - RegionalBusVehicleLayout.PlatformFromBerthMeters;
            var passengerDepth = berthDepth + RegionalBusVehicleLayout.DoorForwardMeters;
            platform = Point(walkwayStation, passengerDepth);
            shelter = Point(berthStation - 5.7f, passengerDepth);
        }

        private static void AddBayArc(List<Vector2> points, Vector2 center, Vector2 axis, Vector2 side,
            float start, float end, float radius)
        {
            var segments = Mathf.CeilToInt(Mathf.Abs(end - start) / 7.5f);
            for (var i = 1; i <= segments; i++)
            {
                var angle = Mathf.Lerp(start, end, (float)i / segments) * Mathf.Deg2Rad;
                points.Add(center + (axis * Mathf.Cos(angle) + side * Mathf.Sin(angle)) * radius);
            }
        }

        private static bool BusLaneFits(in RegionalSiteContext context, RoadPolyline road,
            IReadOnlyList<RoadPolyline> cityRoads, List<RegionalSite> sites, IReadOnlyList<Vector2> path,
            BusSiteIndex siteIndex = null, Rect[] streetBounds = null)
        {
            const float clearance = RegionalBusVehicleLayout.BayWidthMeters * 0.5f + 0.4f;
            for (var i = 1; i < path.Count; i++)
            {
                if (!CampSegmentIsWalkable(in context, path[i - 1], path[i], 0.18f, clearance) ||
                    !ClearsForeignShoreRoutes(in context, road, path[i], clearance) ||
                    !ClearsUrbanBusRoads(path[i], road, cityRoads, clearance, streetBounds) ||
                    !ClearsBusFacilities(path[i], sites, clearance, siteIndex))
                    return false;
            }
            return true;
        }

        private static bool ClearsUrbanBusRoads(Vector2 point, RoadPolyline road,
            IReadOnlyList<RoadPolyline> streets, float clearance, Rect[] streetBounds = null)
        {
            if (streets == null)
                return true;
            for (var i = 0; i < streets.Count; i++)
            {
                var street = streets[i];
                if (street == null || street.id == road.id)
                    continue;
                if (streetBounds != null && i < streetBounds.Length &&
                    !BoundsNear(point, streetBounds[i], street.widthMeters * 0.5f + clearance))
                    continue;
                if (!ClearsRegionalLine(point, street.pointsXZ, street.widthMeters * 0.5f + clearance))
                    return false;
            }
            return true;
        }
    }
}
