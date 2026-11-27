using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Adds short, terrain-checked walking connections between separate transit road networks.
    public static partial class WorldRegionalSitePlanner
    {
        internal static IReadOnlyList<RegionalSite> ConnectBusInterchanges(IReadOnlyList<RegionalSite> sites,
            LandformField field, HydrologyPlan water, IReadOnlyList<RoadPolyline> roads, WorldRailPlan rail)
        {
            if (field == null || water == null || roads == null)
                return sites;
            var context = new RegionalSiteContext(0, field, water, null, roads, rail, null);
            List<RegionalSite> connected = null;
            for (var i = 0; i < sites.Count; i++)
            {
                var origin = sites[i];
                if (origin.Kind != RegionalSiteKind.BusStop)
                    continue;
                var path = FindUrbanInterchange(in context, sites, origin);
                if (path == null)
                    continue;
                connected ??= new List<RegionalSite>(sites);
                var access = new List<RegionalAccess>(origin.Access) { path };
                connected[i] = new RegionalSite(origin.Id, origin.Kind, origin.CenterXZ, origin.Outline,
                    origin.Parts, access.AsReadOnly());
            }
            return connected == null ? sites : connected.AsReadOnly();
        }

        private static RegionalAccess FindUrbanInterchange(in RegionalSiteContext context,
            IReadOnlyList<RegionalSite> sites, RegionalSite origin)
        {
            var from = FindBusTransferWalk(origin);
            if (from == null)
                return null;
            var sourceRoad = FindFerryAccessRoad(context.Roads, from.RoadId);
            if (sourceRoad == null)
                return null;

            var length = 180f;
            RegionalAccess best = null;
            foreach (var site in sites)
            {
                if (site.Kind != RegionalSiteKind.UrbanBusStop)
                    continue;
                var candidate = TryConnectInterchange(in context, sites, from, sourceRoad, site, length);
                if (candidate == null)
                    continue;
                best = candidate;
                length = Vector2.Distance(best.PointsXZ[0], best.PointsXZ[^1]);
            }
            return best;
        }

        private static RegionalAccess TryConnectInterchange(in RegionalSiteContext context,
            IReadOnlyList<RegionalSite> sites, RegionalAccess source, RoadPolyline sourceRoad, RegionalSite target, float maximum)
        {
            var walk = FindBusTransferWalk(target);
            if (walk == null || walk.RoadId == source.RoadId)
                return null;
            var start = source.PointsXZ[0];
            var end = walk.PointsXZ[0];
            var distance = Vector2.Distance(start, end);
            if (distance < 8f || distance >= maximum)
                return null;
            var endRoad = FindFerryAccessRoad(context.Roads, walk.RoadId);
            if (endRoad == null || !IsDry(in context, start, 2f) || !IsDry(in context, end, 2f) ||
                !FerryTrailFits(in context, sites, sourceRoad, endRoad, start, end, distance) ||
                !TransferClearsBusLanes(sites, start, end, distance))
                return null;
            return new RegionalAccess("FootConnector", walk.RoadId, new[] { start, end });
        }

        private static bool TransferClearsBusLanes(IReadOnlyList<RegionalSite> sites, Vector2 start, Vector2 end,
            float distance)
        {
            var steps = Mathf.CeilToInt(distance / 1.5f);
            for (var i = 1; i < steps; i++)
            {
                var t = (float)i / steps;
                if (Mathf.Min(t, 1f - t) * distance < 5f)
                    continue;
                var point = Vector2.Lerp(start, end, t);
                if (!ClearsTransferBays(sites, point))
                    return false;
            }
            return true;
        }

        private static bool ClearsTransferBays(IReadOnlyList<RegionalSite> sites, Vector2 point)
        {
            foreach (var site in sites)
            {
                if (!RegionalBusVehicleLayout.IsBusStop(site.Kind) || (site.CenterXZ - point).sqrMagnitude > 80f * 80f)
                    continue;
                foreach (var access in site.Access)
                    if (access.Kind is "BusBayIn" or "BusBayOut" &&
                        !ClearsRegionalLine(point, access.PointsXZ, RegionalBusVehicleLayout.BayWidthMeters * 0.5f + 1f))
                        return false;
            }
            return true;
        }

        private static RegionalAccess FindBusTransferWalk(RegionalSite site)
        {
            foreach (var access in site.Access)
                if (access.Kind == "BusStopWalk" && access.PointsXZ.Count >= 2)
                    return access;
            return null;
        }
    }
}
