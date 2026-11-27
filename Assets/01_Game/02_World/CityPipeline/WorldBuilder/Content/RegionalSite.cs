using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public enum RegionalSiteKind
    {
        FuelStop,
        Campground,
        Overlook,
        RepairGarage, TruckStop, RestArea, Motel,
        Farmstead, Orchard, Barn, GrainSilo, FeedStore, Hamlet, RoadsideMarket, Mill, Warehouse,
        Trailhead, RangerStation, FireLookout, Spring, BackcountryShelter, Cabin,
        BoatRamp, FishingPier, FerryLanding, LeveePath, Marina, PedestrianCrossing,
        Substation, WaterTower, PumpStation, TreatmentPlant, RadioTower, Quarry, Scrapyard, FreightYard,
        RuralClinic, FireStation, EvacuationShelter, Checkpoint, ReliefDepot,
        SurvivorCamp, FactionBase, TradingPost, Outpost, BusStop, UrbanBusStop, HarborJetty, PowerStation
    }

    public sealed class RegionalSite
    {
        public ulong Id { get; }
        public RegionalSiteKind Kind { get; }
        public string Name { get; init; }
        public int Phase => Kind switch
        {
            RegionalSiteKind.FuelStop => 1,
            RegionalSiteKind.BusStop or RegionalSiteKind.UrbanBusStop => 4,
            >= RegionalSiteKind.RepairGarage and <= RegionalSiteKind.Motel => 1,
            >= RegionalSiteKind.Farmstead and <= RegionalSiteKind.Warehouse => 2,
            RegionalSiteKind.Campground or RegionalSiteKind.Overlook => 3,
            >= RegionalSiteKind.Trailhead and <= RegionalSiteKind.Cabin => 3,
            >= RegionalSiteKind.BoatRamp and <= RegionalSiteKind.PedestrianCrossing => 4,
            RegionalSiteKind.HarborJetty => 4,
            RegionalSiteKind.PowerStation => 5,
            >= RegionalSiteKind.Substation and <= RegionalSiteKind.FreightYard => 5,
            >= RegionalSiteKind.RuralClinic and <= RegionalSiteKind.ReliefDepot => 6,
            _ => 7
        };
        public Vector2 CenterXZ { get; }
        public IReadOnlyList<Vector2> Outline { get; }
        public IReadOnlyList<RegionalSitePart> Parts { get; }
        public IReadOnlyList<RegionalAccess> Access { get; }

        public RegionalSite(ulong id, RegionalSiteKind kind, Vector2 centerXZ, IReadOnlyList<Vector2> outline,
            IReadOnlyList<RegionalSitePart> parts, IReadOnlyList<RegionalAccess> access)
        {
            Id = id;
            Kind = kind;
            CenterXZ = centerXZ;
            Outline = outline;
            Parts = parts;
            Access = access;
        }
    }

    public sealed class RegionalSitePart
    {
        public string Kind { get; }
        public string Name { get; }
        public IReadOnlyList<Vector2> Outline { get; }

        public float? SurfaceWorldY { get; }
        public RegionalSitePart(string kind, string name, IReadOnlyList<Vector2> outline, float? surfaceWorldY = null)
        {
            Kind = kind;
            Name = name;
            Outline = outline;
            SurfaceWorldY = surfaceWorldY;
        }
    }

    public sealed class RegionalAccess
    {
        public string Kind { get; }
        public int RoadId { get; }
        public IReadOnlyList<Vector2> PointsXZ { get; }

        public IReadOnlyList<float> SurfaceWorldY { get; }
        public RegionalAccess(string kind, int roadId, IReadOnlyList<Vector2> pointsXZ, IReadOnlyList<float> surfaceWorldY = null)
        {
            Kind = kind;
            RoadId = roadId;
            PointsXZ = pointsXZ;
            SurfaceWorldY = surfaceWorldY;
        }
    }
}
