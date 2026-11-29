// Scope: the §3 placement rules, §4 site counts and spacing table for PlaceFactionSites, as data.
using System;
using Zombera.Factions;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public sealed class FactionSiteRule
    {
        public FactionSiteKind Kind;
        public string FactionId;
        public float FootprintX, FootprintZ;
        public FactionSiteBiome Biomes;
        public float MaxSlope;
        public float RoadMin, RoadMax;
        public float CityEdgeMin, CityEdgeMax = float.PositiveInfinity;
        public float MetroEdgeMin, MetroEdgeMax = float.PositiveInfinity;
        public float OtherCityEdgeMin, OtherCityEdgeMax = float.PositiveInfinity;
        public float WaterMin = 30f;
        public float FreshWaterMin, FreshWaterMax = float.PositiveInfinity;
        public bool Ranked;
        public float PercentileMin, PercentileMax = 100f;
        public float MinStartDistance;
        public bool IsHeadquarters;
        public bool CityBandCountsTowns; // Director default: thug "outskirts" band measures any city site, towns and villages included

        public float CityDistance(in FactionSiteGround g) => CityBandCountsTowns ? g.SettlementEdgeDistance : g.CityEdgeDistance;

        public float SpacingScale = 1f; // Director default: a relaxed gang, crew, base or post keeps x0.5 of the §3 spacing, never below non-overlap + 30 m

        public float HalfDiagonal => 0.5f * MathF.Sqrt(FootprintX * FootprintX + FootprintZ * FootprintZ);

        /// <summary>The §3 fallback, flagged Relaxed: slope +4°, city minimums -25% and maximums +25%, percentile window widened by 10 points; non-headquarters also halve spacing.</summary>
        public FactionSiteRule Relaxed()
        {
            var copy = (FactionSiteRule)MemberwiseClone();
            copy.MaxSlope += 4f;
            copy.CityEdgeMin *= 0.75f;
            copy.MetroEdgeMin *= 0.75f;
            copy.OtherCityEdgeMin *= 0.75f;
            // Director default: the city bands widen both ways; synthetic seeds 10/20 had no Army HQ spot inside the 3,000 m cordon
            copy.CityEdgeMax *= 1.25f;
            copy.MetroEdgeMax *= 1.25f;
            copy.OtherCityEdgeMax *= 1.25f;
            copy.FreshWaterMax *= 2f; // Director default: real Large seed 4 has no valid Ironhaven spot within 600 m of fresh water (nearest 610 m, 1 spot, footprint not clear)
            copy.PercentileMin = MathF.Max(0f, PercentileMin - 10f);
            copy.PercentileMax = MathF.Min(100f, PercentileMax + 10f);
            if (!IsHeadquarters) copy.SpacingScale = 0.5f;
            return copy;
        }
    }

    public static class FactionSiteRules
    {
        const FactionSiteBiome Plains = FactionSiteBiome.Plains, Scrub = FactionSiteBiome.Scrubland,
            Forest = FactionSiteBiome.Forest, Hills = FactionSiteBiome.Hills, Mountains = FactionSiteBiome.Mountains;

        static readonly FactionSiteRule[] _rules =
        {
            new() { Kind = FactionSiteKind.Stronghold, FactionId = FactionIds.BanditRaiders, FootprintX = 90, FootprintZ = 90,
                Biomes = Forest | Hills | Scrub, MaxSlope = 10, RoadMin = 250, RoadMax = 700, CityEdgeMin = 1500,
                Ranked = true, PercentileMin = 75, MinStartDistance = 3500, IsHeadquarters = true },
            new() { Kind = FactionSiteKind.AmateurGang, FactionId = FactionIds.BanditRaiders, FootprintX = 25, FootprintZ = 25,
                Biomes = Plains | Scrub | Forest, MaxSlope = 12, RoadMin = 60, RoadMax = 300, CityEdgeMin = 400,
                Ranked = true, PercentileMax = 35, MinStartDistance = 800 },
            new() { Kind = FactionSiteKind.ThugGang, FactionId = FactionIds.BanditRaiders, FootprintX = 35, FootprintZ = 35,
                Biomes = Plains | Scrub, MaxSlope = 10, RoadMin = 40, RoadMax = 250, CityEdgeMin = 150, CityEdgeMax = 700, CityBandCountsTowns = true,
                Ranked = true, PercentileMin = 25, PercentileMax = 65, MinStartDistance = 1500 },
            new() { Kind = FactionSiteKind.RaiderCrew, FactionId = FactionIds.BanditRaiders, FootprintX = 40, FootprintZ = 40,
                Biomes = Forest | Scrub | Plains, MaxSlope = 12, RoadMin = 120, RoadMax = 500, CityEdgeMin = 800,
                Ranked = true, PercentileMin = 55, PercentileMax = 90, MinStartDistance = 2500 },
            new() { Kind = FactionSiteKind.Town, FactionId = FactionIds.SettlementIronhaven, FootprintX = 160, FootprintZ = 160,
                Biomes = Plains | Scrub, MaxSlope = 6, RoadMin = 40, RoadMax = 150, CityEdgeMin = 1200, MetroEdgeMin = 2500,
                WaterMin = 30, FreshWaterMin = 60, FreshWaterMax = 600, IsHeadquarters = true },
            new() { Kind = FactionSiteKind.TradingPost, FactionId = FactionIds.SettlementIronhaven, FootprintX = 40, FootprintZ = 30,
                Biomes = Plains | Scrub | Forest, MaxSlope = 8, RoadMin = 20, RoadMax = 80, CityEdgeMin = 1000 },
            new() { Kind = FactionSiteKind.ArmyHq, FactionId = FactionIds.Government, FootprintX = 200, FootprintZ = 160,
                Biomes = Plains | Scrub, MaxSlope = 5, RoadMin = 50, RoadMax = 250, MetroEdgeMin = 1500, MetroEdgeMax = 3000,
                MinStartDistance = 2500, IsHeadquarters = true },
            new() { Kind = FactionSiteKind.ArmyBase, FactionId = FactionIds.Government, FootprintX = 120, FootprintZ = 100,
                Biomes = Plains | Scrub | Hills, MaxSlope = 6, RoadMin = 50, RoadMax = 250, OtherCityEdgeMin = 1000,
                OtherCityEdgeMax = 2500, MinStartDistance = 2000 },
            new() { Kind = FactionSiteKind.SpecOps, FactionId = FactionIds.Government, FootprintX = 60, FootprintZ = 60,
                Biomes = Hills | Mountains | Forest, MaxSlope = 12, RoadMin = 400, RoadMax = 1500, MetroEdgeMin = 3000, // Director default: "far from city" = the metropolis only (7 major cities leave ~1 spot on real Large)
                Ranked = true, PercentileMin = 75, MinStartDistance = 3500 },
        };

        // §4 default counts (WorldFactionSiteProfile once the stage is wired), indexed by FactionSiteKind.
        static readonly int[][] _counts =
        {
            new[] { 1, 1, 1, 0, 1, 0, 1, 0, 0 },
            new[] { 1, 2, 2, 1, 1, 2, 1, 1, 1 },
            new[] { 1, 3, 3, 2, 1, 3, 1, 2, 1 },
        };

        /// <summary>§3 placement order: hardest fit first.</summary>
        public static readonly FactionSiteKind[] PlacementOrder =
        {
            FactionSiteKind.Town, FactionSiteKind.ArmyHq, FactionSiteKind.Stronghold, FactionSiteKind.SpecOps,
            FactionSiteKind.ArmyBase, FactionSiteKind.TradingPost, FactionSiteKind.RaiderCrew, FactionSiteKind.ThugGang,
            FactionSiteKind.AmateurGang,
        };

        public static FactionSiteRule Get(FactionSiteKind kind) => _rules[(int)kind];

        public static int CountOf(FactionSiteMapSize size, FactionSiteKind kind) => _counts[(int)size][(int)kind];

        public static bool IsBandit(FactionSiteKind k) => k <= FactionSiteKind.RaiderCrew;

        public static bool IsGovernment(FactionSiteKind k) => k >= FactionSiteKind.ArmyHq;

        /// <summary>Centre-to-centre minimum between two sites: the stricter §3 spacing rule, never less than non-overlapping footprints + 30 m.</summary>
        public static float RequiredSpacing(FactionSiteKind a, FactionSiteKind b, float scale = 1f)
        {
            float rule = MathF.Max(SpacingFrom(a, b), SpacingFrom(b, a)) * scale;
            return MathF.Max(rule, Get(a).HalfDiagonal + Get(b).HalfDiagonal + 30f);
        }

        static float SpacingFrom(FactionSiteKind self, FactionSiteKind other)
        {
            switch (self)
            {
                case FactionSiteKind.Stronghold:
                case FactionSiteKind.RaiderCrew: return IsBandit(other) ? 1500f : 0f;
                case FactionSiteKind.AmateurGang:
                case FactionSiteKind.ThugGang: return IsBandit(other) ? 1000f : 0f;
                case FactionSiteKind.Town: return IsBandit(other) ? 2000f : 0f;
                case FactionSiteKind.TradingPost: return other == FactionSiteKind.TradingPost ? 2500f : IsBandit(other) ? 2000f : 0f;
                case FactionSiteKind.ArmyHq: return IsBandit(other) || other == FactionSiteKind.Town ? 3000f : 0f;
                case FactionSiteKind.ArmyBase: return IsGovernment(other) ? 3000f : 0f;
                default: return 3000f; // SpecOps: every other faction site
            }
        }
    }
}
