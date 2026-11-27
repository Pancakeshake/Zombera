using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Tries a limited railway between operating ferry and bus connections when a conventional line is infeasible.
    public static partial class WorldRailPlanner
    {
        private const float InterchangeWalkLimit = 450f;
        private const int InterchangeSearchLimit = 48;
        private const int InterchangeStationsPerStop = 24;
        private const float InterchangeStationStep = 4f;

        private sealed class RailInterchangeSearch
        {
            public readonly RailRouteSearch Route;
            public readonly IReadOnlyList<RoadPolyline> Roads;
            public readonly IReadOnlyList<RoadPolyline> CityRoads;
            public readonly IReadOnlyList<RegionalSite> Sites;
            public int RemainingSearches = InterchangeSearchLimit;

            public RailInterchangeSearch(LandformField field, HydrologyPlan water, RoadNetworkSettings settings,
                IReadOnlyList<RoadPolyline> roads, IReadOnlyList<RegionalSite> sites, IReadOnlyList<RoadPolyline> cityRoads)
            {
                Route = CreateRouteSearch(field, water, roads, settings);
                Roads = roads;
                CityRoads = cityRoads ?? Array.Empty<RoadPolyline>();
                Sites = sites;
            }
        }

        public static WorldRailPlan PlanInterchange(WorldSitePlan sites, LandformField field, HydrologyPlan hydrology,
            IReadOnlyList<RoadPolyline> roads, RoadNetworkSettings settings, IReadOnlyList<RegionalSite> regionalSites,
            IReadOnlyList<RoadPolyline> cityRoads = null)
        {
            if (sites == null || field == null || hydrology == null || roads == null ||
                settings == null || regionalSites == null)
                return new RailNetworkSelection().ToPlan();

            var ferries = RegionalFerryPlanner.BuildServices(regionalSites);
            if (ferries.Count == 0)
                return new RailNetworkSelection().ToPlan();
            var search = new RailInterchangeSearch(field, hydrology, settings, roads, regionalSites, cityRoads);
            var busStops = CollectRailInterchangeStops(sites, regionalSites);
            foreach (var ferry in ferries)
            {
                var result = FindFerryRailInterchange(search, ferry, busStops);
                if (result != null)
                    return result;
            }
            return new RailNetworkSelection().ToPlan();
        }

        private readonly struct RailInterchangeStop
        {
            public readonly WorldCitySite City;
            public readonly Vector2 RoadAccess;

            public RailInterchangeStop(WorldCitySite city, Vector2 roadAccess)
            {
                City = city;
                RoadAccess = roadAccess;
            }
        }

        private static List<RailInterchangeStop> CollectRailInterchangeStops(WorldSitePlan sites,
            IReadOnlyList<RegionalSite> regional)
        {
            var stops = new List<RailInterchangeStop>();
            foreach (var site in regional)
            {
                if (site?.Kind != RegionalSiteKind.BusStop || site.Access == null ||
                    !HasRegionalBusLink(site) || !TryInterchangeAccess(site, "BusStopWalk", out var road))
                    continue;
                var nearest = FindRailInterchangeCity(sites, road);
                if (nearest != null)
                    stops.Add(new RailInterchangeStop(nearest, road));
            }
            return stops;
        }

        private static bool HasRegionalBusLink(RegionalSite site)
        {
            foreach (var access in site.Access)
                if (access != null && RegionalBusVehicleLayout.IsRegionalLink(access))
                    return true;
            return false;
        }

        private static bool TryInterchangeAccess(RegionalSite site, string kind, out Vector2 road)
        {
            road = default;
            if (site?.Access == null)
                return false;
            foreach (var access in site.Access)
            {
                if (access?.Kind != kind || access.PointsXZ is not { Count: >= 2 } path)
                    continue;
                road = path[0];
                return true;
            }
            return false;
        }

        private static WorldCitySite FindRailInterchangeCity(WorldSitePlan sites, Vector2 road)
        {
            WorldCitySite found = null;
            var best = float.PositiveInfinity;
            foreach (var city in sites.CitySites)
            {
                if (city == null)
                    continue;
                var distance = (city.CenterXZ - road).sqrMagnitude;
                if (found == null || distance < best || (distance == best && city.StableId < found.StableId))
                {
                    found = city;
                    best = distance;
                }
            }
            return found;
        }

        private static WorldRailPlan FindFerryRailInterchange(RailInterchangeSearch search, RegionalFerryService ferry,
            List<RailInterchangeStop> stops)
        {
            var result = FindLandingRailInterchange(search, ferry.FromLandingId, stops);
            return result ?? FindLandingRailInterchange(search, ferry.ToLandingId, stops);
        }

        private static WorldRailPlan FindLandingRailInterchange(RailInterchangeSearch search, ulong landingId,
            List<RailInterchangeStop> stops)
        {
            foreach (var site in search.Sites)
                if (site?.Id == landingId && TryInterchangeAccess(site, "FootPath", out var landing))
                    return FindInterchangeLink(search, stops, landing);
            return null;
        }

        private static WorldRailPlan FindInterchangeLink(RailInterchangeSearch search,
            List<RailInterchangeStop> stops, Vector2 landing)
        {
            var nearby = new List<RailInterchangeStop>(stops);
            nearby.Sort((a, b) => CompareStopsToLanding(a, b, landing));
            if (nearby.Count == 0 || Vector2.Distance(nearby[0].RoadAccess, landing) > InterchangeWalkLimit)
                return null;
            var origin = nearby[0];
            var starts = FindInterchangeStations(search, origin.City, origin.RoadAccess, landing);
            foreach (var stop in nearby)
            {
                if (stop.City.StableId == origin.City.StableId || Vector2.Distance(stop.RoadAccess, landing) > 2500f)
                    continue;
                var ends = FindInterchangeStations(search, stop.City, stop.RoadAccess, stop.RoadAccess);
                var plan = TryReviewedInterchangeAlignment(search, origin, stop, landing) ??
                           LinkRailInterchanges(search, starts, ends);
                if (plan != null || search.RemainingSearches <= 0)
                    return plan;
            }
            return null;
        }

        private static int CompareStopsToLanding(RailInterchangeStop a, RailInterchangeStop b, Vector2 landing)
        {
            var comparison = (a.RoadAccess - landing).sqrMagnitude.CompareTo((b.RoadAccess - landing).sqrMagnitude);
            return comparison != 0 ? comparison : a.City.StableId.CompareTo(b.City.StableId);
        }

        private static List<WorldRailStation> FindInterchangeStations(RailInterchangeSearch search, WorldCitySite city,
            Vector2 stop, Vector2 landing)
        {
            var half = Vector2.one * InterchangeWalkLimit;
            var bounds = new Rect(stop - half, half * 2f);
            var streets = CollectStationStreets(search.Roads, bounds);
            var ranked = new List<(WorldRailStation Station, float Score)>();
            foreach (var street in streets)
                CollectInterchangeFrontage(search, city, street, stop, landing, ranked);
            ranked.Sort(CompareStationCandidates);
            return ChooseInterchangeStations(search, ranked, streets);
        }

        private static void CollectInterchangeFrontage(RailInterchangeSearch search, WorldCitySite city,
            StationStreet street, Vector2 stop, Vector2 landing, List<(WorldRailStation Station, float Score)> into)
        {
            var axis = (street.End - street.Start).normalized;
            var length = Vector2.Distance(street.Start, street.End);
            var nearest = Vector2.Dot(stop - street.Start, axis);
            var start = Mathf.Max(12f, nearest - InterchangeWalkLimit);
            var end = Mathf.Min(length - 12f, nearest + InterchangeWalkLimit);
            var side = new Vector2(-axis.y, axis.x);
            for (var distance = start; distance < end; distance += InterchangeStationStep)
            {
                var frontage = street.Start + axis * distance;
                var busWalk = Vector2.Distance(frontage, stop);
                var ferryWalk = Vector2.Distance(frontage, landing);
                if (Mathf.Max(busWalk, ferryWalk) > InterchangeWalkLimit)
                    continue;
                AddInterchangeFrontage(search, city, street, frontage, axis, side, busWalk + ferryWalk, into);
                AddInterchangeFrontage(search, city, street, frontage, axis, -side, busWalk + ferryWalk, into);
            }
        }

        private static void AddInterchangeFrontage(RailInterchangeSearch search, WorldCitySite city,
            StationStreet street, Vector2 frontage, Vector2 axis, Vector2 side, float walk,
            List<(WorldRailStation Station, float Score)> into)
        {
            var offset = street.HalfWidth + StationFootprintSetback + WorldRailStation.WidthMeters * 0.5f;
            var center = frontage + side * offset;
            var track = center + side * StationToTrackOffset;
            var field = search.Route.Landforms;
            var water = search.Route.Hydrology;
            var terrain = LandformFieldSampling.SampleBilinear(field, track.x, track.y);
            var road = LandformFieldSampling.SampleBilinear(field, frontage.x, frontage.y);
            var stationY = Mathf.Clamp(terrain, road - 3.4f, road + 2f);
            if (Mathf.Abs(stationY - terrain) > 2f || !IsInterchangePlatformDry(field, water, track, axis, side))
                return;
            var station = new WorldRailStation(city.StableId, city.DisplayName, track, center, frontage, axis, stationY);
            into.Add((station, walk + Mathf.Abs(stationY - terrain) * 4f));
        }

        private static bool IsInterchangePlatformDry(LandformField field, HydrologyPlan water,
            Vector2 track, Vector2 axis, Vector2 side)
        {
            for (var station = -2; station <= 2; station++)
            {
                var middle = track + axis * (station * PlatformHalfLength * 0.5f);
                if (!IsDryRailPoint(field, water, middle, 4f) ||
                    !IsDryRailPoint(field, water, middle + side * 5f, 3f) ||
                    !IsDryRailPoint(field, water, middle - side * 5f, 3f))
                    return false;
            }
            return true;
        }

        private static List<WorldRailStation> ChooseInterchangeStations(RailInterchangeSearch search,
            List<(WorldRailStation Station, float Score)> candidates, List<StationStreet> streets)
        {
            var result = new List<WorldRailStation>();
            foreach (var entry in candidates)
            {
                if (result.Count == InterchangeStationsPerStop)
                    break;
                var candidate = entry.Station;
                if (HasNearbyInterchangeStation(result, candidate) || InterchangeStationOverlaps(search, candidate, streets))
                    continue;
                result.Add(candidate);
            }
            return result;
        }

        private static bool HasNearbyInterchangeStation(List<WorldRailStation> result, WorldRailStation station)
        {
            foreach (var prior in result)
                if ((prior.TrackXZ - station.TrackXZ).sqrMagnitude < 24f * 24f)
                    return true;
            return false;
        }
    }
}
