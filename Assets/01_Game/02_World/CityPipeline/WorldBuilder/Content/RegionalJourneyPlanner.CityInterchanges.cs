using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Extends a city's bus network to a served regional bay on a native paved road.
    public sealed partial class RegionalJourneyPlanner
    {
        private void AddCityInterchangeServices(List<RegionalBusService> services)
        {
            var local = new SortedSet<ulong>();
            foreach (var service in services)
            {
                if (!service.IsUrban)
                    continue;
                local.Add(service.FromStopId);
                local.Add(service.ToStopId);
            }
            var candidates = new List<ulong>(_busSites.Keys);
            candidates.Sort();
            foreach (var id in candidates)
            {
                var stop = _busSites[id];
                if (!TryGetUrbanBusTransferGroup(stop, out var group))
                    continue;
                var connection = FindCityInterchangeService(stop, group, local);
                if (connection != null)
                    services.Add(connection);
            }
        }

        private RegionalBusService FindCityInterchangeService(RegionalSite stop, int group, SortedSet<ulong> local)
        {
            RegionalBusService best = null;
            var length = 6500f;
            foreach (var id in local)
            {
                var target = _busSites[id];
                if (UrbanBusStreetPlan.RoadGroup(target.Access[0].RoadId) != group)
                    continue;
                var found = TryCityInterchangeService(stop, target, group, ref length);
                if (found != null)
                    best = found;
            }
            return best;
        }

        private RegionalBusService TryCityInterchangeService(RegionalSite region, RegionalSite city, int group, ref float maximum)
        {
            var exit = _busBays[region.Id];
            var entrance = _busBays[city.Id];
            var outbound = FollowPavedRoads(exit.Exit, null, entrance.Entry,
                BusMergeDirection(region, "BusBayOut"), BusMergeDirection(city, "BusBayIn"));
            var inbound = FollowPavedRoads(entrance.Exit, null, exit.Entry,
                BusMergeDirection(city, "BusBayOut"), BusMergeDirection(region, "BusBayIn"));
            var longest = Mathf.Max(outbound.Length[entrance.Entry], inbound.Length[exit.Entry]);
            if (longest >= maximum || longest < 180f)
                return null;
            var roads = new List<int>();
            var going = BuildBusTrunk(outbound.Previous, entrance.Entry, roads, out var outboundRoads);
            var returning = BuildBusTrunk(inbound.Previous, exit.Entry, roads, out var inboundRoads);
            if (going.Count < 2 || returning.Count < 2 || !IsCityInterchangeTrunk(outboundRoads, group) ||
                !IsCityInterchangeTrunk(inboundRoads, group))
                return null;
            var service = RegionalBusService.TryCreate(region, city, going, returning, roads, outboundRoads,
                inboundRoads, longest, urban: true);
            if (service != null)
                maximum = longest;
            return service;
        }

        private static bool IsCityInterchangeTrunk(List<int> roads, int cityGroup)
        {
            var cityStreet = false;
            foreach (var roadId in roads)
            {
                var group = UrbanBusStreetPlan.RoadGroup(roadId);
                if (UrbanBusStreetPlan.IsNativeCityStreet(roadId) && group != cityGroup)
                    return false;
                cityStreet |= UrbanBusStreetPlan.IsNativeCityStreet(roadId) && group == cityGroup;
            }
            return cityStreet;
        }

        internal static bool TryGetUrbanBusTransferGroup(RegionalSite site, out int group)
        {
            const string prefix = RegionalBusVehicleLayout.UrbanTransferPrefix;
            foreach (var access in site.Access)
                if (access.Kind.StartsWith(prefix, StringComparison.Ordinal) &&
                    int.TryParse(access.Kind.Substring(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out group))
                    return true;
            group = -1;
            return false;
        }
    }
}
