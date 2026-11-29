// Scope: data shapes for the PlaceFactionSites planner (stage 58, docs/faction-presence-design.md §3). Pure C#, no UnityEngine.
using System;
using System.Collections.Generic;
using Zombera.Factions;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public enum FactionSiteKind { Stronghold, AmateurGang, ThugGang, RaiderCrew, Town, TradingPost, ArmyHq, ArmyBase, SpecOps }

    public enum FactionSiteMapSize { Small, Medium, Large }

    [Flags]
    public enum FactionSiteBiome { None = 0, Plains = 1, Scrubland = 2, Forest = 4, Hills = 8, Mountains = 16, Other = 32 }

    /// <summary>What the planner needs to know about one XZ point. Distances are metres; edges are footprint edges.</summary>
    public struct FactionSiteGround
    {
        public bool IsLand;                  // false for water or off-map
        public bool InsideCity;
        public FactionSiteBiome Biome;
        public float SlopeDegrees;
        public float RoadDistance;
        public float RoadBearingDegrees;     // yaw that faces the nearest road
        public int HighwayId;                // nearest highway, -1 when none
        public float HighwayMidpointDistance;
        public float SettlementEdgeDistance; // any city site incl. towns/villages: footprint clearance only
        public float CityEdgeDistance;       // any city, metropolis included (the §3 "city" rules)
        public float MetropolisEdgeDistance;
        public float OtherCityEdgeDistance;  // any city except the metropolis
        public float WaterDistance;
        public float FreshWaterDistance;
        public float PoiClearance;           // distance to the nearest POI minus its exclusion radius
    }

    /// <summary>Terrain the planner samples. The stage adapts the World Builder session; the offline lab uses a synthetic map.</summary>
    public interface IFactionSiteTerrain
    {
        float MinX { get; }
        float MinZ { get; }
        float SizeMeters { get; }
        float AnchorX { get; }   // initial play-area centre (§3 gradient anchor)
        float AnchorZ { get; }
        FactionSiteGround Sample(float x, float z);
    }

    public sealed class FactionSlot
    {
        public int SlotIndex;
        public string BaseTierId;
        public FactionRank BaseRank;
        public string Role;
        public string Background;
        public string AnchorId;
    }

    public sealed class FactionSiteRecord
    {
        public ulong StableId;
        public string FactionId;
        public FactionSiteKind Kind;
        public int SiteIndex;
        public float X;
        public float Z;
        public float YawDegrees;
        public float FootprintX;
        public float FootprintZ;
        public FactionSlot[] Slots;
        public int ReserveCount;
        public string MapMarkerId;
        public bool Relaxed;     // placed with the relaxed fallback rule
        public bool Farthest; // a ranked headquarters placed by the last resort: farthest valid spot, window and start minimum dropped
        public float Percentile; // distance rank from the anchor among all land candidates, 0-100
        public int HighwayId;    // nearest highway, -1 when none (seam for §7 patrols)
    }

    public sealed class FactionSitePlan
    {
        public readonly List<FactionSiteRecord> Sites = new();
        public readonly List<string> Dropped = new();
        public int CandidateCount;
    }

    public sealed class FactionSitePlacementException : Exception
    {
        public readonly FactionSiteKind Kind;
        public readonly FactionSitePlan Plan; // the sites placed before the failed headquarters

        public FactionSitePlacementException(string message, FactionSiteKind kind, FactionSitePlan plan) : base(message)
        {
            Kind = kind;
            Plan = plan;
        }
    }
}
