using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Locates service compounds beyond the built footprint of settlements.
    public static partial class WorldRegionalSitePlanner
    {
        private static void AddUtilitiesAndIndustry(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            AddService(in context, sites, RegionalSiteKind.Substation, 32f,
                "Transformer yard", "Switchgear", "Service parking");
            AddService(in context, sites, RegionalSiteKind.WaterTower, 24f,
                "Water tower", "Pump house", "Maintenance bay");
            AddService(in context, sites, RegionalSiteKind.PumpStation, 31f,
                "Pump house", "Water storage", "Service apron");
            AddService(in context, sites, RegionalSiteKind.TreatmentPlant, 50f,
                "Treatment building", "Settling basin", "Maintenance apron");
            AddService(in context, sites, RegionalSiteKind.RadioTower, 25f,
                "Radio mast", "Equipment building", "Maintenance bay");
            AddService(in context, sites, RegionalSiteKind.Quarry, 60f,
                "Extraction area", "Screening plant", "Truck apron");
            AddService(in context, sites, RegionalSiteKind.Scrapyard, 48f,
                "Sorting yard", "Workshop", "Vehicle apron");
            AddService(in context, sites, RegionalSiteKind.FreightYard, 64f,
                "Freight warehouse", "Cargo yard", "Truck apron");
        }

        private static void AddEmergencySites(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            AddService(in context, sites, RegionalSiteKind.RuralClinic, 29f,
                "Rural clinic", "Ambulance bay", "Patient parking");
            AddService(in context, sites, RegionalSiteKind.FireStation, 33f,
                "Volunteer fire station", "Apparatus bay", "Turnaround");
            AddService(in context, sites, RegionalSiteKind.EvacuationShelter, 44f,
                "Evacuation hall", "Triage yard", "Bus turnaround");
            AddService(in context, sites, RegionalSiteKind.Checkpoint, 26f,
                "Inspection shelter", "Pull-off", "Barrier staging");
            AddService(in context, sites, RegionalSiteKind.ReliefDepot, 42f,
                "Relief warehouse", "Supply yard", "Loading apron");
        }

        private static void AddSurvivorSites(in RegionalSiteContext context, List<RegionalSite> sites)
        {
            AddFortifiedFactionSite(in context, sites, RegionalSiteKind.FactionBase, 44f);
            AddService(in context, sites, RegionalSiteKind.TradingPost, 27f,
                "Barter hall", "Covered stock yard", "Visitor pull-off");
            AddService(in context, sites, RegionalSiteKind.SurvivorCamp, 25f,
                "Tent clearing", "Water cache", "Camp approach");
            AddService(in context, sites, RegionalSiteKind.Outpost, 25f,
                "Watch post", "Crew shelter", "Access apron");
        }

        private static void AddService(in RegionalSiteContext context, List<RegionalSite> sites,
            RegionalSiteKind kind, float size, string main, string secondary, string parking)
        {
            var plot = FindServicePlot(in context, sites, kind, size);
            if (plot.Road == null)
                return;
            sites.Add(BuildServiceSite(context, kind, plot, size, main, secondary, parking,
                CreateSiteId(context.Seed, kind, plot.Road.id)));
        }

        private static RegionalSite BuildServiceSite(RegionalSiteContext context, RegionalSiteKind kind,
            ServicePlot plot, float size, string main, string secondary, string parking, ulong id)
        {
            var side = SideOf(plot.Outward);
            var radius = size * 0.5f;
            var parts = new[]
            {
                new RegionalSitePart("Building", main,
                    GroundOutline(plot.Center + plot.Outward * radius * 0.36f, plot.Outward, size * 0.55f, size * 0.33f)),
                new RegionalSitePart("Yard", secondary,
                    GroundOutline(plot.Center + side * radius * 0.2f, plot.Outward, size * 0.53f, size * 0.30f)),
                new RegionalSitePart("Parking", parking,
                    GroundOutline(plot.Center - plot.Outward * radius * 0.62f, plot.Outward, size * 0.60f, size * 0.21f))
            };
            var access = new RegionalAccess("Driveway", plot.Road.id,
                new[] { plot.Frontage, ResolveServiceAccessEnd(plot, size) });
            return new RegionalSite(id, kind, plot.Center,
                GroundOutline(plot.Center, plot.Outward, size, size), parts, new[] { access });
        }

        private static ServicePlot FindServicePlot(in RegionalSiteContext context, List<RegionalSite> sites,
            RegionalSiteKind kind, float size)
        {
            var best = default(ServicePlot);
            var score = float.PositiveInfinity;
            foreach (var road in context.Roads)
            {
                if (road?.pointsXZ is not { Count: >= 2 } || road.isDirtTrack || road.isOrganicRiverBridge)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                    EvaluateServiceFrontage(in context, sites, road, i, kind, size, ref best, ref score);
            }
            return best;
        }

        private static void EvaluateServiceFrontage(in RegionalSiteContext context, List<RegionalSite> sites,
            RoadPolyline road, int segment, RegionalSiteKind kind, float size, ref ServicePlot best, ref float score)
        {
            var a = road.pointsXZ[segment - 1];
            var delta = road.pointsXZ[segment] - a;
            var length = delta.magnitude;
            if (length < 25f)
                return;
            var outward = SideOf(delta / length);
            var stepMeters = kind is RegionalSiteKind.FactionBase or RegionalSiteKind.TradingPost ? 26f : 75f;
            var count = Mathf.Clamp(Mathf.CeilToInt(length / stepMeters), 1, 150);
            for (var i = 0; i < count; i++)
            {
                var frontage = a + delta * ((i + 0.5f) / count);
                RateServicePlot(in context, sites, new ServicePlot(road, frontage, outward, size), kind, size,
                    ref best, ref score);
                RateServicePlot(in context, sites, new ServicePlot(road, frontage, -outward, size), kind, size,
                    ref best, ref score);
            }
        }

        private static void RateServicePlot(in RegionalSiteContext context, List<RegionalSite> sites, ServicePlot plot,
            RegionalSiteKind kind, float size, ref ServicePlot best, ref float score)
        {
            var edgeDistance = FuelSettlementDistance(in context, plot.Center);
            if (edgeDistance < size + 22f || edgeDistance > 1800f || !IsDry(in context, plot.Center, 3f))
                return;
            var quality = ServicePreference(in context, plot.Center, kind, edgeDistance);
            var drivewayEnd = ResolveServiceAccessEnd(plot, size);
            if (quality >= score || !ServiceSiteHasSpace(sites, plot.Center, size, kind) ||
                !TryFitCampPad(in context, plot.Center, plot.Outward, size, size, size * 0.14f, out var pad) ||
                !CampSegmentIsWalkable(in context, plot.Frontage, drivewayEnd, 0.16f, 3f) ||
                !ClearsServiceInfrastructure(in context, plot, drivewayEnd, size * 0.71f) ||
                quality + pad.Rise >= score)
                return;
            score = quality + pad.Rise;
            best = plot;
        }

        private static bool ServiceSiteHasSpace(IReadOnlyList<RegionalSite> sites, Vector2 center, float size,
            RegionalSiteKind kind)
        {
            foreach (var site in sites)
            {
                var radius = size * 0.71f + 30f;
                if (site.Phase == 7 && kind >= RegionalSiteKind.SurvivorCamp)
                    radius += 125f;
                foreach (var corner in site.Outline)
                    radius = Mathf.Max(radius, size * 0.71f + 12f + Vector2.Distance(site.CenterXZ, corner));
                if ((center - site.CenterXZ).sqrMagnitude < radius * radius)
                    return false;
            }
            return true;
        }

        private static bool ClearsServiceInfrastructure(in RegionalSiteContext context, ServicePlot plot,
            Vector2 drivewayEnd, float radius)
        {
            foreach (var road in context.Roads)
                if (road?.pointsXZ != null && !ServiceClearsRoad(plot, drivewayEnd, road, radius))
                    return false;
            if (context.Railway == null)
                return true;
            foreach (var link in context.Railway.Links)
                if (!ServiceClearsTrack(plot, drivewayEnd, link.Centerline, radius))
                    return false;
            foreach (var station in context.Railway.Stations)
                if (ServiceHitsInfrastructure(plot, drivewayEnd, station.FrontageXZ, station.TrackXZ, radius, 20f, true))
                    return false;
            return true;
        }

        private static bool ServiceClearsRoad(ServicePlot plot, Vector2 drivewayEnd, RoadPolyline road, float radius)
        {
            var width = road.widthMeters * 0.5f;
            for (var i = 1; i < road.pointsXZ.Count; i++)
            {
                var a = road.pointsXZ[i - 1];
                var b = road.pointsXZ[i];
                var host = ReferenceEquals(road, plot.Road) && CampDistanceToSegmentSq(plot.Frontage, a, b) < 0.01f;
                if (ServiceHitsInfrastructure(plot, drivewayEnd, a, b, radius, width, !host))
                    return false;
            }
            return true;
        }

        private static bool ServiceClearsTrack(ServicePlot plot, Vector2 drivewayEnd, IReadOnlyList<Vector3> line, float radius)
        {
            for (var i = 1; i < line.Count; i++)
            {
                var a = new Vector2(line[i - 1].x, line[i - 1].z);
                var b = new Vector2(line[i].x, line[i].z);
                if (ServiceHitsInfrastructure(plot, drivewayEnd, a, b, radius, 8f, true))
                    return false;
            }
            return true;
        }

        private static bool ServiceHitsInfrastructure(ServicePlot plot, Vector2 drivewayEnd, Vector2 a,
            Vector2 b, float radius, float clearance, bool checkDriveway)
        {
            var reach = radius + clearance;
            if (CampDistanceToSegmentSq(plot.Center, a, b) < reach * reach)
                return true;
            if (!checkDriveway)
                return false;
            var center = (plot.Frontage + drivewayEnd) * 0.5f;
            var direction = plot.Outward;
            var side = SideOf(direction);
            var start = a - center;
            var end = b - center;
            var depth = Vector2.Distance(plot.Frontage, drivewayEnd) * 0.5f + clearance;
            var enter = 0f;
            var exit = 1f;
            return ClipFuelAxis(Vector2.Dot(start, side), Vector2.Dot(end, side), 3f + clearance, ref enter, ref exit) &&
                   ClipFuelAxis(Vector2.Dot(start, direction), Vector2.Dot(end, direction), depth, ref enter, ref exit);
        }

        private static Vector2 ResolveServiceAccessEnd(ServicePlot plot, float size) =>
            plot.Center - plot.Outward * (size * 0.31f);

        private static float ServicePreference(in RegionalSiteContext context, Vector2 center, RegionalSiteKind kind,
            float edgeDistance)
        {
            var height = HeightAt(in context, center);
            var local = (center - context.Hydrology.OriginXZ) / context.Hydrology.CellSizeMeters;
            var cell = context.Hydrology.Index(Mathf.FloorToInt(local.x), Mathf.FloorToInt(local.y));
            var wetDistance = context.Hydrology.DistanceToWaterMeters[cell];
            var edge = Mathf.Abs(edgeDistance - (kind >= RegionalSiteKind.SurvivorCamp ? 520f : 200f)) * 0.018f;
            return kind switch
            {
                RegionalSiteKind.WaterTower or RegionalSiteKind.RadioTower => edge - height * 0.06f,
                RegionalSiteKind.PumpStation or RegionalSiteKind.TreatmentPlant => edge + Mathf.Abs(wetDistance - 115f) * 0.04f,
                RegionalSiteKind.Quarry => edge - height * 0.032f,
                RegionalSiteKind.FreightYard => edge + FreightRailDistance(in context, center) * 0.015f,
                RegionalSiteKind.SurvivorCamp or RegionalSiteKind.FactionBase => edge + Mathf.Abs(wetDistance - 170f) * 0.02f,
                _ => edge
            };
        }

        private static bool IsMajorStation(WorldSitePlan sites, WorldRailStation station)
        {
            foreach (var site in sites.CitySites)
                if (site.StableId == station.SiteId)
                    return site.SiteType == CitySiteType.City || site.SiteType == CitySiteType.Metropolis;
            return false;
        }

        private static float FreightRailDistance(in RegionalSiteContext context, Vector2 center)
        {
            var nearest = 1600f;
            if (context.Railway == null)
                return nearest;
            foreach (var station in context.Railway.Stations)
                if (IsMajorStation(context.Sites, station)) // P14 hook: freight yards serve big towns, not small-town halts
                    nearest = Mathf.Min(nearest, Vector2.Distance(center, station.TrackXZ));
            return nearest;
        }

        private readonly struct ServicePlot
        {
            public readonly RoadPolyline Road;
            public readonly Vector2 Frontage;
            public readonly Vector2 Center;
            public readonly Vector2 Outward;

            public ServicePlot(RoadPolyline road, Vector2 frontage, Vector2 outward, float size)
            {
                Road = road;
                Frontage = frontage;
                Center = frontage + outward * (size * 0.72f + road.widthMeters * 0.5f + 12f);
                Outward = outward;
            }
        }
    }
}
