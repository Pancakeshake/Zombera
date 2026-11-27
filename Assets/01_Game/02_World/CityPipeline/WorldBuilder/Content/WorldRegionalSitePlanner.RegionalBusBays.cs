using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Retains the paved regional corridors when fitting the stop approaches.
    public static partial class WorldRegionalSitePlanner
    {
        private static void AddRegionalBusTarget(in RegionalSiteContext context, List<RegionalSite> sites,
            List<RegionalSite> targets, ulong anchor, string name, Vector2 target, float radius)
        {
            var best = new BusStopPlot(null, default, radius * radius);
            // The bay fit is a content nicety, not a routed decision: cap the search so a pad that
            // cannot host a bay (terraced or partial ground) cannot walk every road at every offset.
            var budget = 120;
            foreach (var road in context.Roads)
            {
                if (budget <= 0 || (best.Road != null && best.Score < 3600f))
                    break;
                if (road?.pointsXZ is not { Count: >= 2 } || road.isDirtTrack || road.isOrganicRiverBridge || road.widthMeters < 5.5f)
                    continue;
                ScanRegionalFrontages(in context, sites, road, target, ref best, ref budget);
            }
            if (best.Road == null)
                return;
            targets.Add(new RegionalSite(BusStopId(context.Seed, anchor, name), RegionalSiteKind.BusStop, best.Pad.Center,
                best.Pad.Outline, new[] { new RegionalSitePart("BusStopShelter", name, best.Pad.Outline) }, best.Access));
        }

        private static void ScanRegionalFrontages(in RegionalSiteContext context, List<RegionalSite> sites, RoadPolyline road,
            Vector2 target, ref BusStopPlot best, ref int budget)
        {
            var length = 0f;
            for (var i = 1; i < road.pointsXZ.Count; i++)
                length += Vector2.Distance(road.pointsXZ[i - 1], road.pointsXZ[i]);
            var walked = 0f;
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                if (budget <= 0)
                    return;
                var a = road.pointsXZ[i - 1];
                var b = road.pointsXZ[i];
                var span = Vector2.Distance(a, b);
                if (span >= 4f && CampDistanceToSegmentSq(target, a, b) < best.Score)
                    ScanRegionalShoulders(in context, sites, road, target, a, b, walked, length - walked - span, ref best, ref budget);
                walked += span;
            }
        }

        private static void ScanRegionalShoulders(in RegionalSiteContext context, List<RegionalSite> sites, RoadPolyline road,
            Vector2 target, Vector2 a, Vector2 b, float walked, float remaining, ref BusStopPlot best, ref int budget)
        {
            var span = Vector2.Distance(a, b);
            var axis = (b - a) / span;
            var targetStation = Mathf.Clamp(Vector2.Dot(target - a, axis), 0f, span);
            var clearance = RegionalBusVehicleLayout.LengthMeters * 0.5f + 1f;
            var low = Mathf.Max(1f, clearance - walked);
            var high = Mathf.Min(span - 1f, span + remaining - clearance);
            if (low > high)
                return;
            for (var offset = -42; offset <= 42; offset += 7)
            {
                if (budget-- <= 0)
                    return;
                var frontage = a + axis * Mathf.Clamp(targetStation + offset, low, high);
                RateRegionalFrontage(in context, sites, road, frontage, axis, SideOf(axis), target, ref best);
                RateRegionalFrontage(in context, sites, road, frontage, axis, -SideOf(axis), target, ref best);
            }
        }

        private static void RateRegionalFrontage(in RegionalSiteContext context, List<RegionalSite> sites, RoadPolyline road,
            Vector2 frontage, Vector2 axis, Vector2 side, Vector2 target, ref BusStopPlot best)
        {
            var center = frontage + side * (road.widthMeters * 0.5f + 3.6f);
            var cost = (center - target).sqrMagnitude;
            if (cost >= best.Score || !IsDry(in context, frontage, road.widthMeters * 0.5f) ||
                !ClearsForeignShoreRoutes(in context, road, center, 4f) || !ClearsBusFacilities(center, sites, 0f) ||
                !CampSegmentIsWalkable(in context, frontage, center, 0.28f, 1f) ||
                !TryFitCampPad(in context, center, axis, 3f, 6f, 0.85f, out var pad))
                return;
            var access = new RegionalAccess("BusStopWalk", road.id, new[] { frontage, center });
            best = new BusStopPlot(road, pad, cost, new[] { access });
        }

        private static void PlaceRegionalBusBays(in RegionalSiteContext context, List<RegionalSite> sites,
            List<RegionalSite> targets)
        {
            var graph = RegionalJourneyPlanner.BuildGraph(context.Roads, targets, null,
                context.Tunnels, context.Crossings, context.Hydrology, null, planLegacyBusTargets: true);
            if (graph.Buses.Count == 0)
                return;
            var siteIndex = new BusSiteIndex(sites);
            var candidates = CreateRegionalBayCandidates(in context, sites, targets, graph.Buses, siteIndex, out var testSites);
            var roadGraph = RegionalJourneyPlanner.BuildGraph(context.Roads, testSites, null, context.Tunnels,
                context.Crossings, context.Hydrology, null, transitPlacementOnly: true);
            var placements = new Dictionary<ulong, BusStopPlot>();
            var selected = new Dictionary<ulong, RegionalBayCandidate>();
            var served = new List<RegionalBusService>();
            foreach (var bus in graph.Buses)
                if (TrySelectRegionalBayPair(roadGraph, bus, candidates, selected))
                    served.Add(bus);
            foreach (var candidate in selected)
                placements.Add(candidate.Key, candidate.Value.Plot);
            foreach (var stop in targets)
                if (placements.TryGetValue(stop.Id, out var plot))
                    AddBusBaySite(sites, stop.Id, stop.Parts[0].Name, plot, false,
                        RegionalBusLinks(served, stop.Id, plot));
        }

        private sealed class RegionalBayCandidate
        {
            public ulong Id;
            public BusStopPlot Plot;
            public float[] Outbound;
        }

        private static Dictionary<ulong, List<RegionalBayCandidate>> CreateRegionalBayCandidates(in RegionalSiteContext context,
            List<RegionalSite> sites, List<RegionalSite> targets, IReadOnlyList<RegionalBusService> services,
            BusSiteIndex siteIndex, out List<RegionalSite> testSites)
        {
            var result = new Dictionary<ulong, List<RegionalBayCandidate>>();
            var served = new HashSet<ulong>();
            foreach (var bus in services)
            {
                served.Add(bus.FromStopId);
                served.Add(bus.ToStopId);
            }
            testSites = new List<RegionalSite>();
            foreach (var stop in targets)
                if (served.Contains(stop.Id))
                    result.Add(stop.Id, CollectRegionalBayCandidates(in context, sites, stop, siteIndex, testSites));
            return result;
        }

        private static List<RegionalBayCandidate> CollectRegionalBayCandidates(in RegionalSiteContext context,
            List<RegionalSite> sites, RegionalSite stop, BusSiteIndex siteIndex, List<RegionalSite> testSites)
        {
            const float searchMeters = 330f;
            var target = stop.Access[0].PointsXZ[0];
            var plots = new List<BusStopPlot>();
            // Bounded per stop: the bay fit is cosmetic and must not walk every corridor at every offset.
            var budget = 120;            foreach (var road in context.Roads)
            {
                if (budget <= 0 || plots.Count >= 80)
                    break;
                if (road?.pointsXZ is not { Count: >= 2 } || road.isDirtTrack || road.isOrganicRiverBridge || road.widthMeters < 5.5f)
                    continue;
                FindRegionalRoadBays(in context, sites, road, target, searchMeters, siteIndex, plots, ref budget);
            }
            plots.Sort((a, b) => a.Score.CompareTo(b.Score));
            var candidates = new List<RegionalBayCandidate>();
            foreach (var plot in plots)
            {
                var id = unchecked((ulong)testSites.Count + 1UL);
                testSites.Add(CreateBusBaySite(id, stop.Parts[0].Name, plot, false));
                candidates.Add(new RegionalBayCandidate { Id = id, Plot = plot });
            }
            return candidates;
        }

        private static void FindRegionalRoadBays(in RegionalSiteContext context, List<RegionalSite> sites, RoadPolyline road,
            Vector2 target, float range, BusSiteIndex siteIndex, List<BusStopPlot> plots, ref int budget)
        {
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                if (budget <= 0)
                    return;
                var a = road.pointsXZ[i - 1];
                var b = road.pointsXZ[i];
                if (Vector2.Distance(a, b) < 19f || CampDistanceToSegmentSq(target, a, b) > range * range)
                    continue;
                AddRegionalOrientation(in context, sites, road, target, a, b, range, siteIndex, plots, ref budget);
                AddRegionalOrientation(in context, sites, road, target, b, a, range, siteIndex, plots, ref budget);
            }
        }

        private static void AddRegionalOrientation(in RegionalSiteContext context, List<RegionalSite> sites, RoadPolyline road,
            Vector2 target, Vector2 from, Vector2 to, float range, BusSiteIndex siteIndex, List<BusStopPlot> plots,
            ref int budget)
        {
            var axis = (to - from).normalized;
            var span = Vector2.Distance(from, to);
            var low = 24.5f;
            var high = span + 7f;
            var projected = Mathf.Clamp(Vector2.Dot(target - from, axis) + 16f, low, high);
            var left = new BusStopPlot(null, default, range * range);
            var right = left;
            for (var offset = -132; offset <= 132; offset += 7)
            {
                if (budget-- <= 0)
                    return;
                var p = from + axis * Mathf.Clamp(projected + offset, low, high);
                RateBusShoulder(in context, sites, road, p, axis, SideOf(axis), target, null, ref left, siteIndex);
                RateBusShoulder(in context, sites, road, p, axis, -SideOf(axis), target, null, ref right, siteIndex);
            }
            if (left.Road != null)
                plots.Add(left);
            if (right.Road != null)
                plots.Add(right);
        }

        private static bool TrySelectRegionalBayPair(RegionalJourneyPlanner graph, RegionalBusService service,
            Dictionary<ulong, List<RegionalBayCandidate>> options, Dictionary<ulong, RegionalBayCandidate> selected)
        {
            var first = options[service.FromStopId];
            var last = options[service.ToStopId];
            RegionalBayCandidate from = null, to = null;
            var best = float.PositiveInfinity;
            foreach (var candidate in first)
            {
                if (selected.TryGetValue(service.FromStopId, out var existing) && existing != candidate)
                    continue;
                SelectRegionalBayDestination(graph, service.ToStopId, candidate, last, selected, ref best, ref from, ref to);
            }
            if (from == null)
                return false;
            selected[service.FromStopId] = from;
            selected[service.ToStopId] = to;
            return true;
        }

        private static void SelectRegionalBayDestination(RegionalJourneyPlanner graph, ulong destination, RegionalBayCandidate from,
            List<RegionalBayCandidate> options, Dictionary<ulong, RegionalBayCandidate> selected,
            ref float best, ref RegionalBayCandidate first, ref RegionalBayCandidate last)
        {
            from.Outbound ??= graph.SearchOutboundFromBusBay(from.Id);
            foreach (var to in options)
            {
                if ((selected.TryGetValue(destination, out var existing) && existing != to) ||
                    !RegionalBaysAreSeparate(from, to, selected))
                    continue;
                var score = Mathf.Sqrt(from.Plot.Score) + Mathf.Sqrt(to.Plot.Score);
                if (score >= best || !graph.ReachesBusBayEntrance(from.Outbound, to.Id))
                    continue;
                to.Outbound ??= graph.SearchOutboundFromBusBay(to.Id);
                if (!graph.ReachesBusBayEntrance(to.Outbound, from.Id))
                    continue;
                best = score;
                first = from;
                last = to;
            }
        }

        private static bool RegionalBaysAreSeparate(RegionalBayCandidate from, RegionalBayCandidate to,
            Dictionary<ulong, RegionalBayCandidate> selected)
        {
            if (!SeparateBayCandidates(from, to))
                return false;
            foreach (var placement in selected.Values)
                if (!SeparateBayCandidates(from, placement) || !SeparateBayCandidates(to, placement))
                    return false;
            return true;
        }

        private static bool SeparateBayCandidates(RegionalBayCandidate a, RegionalBayCandidate b) =>
            a == b || (a.Plot.Pad.Center - b.Plot.Pad.Center).sqrMagnitude >= 70f * 70f ||
            (!BusBayOverlaps(a.Plot, b.Plot) && !BusBayOverlaps(b.Plot, a.Plot));

        private static bool BusBayOverlaps(BusStopPlot first, BusStopPlot second)
        {
            const float clearance = RegionalBusVehicleLayout.BayWidthMeters + 0.8f;
            foreach (var access in first.Access)
            {
                if (access.Kind == "BusStopWalk")
                    continue;
                foreach (var point in access.PointsXZ)
                    if (FerryTrailHitsSite(point, second.Pad.Outline) ||
                        NearBayOutline(point, second.Pad.Outline, clearance * 0.5f) ||
                        !ClearsRegionalLine(point, second.Access[1].PointsXZ, clearance) ||
                        !ClearsRegionalLine(point, second.Access[2].PointsXZ, clearance))
                        return true;
            }
            return false;
        }

        private static IReadOnlyList<RegionalAccess> RegionalBusLinks(IReadOnlyList<RegionalBusService> services,
            ulong stop, BusStopPlot plot)
        {
            var links = new List<RegionalAccess>();
            foreach (var bus in services)
            {
                var other = bus.FromStopId == stop ? bus.ToStopId : bus.ToStopId == stop ? bus.FromStopId : 0;
                if (other == 0)
                    continue;
                links.Add(new RegionalAccess(RegionalBusVehicleLayout.RegionalLinkPrefix + other.ToString("x16"), plot.Road.id,
                    plot.Access[0].PointsXZ));
            }
            return links;
        }
    }
}
