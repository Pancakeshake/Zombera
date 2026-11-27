using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Gives compact hubs a paved approach through the regional network when a direct highway cannot reach them.
    public sealed partial class InterCityHighwayPlanner
    {
        private static void RestoreAdditionalCityAccess(InterCityHighwayPlanResult result, SettlementRouting routing,
            HashSet<Vector2> terminals, HashSet<int> highwayEntries, HashSet<int> primaryEntries,
            bool assignSiteEntries, ref int roadId)
        {
            var reached = new HashSet<int>();
            foreach (var edge in result.Edges)
            {
                if (!edge.PathfindingSucceeded)
                    continue;
                reached.Add(edge.SiteIndexA);
                reached.Add(edge.SiteIndexB);
            }

            var coastalHierarchy = routing.Profile?.MapSizeSettings?.PreferCoastalCitySites == true;
            if (coastalHierarchy)
                reached = LargestRoutedGroup(result, routing.Cities.Count, reached);

            for (var city = 0; city < routing.Cities.Count; city++)
            {
                var site = routing.Cities[city];
                if (!NeedsRegionalApproach(site, coastalHierarchy) || reached.Contains(city))
                    continue;
                if (TryRestoreRegionalApproach(result, routing, city, reached, terminals, highwayEntries, primaryEntries,
                        assignSiteEntries, ref roadId))
                {
                    reached.Add(city);
                    if (coastalHierarchy)
                        reached = CollectRoutedGroup(result, routing.Cities.Count, city);
                }
            }
        }

        private static bool NeedsRegionalApproach(WorldCitySite site, bool coastalHierarchy)
        {
            if (site == null)
                return false;

            return coastalHierarchy
                ? IsMajorSettlement(site)
                : site.SiteType == CitySiteType.City && site.HalfWidthMeters < CitySiteTypePresets.HalfWidth(CitySiteType.City);
        }

        private static HashSet<int> LargestRoutedGroup(
            InterCityHighwayPlanResult result, int siteCount, HashSet<int> reached)
        {
            var largest = new HashSet<int>();
            var seen = new HashSet<int>();
            for (var site = 0; site < siteCount; site++)
            {
                if (!reached.Contains(site) || seen.Contains(site))
                    continue;

                var group = CollectRoutedGroup(result, siteCount, site);
                seen.UnionWith(group);
                if (group.Count > largest.Count)
                    largest = group;
            }
            return largest;
        }

        private static HashSet<int> CollectRoutedGroup(InterCityHighwayPlanResult result, int siteCount, int origin)
        {
            var paths = FindRoutedSettlementPaths(result.Edges, siteCount, origin);
            var group = new HashSet<int>();
            for (var site = 0; site < paths.Length; site++)
                if (!float.IsPositiveInfinity(paths[site].Distance))
                    group.Add(site);
            return group;
        }

        private static bool TryRestoreRegionalApproach(InterCityHighwayPlanResult result, SettlementRouting routing,
            int city, HashSet<int> reached, HashSet<Vector2> terminals, HashSet<int> highwayEntries,
            HashSet<int> primaryEntries, bool assignSiteEntries, ref int roadId)
        {
            var nearby = NearbyReachedSettlements(routing, city, reached);
            foreach (var target in nearby)
            {
                var route = TryMajorRouteWithWorldBounds(routing, target, city);
                if (route.Points is not { Count: >= 2 })
                    continue;
                var edge = new InterCityHighwayEdgeDiagnostic
                {
                    SiteIndexA = target, SiteIndexB = city, IsRegionalConnector = true, PathfindingSucceeded = true
                };
                PublishSettlementRoute(result, routing, (route.Start, route.End, route.Points), edge, terminals, ref roadId);
                if (assignSiteEntries)
                    AssignSettlementEntries(routing, edge, highwayEntries, primaryEntries);
                return true;
            }
            return false;
        }

        private static List<int> NearbyReachedSettlements(SettlementRouting routing, int city, HashSet<int> reached)
        {
            var center = routing.Cities[city].CenterXZ;
            var nearby = new List<int>();
            foreach (var index in reached)
                if (!IsMajorSettlement(routing.Cities[index]))
                    nearby.Add(index);
            nearby.Sort((a, b) =>
            {
                var compare = (routing.Cities[a].CenterXZ - center).sqrMagnitude.CompareTo(
                    (routing.Cities[b].CenterXZ - center).sqrMagnitude);
                return compare != 0 ? compare : a.CompareTo(b);
            });
            if (nearby.Count > 4)
                nearby.RemoveRange(4, nearby.Count - 4);
            return nearby;
        }
    }
}
