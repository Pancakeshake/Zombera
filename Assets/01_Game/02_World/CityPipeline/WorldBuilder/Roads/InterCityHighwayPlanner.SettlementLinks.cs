using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Keeps major settlements on the highway backbone and grows paved branches out to smaller sites.
    public sealed partial class InterCityHighwayPlanner
    {
        private static List<(int IndexA, int IndexB)> BuildSettlementLinks(
            IReadOnlyList<WorldCitySite> cities, RoadNetworkSettings settings, int seed, out int mstEdgeCount)
        {
            var positions = BuildPositions(cities);
            var sites = InterCityHighwayTopology.CollectConnectedIndices(cities.Count, index => cities[index] != null);
            var major = sites.FindAll(index => IsMajorSettlement(cities[index]));
            var minimumLink = Mathf.Max(50f, settings.highwayMinLinkDistanceMeters);
            if (major.Count == sites.Count || major.Count == 0 && AllSettlementsSameType(sites, cities))
                return InterCityHighwayTopology.BuildMinimumSpanningTreeWithExtraLinks(
                    positions, sites, minimumLink, settings.highwayExtraLoopChance, seed, out mstEdgeCount);

            if (major.Count == 0)
                major.Add(FindLargestSettlement(sites, cities));
            var links = InterCityHighwayTopology.BuildMinimumSpanningTreeWithExtraLinks(
                positions, major, minimumLink, settings.highwayExtraLoopChance, seed, out var majorTreeCount);
            var extra = links.GetRange(majorTreeCount, links.Count - majorTreeCount);
            links.RemoveRange(majorTreeCount, links.Count - majorTreeCount);
            AddRegionalSettlementLinks(positions, sites, major, links);
            mstEdgeCount = links.Count;
            links.AddRange(extra);
            return links;
        }

        private static bool IsMajorSettlement(WorldCitySite city) => city.SiteType >= CitySiteType.City;

        private static bool AllSettlementsSameType(List<int> sites, IReadOnlyList<WorldCitySite> cities) =>
            sites.Count < 2 || !sites.Exists(index => cities[index].SiteType != cities[sites[0]].SiteType);

        private static int FindLargestSettlement(List<int> sites, IReadOnlyList<WorldCitySite> cities)
        {
            var best = sites[0];
            foreach (var index in sites)
                if (cities[index].SiteType > cities[best].SiteType)
                    best = index;
            return best;
        }

        private static void AddRegionalSettlementLinks(Vector2[] positions, List<int> sites, List<int> major,
            List<(int IndexA, int IndexB)> links)
        {
            var connected = new List<int>(major);
            var remaining = sites.FindAll(index => !major.Contains(index));
            while (remaining.Count > 0)
            {
                var edge = PickNextRegionalLink(positions, connected, remaining);
                remaining.Remove(edge.IndexB);
                connected.Add(edge.IndexB);
                links.Add(edge);
            }
        }

        private static (int IndexA, int IndexB) PickNextRegionalLink(
            Vector2[] positions, List<int> connected, List<int> remaining)
        {
            var best = (connected[0], remaining[0]);
            var bestDistance = float.PositiveInfinity;
            foreach (var source in connected)
            foreach (var target in remaining)
            {
                var distance = (positions[source] - positions[target]).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;
                best = (source, target);
                bestDistance = distance;
            }
            return best;
        }

        private static bool IsRegionalConnector(WorldCitySite siteA, WorldCitySite siteB) =>
            !IsMajorSettlement(siteA) || !IsMajorSettlement(siteB);

        private static void RouteSettlementLinks(InterCityHighwayPlanResult result, SettlementRouting routing,
            List<(int IndexA, int IndexB)> links, bool assignSiteEntries)
        {
            var roadId = HighwayIdBase;
            var terminals = routing.Anchors.Template?.UseOrganicStreetLayout == true ? new HashSet<Vector2>() : null;
            var reached = new HashSet<int>();
            var used = new HashSet<ulong>();
            var highwayEntries = new HashSet<int>();
            var primaryEntries = new HashSet<int>();
            for (var i = 0; i < links.Count; i++)
            {
                var (source, target) = links[i];
                var required = i < result.MstEdgeCount;
                if (used.Contains(ToPairKey(source, target)))
                    continue;
                var route = RouteSettlementLink(routing, source, target, required, reached, used);
                var regional = IsRegionalConnector(routing.Cities[route.IndexA], routing.Cities[target]);
                if (route.Points is not { Count: >= 2 })
                {
                    RecordUnroutedSettlement(result, routing, source, target, required, regional, route.Reason);
                    continue;
                }

                var edge = new InterCityHighwayEdgeDiagnostic
                {
                    SiteIndexA = route.IndexA, SiteIndexB = target, IsMstEdge = required,
                    IsRegionalConnector = regional, PathfindingSucceeded = true
                };
                PublishSettlementRoute(result, routing, (route.Start, route.End, route.Points),
                    edge, terminals, ref roadId);
                if (assignSiteEntries)
                    AssignSettlementEntries(routing, edge, highwayEntries, primaryEntries);
                used.Add(ToPairKey(route.IndexA, target));
                reached.Add(route.IndexA);
                reached.Add(target);
            }
            RestoreMajorBackbone(result, routing, terminals, highwayEntries, primaryEntries, assignSiteEntries, ref roadId);
            RestoreAdditionalCityAccess(result, routing, terminals, highwayEntries, primaryEntries,
                assignSiteEntries, ref roadId);
        }

        private static void RecordUnroutedSettlement(InterCityHighwayPlanResult result, SettlementRouting input,
            int source, int target, bool required, bool regional, string reason)
        {
            var a = input.Cities[source];
            var b = input.Cities[target];
            var chordLength = Vector2.Distance(
                ResolveSiteAnchor(input.Anchors, source, a, b.CenterXZ, input.Landforms, input.Terrain, 0),
                ResolveSiteAnchor(input.Anchors, target, b, a.CenterXZ, input.Landforms, input.Terrain, 0));
            RecordFailedEdge(result, source, target, required, regional, chordLength, reason);
        }

        private static void PublishSettlementRoute(InterCityHighwayPlanResult result, SettlementRouting input,
            (Vector2 Start, Vector2 End, List<Vector2> Points) route, InterCityHighwayEdgeDiagnostic edge,
            HashSet<Vector2> terminals, ref int roadId)
        {
            var siteA = input.Cities[edge.SiteIndexA];
            var siteB = input.Cities[edge.SiteIndexB];
            var width = edge.IsRegionalConnector
                ? input.Settings.ResolveWidthMeters(RoadClass.Arterial)
                : input.Settings.highwayWidth;
            edge.FirstRoadId = roadId;
            foreach (var piece in SplitSharedCorridor(result.Network, route.Points, input.Field, input.Settings,
                input.Profile?.Hydrology?.SeaLevelWorldY ?? 0f))
                result.Network.AddRoad(new RoadPolyline
                {
                    id = roadId++, roadClass = RoadClass.Highway, widthMeters = width,
                    isRegionalConnector = edge.IsRegionalConnector, preserveWorldPath = true, pointsXZ = piece
                });
            edge.EdgeLengthMeters = PolylineLength(route.Points);
            var noTerrain = input.Terrain == null;
            edge.EdgeLengthMeters += ConnectOrganicTerminal(result.Network, terminals, input.Anchors, input.Landforms,
                width, edge.IsRegionalConnector, ref roadId, edge.SiteIndexA, siteA, siteB.CenterXZ, ref route.Start,
                noTerrain);
            edge.EdgeLengthMeters += ConnectOrganicTerminal(result.Network, terminals, input.Anchors, input.Landforms,
                width, edge.IsRegionalConnector, ref roadId, edge.SiteIndexB, siteB, siteA.CenterXZ, ref route.End,
                noTerrain);
            ResolvePlateauRect(input.Anchors, edge.SiteIndexA, siteA, input.Landforms, out var plateauA);
            ResolvePlateauRect(input.Anchors, edge.SiteIndexB, siteB, input.Landforms, out var plateauB);
            edge.EndAToPlateauMeters = MeasureAnchorPlateauOffset(route.Start, plateauA, terminals != null);
            edge.EndBToPlateauMeters = MeasureAnchorPlateauOffset(route.End, plateauB, terminals != null);
            result.Edges.Add(edge);
            result.RoutedEdgeCount++;
            if (edge.IsMstEdge)
                result.RoutedMstEdgeCount++;
            edge.EntryA = route.Start;
            edge.EntryB = route.End;
            edge.EndRoadId = roadId;
        }

        private static void AssignSettlementEntries(SettlementRouting input, InterCityHighwayEdgeDiagnostic edge,
            HashSet<int> highwayEntries, HashSet<int> primaryEntries)
        {
            RecordEntry(edge.SiteIndexA, edge.EntryA);
            RecordEntry(edge.SiteIndexB, edge.EntryB);

            void RecordEntry(int index, Vector2 anchor)
            {
                var site = input.Cities[index];
                if (edge.IsRegionalConnector && highwayEntries.Contains(index))
                    return;
                if (!edge.IsRegionalConnector && highwayEntries.Add(index) && primaryEntries.Contains(index))
                    site.ClearHighwayEntry();
                AssignHighwayEntry(site, anchor, SampleLandformHeight(input.Terrain, anchor), edge.EdgeLengthMeters);
                primaryEntries.Add(index);
            }
        }

        private sealed class SettlementRouting
        {
            public IReadOnlyList<WorldCitySite> Cities { get; init; }
            public WorldMapSession Session { get; init; }
            public WorldGenerationProfile Profile { get; init; }
            public RoadNetworkSettings Settings { get; init; }
            public TerrainRoadCostField CostField { get; init; }
            public IWorldTerrainQuery Terrain { get; init; }
            public LandformProfile Landforms { get; init; }
            public LandformField Field { get; init; }
            public OrogenPlan Orogen { get; init; }
            public IWorldHydrologyQuery Hydrology { get; init; }
            public InterCityHighwayAnchorSource Anchors { get; init; }
            public HashSet<ulong> ForceChordKeys { get; init; }
            public TerrainRoadCostField MajorFallbackCostField { get; set; }
        }

        private static (int IndexA, Vector2 Start, Vector2 End, List<Vector2> Points, string Reason) RouteSettlementLink(
            SettlementRouting routing, int indexA, int indexB, bool required,
            HashSet<int> reached, HashSet<ulong> used)
        {
            var route = TrySettlementRoute(routing, indexA, indexB);
            if (required && !IsRegionalConnector(routing.Cities[indexA], routing.Cities[indexB]))
                return route.Points is { Count: >= 2 } ? route : TryMajorRouteWithWorldBounds(routing, indexA, indexB);

            if (!required || reached.Count == 0 ||
                route.Points is { Count: >= 2 } && reached.Contains(indexA))
                return route;

            var alternates = new List<int>(reached);
            alternates.RemoveAll(index => index == indexA || index == indexB || used.Contains(ToPairKey(index, indexB)));
            var target = routing.Cities[indexB].CenterXZ;
            alternates.Sort((a, b) =>
            {
                var score = (routing.Cities[a].CenterXZ - target).sqrMagnitude.CompareTo(
                    (routing.Cities[b].CenterXZ - target).sqrMagnitude);
                return score != 0 ? score : a.CompareTo(b);
            });
            for (var i = 0; i < Mathf.Min(alternates.Count, 3); i++)
            {
                var alternate = TrySettlementRoute(routing, alternates[i], indexB);
                if (alternate.Points is { Count: >= 2 })
                    return alternate;
            }
            return route;
        }

        private static (int IndexA, Vector2 Start, Vector2 End, List<Vector2> Points, string Reason) TrySettlementRoute(
            SettlementRouting input, int indexA, int indexB, TerrainRoadCostField costField = null,
            bool expandMajorAnchors = false)
        {
            RouteLinkWithForeignRings(input.Cities[indexA], input.Cities[indexB], input.Cities, indexA, indexB,
                input.Profile, input.Settings, costField ?? input.CostField, input.Terrain, input.Landforms,
                input.Field, input.Orogen, input.Hydrology, input.Anchors, input.ForceChordKeys,
                out var start, out var end, out var path, out var reason, expandMajorAnchors);
            return (indexA, start, end, path, reason);
        }

        private static (int IndexA, Vector2 Start, Vector2 End, List<Vector2> Points, string Reason) TryMajorRouteWithWorldBounds(
            SettlementRouting input, int indexA, int indexB)
        {
            input.MajorFallbackCostField ??= BuildCostField(input.Session, input.Profile, input.Terrain,
                input.Settings, input.Orogen);
            return TrySettlementRoute(input, indexA, indexB, input.MajorFallbackCostField, expandMajorAnchors: true);
        }
    }
}
