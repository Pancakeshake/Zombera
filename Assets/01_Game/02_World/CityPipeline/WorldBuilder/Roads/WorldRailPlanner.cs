using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Plans a connected regional railway and station sites on the settled planning field.</summary>
    public static partial class WorldRailPlanner
    {
        private const int MaxStationSites = 7;
        private const int MaxSearches = 1200;
        private const float MaxLinkDistanceMeters = 20000f;

        public static WorldRailPlan Plan(WorldSitePlan sites, LandformField field, HydrologyPlan hydrology,
            IReadOnlyList<RoadPolyline> roads, RoadNetworkSettings settings) =>
            PlanWithStreets(sites, field, hydrology, roads, settings, null);

        public static WorldRailPlan PlanWithStreets(WorldSitePlan sites, LandformField field, HydrologyPlan hydrology,
            IReadOnlyList<RoadPolyline> roads, RoadNetworkSettings settings, IReadOnlyList<RoadPolyline> cityRoads)
        {
            var result = new RailNetworkSelection();
            ResetDryBridgeMetrics();
            if (sites == null || field == null || hydrology == null || roads == null || settings == null)
                return result.ToPlan();
            var candidates = CollectSites(sites, field, hydrology, roads, cityRoads);
            if (candidates.Count < 2)
                return result.ToPlan();

            var search = CreateRouteSearch(field, hydrology, roads, settings);
            var majors = new List<StationSite>();
            var minors = new List<StationSite>();
            foreach (var candidate in candidates)
                if (candidate.Site.SiteType >= CitySiteType.City)
                    majors.Add(candidate);
                else
                    minors.Add(candidate);

            ConnectMajorBackbone(result, search, majors);
            RetryOmittedMajors(result, search, majors, candidates);
            var omissions = CollectOmissions(majors, result);
            if (omissions.Count > 0 && WorldFeatureExport.Enabled)
                System.Console.WriteLine("[W11] unreached major cities: " + string.Join(", ", omissions));
            var plan = FilterPlanDryBridges(result.ToPlan(omissions), hydrology, field);
            plan = ApplyOfflineCutFill(plan, field, hydrology);
            plan = SealWetSegments(plan, hydrology);
            plan = AddHalts(plan, sites, field, hydrology, roads, cityRoads);
            plan = AddRoadOverpasses(plan, roads, field); // P14 R9: rail-over-road spans at grade-separated crossings
            WriteFeaturePlan(plan, sites);
            return plan;
        }

        private static void ConnectMajorBackbone(RailNetworkSelection result, RailRouteSearch search,
            List<StationSite> majors)
        {
            if (majors.Count == 0)
                return;
            var pairs = BuildPairs(majors);
            var failed = new HashSet<string>();
            while (result.Stations.Count < majors.Count && result.SearchesRemaining > 0)
            {
                var progressed = false;
                for (var i = 0; i < pairs.Count && result.SearchesRemaining > 0;)
                {
                    var pair = pairs[i];
                    var firstConnected = result.Stations.ContainsKey(pair.First.Site.StableId);
                    var secondConnected = result.Stations.ContainsKey(pair.Second.Site.StableId);
                    if (firstConnected && secondConnected)
                    {
                        pairs.RemoveAt(i);
                        continue;
                    }
                    if (!firstConnected && !secondConnected && result.Stations.Count > 0)
                    {
                        i++;
                        continue;
                    }
                    var key = PairKey(pair);
                    pairs.RemoveAt(i);
                    if (!failed.Add(key))
                        continue;
                    if (!TryConnectPair(result, search, pair))
                        continue;
                    progressed = true;
                    break;
                }
                if (!progressed)
                    break;
            }
        }

        private static void RetryOmittedMajors(RailNetworkSelection result, RailRouteSearch search,
            List<StationSite> majors, List<StationSite> candidates)
        {
            search.OmittedMajorLeg = true;
            try
            {
            foreach (var major in majors)
            {
                if (result.SearchesRemaining <= 0 || result.Stations.ContainsKey(major.Site.StableId))
                    continue;
                var links = new List<StationPair>();
                foreach (var candidate in candidates)
                {
                    if (!result.Stations.ContainsKey(candidate.Site.StableId))
                        continue;
                    links.Add(new StationPair(candidate, major,
                        Vector2.Distance(candidate.Site.CenterXZ, major.Site.CenterXZ)));
                }
                links.Sort(StationPair.Compare);
                foreach (var pair in links)
                {
                    if (result.SearchesRemaining <= 0)
                        break;
                    if (TryConnectPair(result, search, pair))
                        break;
                }
                if (result.Stations.ContainsKey(major.Site.StableId) || result.SearchesRemaining <= 0)
                    continue;
                TryConnectViaMinor(result, search, candidates, major);
            }
            }
            finally
            {
                search.OmittedMajorLeg = false;
            }
        }

        private static void TryConnectViaMinor(RailNetworkSelection result, RailRouteSearch search,
            List<StationSite> candidates, StationSite major)
        {
            var minors = new List<StationPair>();
            foreach (var minor in candidates)
            {
                if (minor.Site.SiteType >= CitySiteType.City || result.Stations.ContainsKey(minor.Site.StableId))
                    continue;
                minors.Add(new StationPair(minor, major,
                    Vector2.Distance(minor.Site.CenterXZ, major.Site.CenterXZ)));
            }
            minors.Sort(StationPair.Compare);
            for (var i = 0; i < minors.Count && result.SearchesRemaining > 0; i++)
            {
                var minor = minors[i].First;
                var nearest = NearestConnected(candidates, result, minor.Site.CenterXZ);
                if (nearest == null)
                    return;
                var distance = Vector2.Distance(nearest.Site.CenterXZ, minor.Site.CenterXZ);
                if (!TryConnectPair(result, search, new StationPair(nearest, minor, distance)))
                    continue;
                var majorDistance = Vector2.Distance(minor.Site.CenterXZ, major.Site.CenterXZ);
                if (TryConnectPair(result, search, new StationPair(minor, major, majorDistance)))
                    return;
            }
        }

        private static StationSite NearestConnected(List<StationSite> candidates, RailNetworkSelection result,
            Vector2 point)
        {
            StationSite nearest = null;
            var best = float.PositiveInfinity;
            foreach (var candidate in candidates)
            {
                if (!result.Stations.ContainsKey(candidate.Site.StableId))
                    continue;
                var distance = Vector2.Distance(candidate.Site.CenterXZ, point);
                if (distance >= best)
                    continue;
                best = distance;
                nearest = candidate;
            }
            return nearest;
        }

        private static List<string> CollectOmissions(List<StationSite> majors, RailNetworkSelection result)
        {
            var omissions = new List<string>();
            foreach (var major in majors)
                if (!result.Stations.ContainsKey(major.Site.StableId))
                    omissions.Add(major.Site.DisplayName);
            return omissions;
        }

        private static string PairKey(StationPair pair) =>
            pair.First.Site.StableId + ":" + pair.Second.Site.StableId;

        private static List<StationSite> CollectSites(WorldSitePlan sites, LandformField field,
            HydrologyPlan hydrology, IReadOnlyList<RoadPolyline> roads, IReadOnlyList<RoadPolyline> cityRoads)
        {
            var ordered = new List<WorldCitySite>();
            foreach (var site in sites.CitySites)
                if (site != null)
                    ordered.Add(site);

            ordered.Sort((a, b) =>
            {
                var typeOrder = b.SiteType.CompareTo(a.SiteType);
                return typeOrder == 0 ? a.StableId.CompareTo(b.StableId) : typeOrder;
            });
            var allRoads = roads;
            if (cityRoads is { Count: > 0 })
            {
                var merged = new List<RoadPolyline>(roads);
                merged.AddRange(cityRoads);
                allRoads = merged;
            }
            var selected = new List<StationSite>();
            var scoreField = StationScoringField(field);
            foreach (var site in ordered)
            {
                if (selected.Count == MaxStationSites)
                    break;
                var stations = FindStationCandidates(site, field, scoreField, hydrology, allRoads);
                if (stations.Count == 0)
                {
                    var fallback = FindFallbackStation(site, field, scoreField, hydrology);
                    if (fallback != null)
                        stations.Add(fallback);
                }
                if (stations.Count > 0)
                    selected.Add(new StationSite(site, stations));
            }
            return selected;
        }

        private static List<StationPair> BuildPairs(List<StationSite> sites)
        {
            var result = new List<StationPair>();
            for (var i = 0; i < sites.Count; i++)
                for (var j = i + 1; j < sites.Count; j++)
                {
                    var first = sites[i];
                    var second = sites[j];
                    var distance = Vector2.Distance(first.Site.CenterXZ, second.Site.CenterXZ);
                    if (distance <= MaxLinkDistanceMeters)
                        result.Add(new StationPair(first, second, distance));
                }
            result.Sort(StationPair.Compare);
            return result;
        }

        private static bool TryConnectPair(RailNetworkSelection selection, RailRouteSearch search, StationPair pair)
        {
            var hasFirst = selection.Stations.TryGetValue(pair.First.Site.StableId, out var first);
            var hasSecond = selection.Stations.TryGetValue(pair.Second.Site.StableId, out var second);
            if (hasFirst && hasSecond)
                return false;

            var link = FindLinkedStations(selection, search, pair, ref first, ref second);
            if (link == null)
                return false;
            selection.Stations[first.SiteId] = first;
            selection.Stations[second.SiteId] = second;
            selection.Links.Add(link);
            return true;
        }

        private static WorldRailLink FindLinkedStations(RailNetworkSelection selection, RailRouteSearch search,
            StationPair pair, ref WorldRailStation first, ref WorldRailStation second)
        {
            IReadOnlyList<WorldRailStation> starts = first == null ? pair.First.Candidates : new[] { first };
            IReadOnlyList<WorldRailStation> ends = second == null ? pair.Second.Candidates : new[] { second };
            // Try more station pairs before declaring a major unreachable; the direct bore fallback needs
            // a candidate whose alignment does not cross the accepted network.
            var limit = Math.Min(8, selection.SearchesRemaining);
            for (var attempt = 0; attempt < limit && attempt < starts.Count * ends.Count; attempt++)
            {
                var (start, end) = SelectAttempt(starts, ends, attempt);
                selection.SearchesRemaining--;
                var link = TryRoute(search, start, end);
                if (link == null || !IsSafeLink(selection.Links, link))
                {
                    var direct = TryDirectRoute(search, start, end);
                    if (direct == null || !IsSafeLink(selection.Links, direct))
                        continue;
                    link = direct;
                }
                if (WorstLandFill(search, link) > RailMaximumViaduct)
                {
                    var route = new RailAlignment(search, start, end);
                    link = RetryAroundTallFill(search, in route, link, selection.Links) ?? link;
                    if (WorstLandFill(search, link) > RailMaximumViaduct)
                        link = CapLinkFill(search, link);
                }
                first = start;
                second = end;
                return link;
            }
            return null;
        }

        private static (WorldRailStation Start, WorldRailStation End) SelectAttempt(
            IReadOnlyList<WorldRailStation> starts, IReadOnlyList<WorldRailStation> ends, int attempt)
        {
            if (starts.Count == 1 || ends.Count == 1)
                return (starts[attempt % starts.Count], ends[attempt % ends.Count]);
            if (attempt < 4)
                return (starts[attempt % 2], ends[attempt / 2]);
            var alternate = attempt - 2;
            return (starts[alternate % starts.Count], ends[alternate % ends.Count]);
        }

        private static bool IsDryRailPoint(LandformField field, HydrologyPlan hydrology, Vector2 point, float clearance)
        {
            if (field == null || hydrology == null)
                return false;
            var low = (point - Vector2.one * clearance - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            var high = (point + Vector2.one * clearance - hydrology.OriginXZ) / hydrology.CellSizeMeters;
            var x0 = Mathf.FloorToInt(low.x);
            var z0 = Mathf.FloorToInt(low.y);
            var x1 = Mathf.FloorToInt(high.x);
            var z1 = Mathf.FloorToInt(high.y);
            if (x0 < 0 || z0 < 0 || x1 >= hydrology.Width || z1 >= hydrology.Height)
                return false;
            for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var index = z * hydrology.Width + x;
                    if (hydrology.WaterClass[index] != WorldWaterClass.None || hydrology.DepthMeters[index] > 0f)
                        return false;
                }
            return true;
        }

        private sealed class RailNetworkSelection
        {
            public readonly Dictionary<ulong, WorldRailStation> Stations = new();
            public readonly List<WorldRailLink> Links = new();
            public int SearchesRemaining = MaxSearches;

            public WorldRailPlan ToPlan(IReadOnlyList<string> omissions = null)
            {
                var stations = new List<WorldRailStation>(Stations.Values);
                stations.Sort((a, b) => a.SiteId.CompareTo(b.SiteId));
                return new WorldRailPlan(stations, Links, omissions);
            }
        }

        private sealed class StationSite
        {
            public readonly WorldCitySite Site;
            public readonly List<WorldRailStation> Candidates;

            public StationSite(WorldCitySite site, List<WorldRailStation> candidates)
            {
                Site = site;
                Candidates = candidates;
            }
        }

        private readonly struct StationPair
        {
            public readonly StationSite First;
            public readonly StationSite Second;
            private readonly float _distance;

            public StationPair(StationSite first, StationSite second, float distance)
            {
                First = first;
                Second = second;
                _distance = distance;
            }

            public static int Compare(StationPair a, StationPair b)
            {
                var priority = Priority(a).CompareTo(Priority(b));
                if (priority != 0)
                    return priority;
                var distance = a._distance.CompareTo(b._distance);
                if (distance != 0)
                    return distance;
                var first = a.First.Site.StableId.CompareTo(b.First.Site.StableId);
                return first != 0 ? first : a.Second.Site.StableId.CompareTo(b.Second.Site.StableId);
            }

            // Grow the major-city backbone before attaching towns, so one weak rural link cannot starve it.
            private static int Priority(StationPair pair)
            {
                var a = pair.First.Site.SiteType >= CitySiteType.City;
                var b = pair.Second.Site.SiteType >= CitySiteType.City;
                return a && b ? 0 : a || b ? 1 : 2;
            }
        }
    }
}
