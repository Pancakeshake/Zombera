using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Adds pile-supported public jetties to quay roads with a clear route into open water.
    public static partial class WorldRegionalSitePlanner
    {
        private const float JettyWidth = 6f;
        private const float JettyMinimumDepth = 1.2f;
        private const float JettyMaximumWalkGrade = 0.42f;
        private const int CityWharfCount = 3;
        private const float CityWharfSpacing = 150f;

        // The best plot is the city's jetty (its sea-lane port); the next spaced ones are extra wharves along the harbour.
        private static void AddCityWharves(int seed, List<RegionalSite> sites, WorldCitySite city,
            List<HarborJettyPlot> plots)
        {
            var kept = new List<HarborJettyPlot>();
            foreach (var plot in plots.OrderBy(p => p.Score))
            {
                if (kept.Count >= CityWharfCount)
                    break;
                if (kept.Exists(k => Vector2.Distance(k.Shore.Bank, plot.Shore.Bank) < CityWharfSpacing))
                    continue;
                sites.Add(BuildHarborJetty(seed, city, plot, kept.Count));
                kept.Add(plot);
            }
        }

        private sealed record HarborJettyPlot(WaterfrontCandidate Shore, Vector2 End, float Deck,
            Vector2[] Walk, float[] WalkHeights, float Score);

        private static void AddHarborJetties(in RegionalSiteContext context, List<RegionalSite> sites,
            IReadOnlyList<RoadPolyline> cityRoads)
        {
            if (cityRoads == null)
                return;

            var byCity = new Dictionary<int, List<HarborJettyPlot>>();
            foreach (var road in cityRoads)
                FindHarborJetty(in context, sites, road, byCity);

            for (var i = 0; i < context.Sites.CitySites.Count; i++)
                if (byCity.TryGetValue(i, out var plots))
                    AddCityWharves(context.Seed, sites, context.Sites.CitySites[i], plots);
        }

        private static void FindHarborJetty(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, Dictionary<int, List<HarborJettyPlot>> byCity)
        {
            if (road?.isOrganicHarborAccess != true || road.pointsXZ is not { Count: >= 2 } points)
                return;

            var group = UrbanBusStreetPlan.RoadGroup(road.id);
            if (group < 0 || group >= context.Sites.CitySites.Count ||
                context.Sites.CitySites[group] is not { } city || !UrbanBusStreetPlan.IsMajorCity(city))
                return;

            if (!byCity.TryGetValue(group, out var found))
                byCity[group] = found = new List<HarborJettyPlot>();
            for (var i = 1; i < points.Count; i++)
                ConsiderHarborSegment(in context, sites, road, points[i - 1], points[i], found);
        }

        private static void ConsiderHarborSegment(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, Vector2 start, Vector2 end, List<HarborJettyPlot> found)
        {
            if ((end - start).sqrMagnitude < 100f)
                return;

            var forward = (end - start).normalized;
            var outward = SideOf(forward);
            // The ends flank the port parcels, leaving a path between frontages.
            var first = start + forward * 2f;
            var last = end - forward * 2f;
            ConsiderHarborFrontage(in context, sites, road, first, outward, found);
            ConsiderHarborFrontage(in context, sites, road, first, -outward, found);
            ConsiderHarborFrontage(in context, sites, road, last, outward, found);
            ConsiderHarborFrontage(in context, sites, road, last, -outward, found);
        }

        private static void ConsiderHarborFrontage(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, Vector2 frontage, Vector2 outward, List<HarborJettyPlot> found)
        {
            if (!HasNearbyWater(in context, frontage))
                return;

            var shore = new WaterfrontCandidate { Road = road, Frontage = frontage, Waterward = outward };
            if (!TraceShore(in context, shore, WorldWaterClass.Ocean))
                return;
            if (!TryHarborJettySpan(in context, sites, shore, out var end, out var deck, out var maximumDeck))
                return;
            if (!TryHarborJettyWalk(in context, shore, deck, out var walk, out var heights) ||
                heights[^1] > maximumDeck)
                return;

            var score = Vector2.Distance(frontage, shore.Bank) - Vector2.Distance(shore.Bank, end) * 0.25f;
            found.Add(new HarborJettyPlot(shore, end, heights[^1], walk, heights, score));
        }

        private static bool TryHarborJettySpan(in RegionalSiteContext context, List<RegionalSite> sites,
            WaterfrontCandidate shore, out Vector2 end, out float deck, out float maximumDeck)
        {
            end = default;
            deck = default;
            maximumDeck = default;
            for (var extension = 45f; extension >= 15f; extension -= 10f)
            {
                var tip = shore.WetEnd + shore.Waterward * extension;
                if (!TryHarborJettyBerth(in context, shore, tip, out var surface))
                    continue;
                var elevation = surface + 1f;
                if (!HarborJettySpanClearsTerrain(in context, sites, shore, tip, ref elevation) ||
                    elevation > surface + 5.5f)
                    continue;
                end = tip;
                deck = elevation;
                maximumDeck = surface + 5.5f;
                return true;
            }
            return false;
        }

        private static bool TryHarborJettyBerth(in RegionalSiteContext context, WaterfrontCandidate shore,
            Vector2 tip, out float surface)
        {
            surface = default;
            var side = SideOf(shore.Waterward) * (JettyWidth * 0.5f + 4f);
            if (!IsOpenJettyWater(in context, tip, out var center) ||
                !IsOpenJettyWater(in context, tip - side, out _) ||
                !IsOpenJettyWater(in context, tip + side, out _) ||
                !IsOpenJettyWater(in context, tip + shore.Waterward * 6f, out _))
                return false;
            surface = center.SurfaceWorldY;
            return true;
        }

        private static bool IsOpenJettyWater(in RegionalSiteContext context, Vector2 point, out WorldWaterSample sample) =>
            TryWaterAt(in context, point, out sample) &&
            sample.Class == WorldWaterClass.Ocean && sample.DepthMeters >= JettyMinimumDepth;

        private static bool HarborJettySpanClearsTerrain(in RegionalSiteContext context,
            List<RegionalSite> sites, WaterfrontCandidate shore, Vector2 end, ref float elevation)
        {
            var side = SideOf(shore.Waterward) * (JettyWidth * 0.5f);
            var count = Mathf.Max(2, Mathf.CeilToInt(Vector2.Distance(shore.Bank, end) / 3f));
            var split = (shore.WetEnd - shore.Bank).sqrMagnitude;
            for (var i = 0; i <= count; i++)
            {
                var point = Vector2.Lerp(shore.Bank, end, (float)i / count);
                var overWater = (point - shore.Bank).sqrMagnitude >= split;
                if (!JettySectionFits(in context, point, side, overWater) ||
                    !ClearsForeignShoreRoutes(in context, shore.Road, point, JettyWidth * 0.5f + 1f) ||
                    !ClearsJettyFacilities(point, sites))
                    return false;
                elevation = Mathf.Max(elevation, JettyRequiredElevation(in context, point, side));
            }
            return true;
        }

        private static bool JettySectionFits(in RegionalSiteContext context, Vector2 point, Vector2 side,
            bool ocean) =>
            JettySurfaceIsClear(in context, point - side, ocean) &&
            JettySurfaceIsClear(in context, point, ocean) &&
            JettySurfaceIsClear(in context, point + side, ocean);

        private static bool JettySurfaceIsClear(in RegionalSiteContext context, Vector2 point,
            bool ocean) =>
            TryWaterAt(in context, point, out var water) &&
            (water.Class == WorldWaterClass.Ocean || (!ocean && water.Class == WorldWaterClass.None));

        private static float JettyRequiredElevation(in RegionalSiteContext context, Vector2 point, Vector2 side) =>
            Mathf.Max(HeightAt(in context, point), Mathf.Max(
                HeightAt(in context, point - side), HeightAt(in context, point + side))) + 0.12f;

        private static bool ClearsJettyFacilities(Vector2 point, List<RegionalSite> sites)
        {
            if (!ClearsRegionalSites(point, sites, JettyWidth * 0.5f + 2f))
                return false;
            foreach (var site in sites)
                foreach (var access in site.Access)
                    if (access.Kind == "FerryRoute" && !ClearsRegionalLine(point, access.PointsXZ, 12f))
                        return false;
            return true;
        }

        private static bool TryHarborJettyWalk(in RegionalSiteContext context, WaterfrontCandidate shore,
            float deck, out Vector2[] walk, out float[] heights)
        {
            walk = null;
            heights = null;
            var length = Vector2.Distance(shore.Frontage, shore.Bank);
            if (length < 1f)
                return false;

            var count = Mathf.CeilToInt(length / 3f);
            walk = new Vector2[count + 1];
            heights = new float[count + 1];
            var side = SideOf(shore.Waterward);
            for (var i = 0; i <= count; i++)
            {
                walk[i] = Vector2.Lerp(shore.Frontage, shore.Bank, (float)i / count);
                if (!IsDry(in context, walk[i], 1.2f))
                    return false;
                heights[i] = JettyRequiredElevation(in context, walk[i], side);
            }
            heights[^1] = Mathf.Max(deck, heights[^1]);
            RegionalSiteConstruction.LimitPierGrades(heights, length / count, JettyMaximumWalkGrade);
            return heights[0] <= HeightAt(in context, shore.Frontage) + 0.4f;
        }

        // Wharf 0 is the city's jetty; later wharves are moorings (Marina), so sea lanes keep one port per city.
        private static RegionalSite BuildHarborJetty(int seed, WorldCitySite city, HarborJettyPlot plot, int wharf)
        {
            var kind = wharf == 0 ? RegionalSiteKind.HarborJetty : RegionalSiteKind.Marina;
            var bank = plot.Shore.Bank;
            var name = wharf == 0 ? $"{city.DisplayName} harbor jetty" : $"{city.DisplayName} wharf {wharf}";
            var outline = GroundOutline((bank + plot.End) * 0.5f, plot.Shore.Waterward,
                JettyWidth, Vector2.Distance(bank, plot.End));
            return new RegionalSite(CreateSiteId(seed, kind, plot.Shore.Road.id + wharf),
                kind, bank, outline,
                new[] { new RegionalSitePart("HarborJettyDeck", name, outline, plot.Deck) },
                new[] { new RegionalAccess("HarborJettyWalk", plot.Shore.Road.id, plot.Walk, plot.WalkHeights) })
            {
                Name = name
            };
        }
    }
}
