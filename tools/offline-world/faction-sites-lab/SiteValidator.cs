// Oracle for one PlaceFactionSites plan: re-checks every §3 rule and §4 count from the terrain, independently of the planner's predicates.
using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.Factions;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    static class SiteValidator
    {
        // §4 totals per map size: sites, alive at start, reserve.
        public static readonly Dictionary<FactionSiteMapSize, (int Sites, int Alive, int Reserve)> Targets = new()
        {
            // Cody 2026-11-29: F2 uses the Large map only; Small/Medium seeds removed.
            [FactionSiteMapSize.Large] = (17, 227, 194),
        };

        public static List<string> Check(FactionSitePlan plan, IFactionSiteTerrain t, FactionSiteMapSize size)
        {
            var fails = new List<string>();
            CheckCounts(plan, size, fails);
            float[] distances = CandidateDistances(t);
            foreach (FactionSiteRecord s in plan.Sites)
            {
                CheckSite(s, t, size, distances, fails);
                CheckRoster(s, fails);
            }
            CheckSpacing(plan, fails);
            return fails;
        }

        static void CheckCounts(FactionSitePlan plan, FactionSiteMapSize size, List<string> fails)
        {
            var target = Targets[size];
            int alive = plan.Sites.Sum(s => s.Slots.Length), reserve = plan.Sites.Sum(s => s.ReserveCount);
            if (plan.Sites.Count != target.Sites || alive != target.Alive || reserve != target.Reserve)
                fails.Add($"totals {plan.Sites.Count}/{alive}/{reserve}, want {target.Sites}/{target.Alive}/{target.Reserve}");
            foreach (FactionSiteKind k in Enum.GetValues(typeof(FactionSiteKind)))
                if (plan.Sites.Count(s => s.Kind == k) != FactionSiteRules.CountOf(size, k)) fails.Add($"count {k}");
            if (plan.Dropped.Count > 0) fails.Add("dropped: " + string.Join("; ", plan.Dropped));
            for (int i = 0; i < plan.Sites.Count; i++)
                if (plan.Sites[i].SiteIndex != i) fails.Add($"site index {i}");
            if (plan.Sites.Select(s => s.StableId).Distinct().Count() != plan.Sites.Count) fails.Add("duplicate StableId");
        }

        static float[] CandidateDistances(IFactionSiteTerrain t)
        {
            var list = new List<float>();
            float step = FactionSitePlanner.CandidateStepMeters;
            int cells = (int)(t.SizeMeters / step);
            for (int i = 0; i < cells; i++)
                for (int j = 0; j < cells; j++)
                {
                    float x = t.MinX + (i + 0.5f) * step, z = t.MinZ + (j + 0.5f) * step;
                    FactionSiteGround g = t.Sample(x, z);
                    if (g.IsLand && !g.InsideCity) list.Add(Dist(x, z, t.AnchorX, t.AnchorZ));
                }
            return list.ToArray();
        }

        static void CheckSite(FactionSiteRecord s, IFactionSiteTerrain t, FactionSiteMapSize size, float[] distances, List<string> fails)
        {
            FactionSiteRule r = FactionSiteRules.Get(s.Kind);
            if (s.Relaxed) r = r.Relaxed();
            FactionSiteGround g = t.Sample(s.X, s.Z);
            string id = $"{s.Kind}#{s.SiteIndex}";
            void Need(bool ok, string what) { if (!ok) fails.Add($"{id}: {what}"); }
            Need((g.Biome & r.Biomes) != 0, $"biome {g.Biome}");
            Need(g.SlopeDegrees <= r.MaxSlope, $"slope {g.SlopeDegrees:F1}");
            Need(g.RoadDistance >= r.RoadMin && g.RoadDistance <= r.RoadMax, $"road {g.RoadDistance:F0}");
            Need(r.CityDistance(g) >= r.CityEdgeMin && r.CityDistance(g) <= r.CityEdgeMax, $"city {r.CityDistance(g):F0}");
            Need(g.MetropolisEdgeDistance >= r.MetroEdgeMin && g.MetropolisEdgeDistance <= r.MetroEdgeMax, $"metro {g.MetropolisEdgeDistance:F0}");
            Need(g.OtherCityEdgeDistance >= r.OtherCityEdgeMin && g.OtherCityEdgeDistance <= r.OtherCityEdgeMax, $"other city {g.OtherCityEdgeDistance:F0}");
            Need(g.WaterDistance >= r.WaterMin, $"water {g.WaterDistance:F0}");
            Need(g.FreshWaterDistance >= r.FreshWaterMin && g.FreshWaterDistance <= r.FreshWaterMax, $"fresh water {g.FreshWaterDistance:F0}");
            Need(g.PoiClearance >= 30f, $"poi clearance {g.PoiClearance:F0}");
            float d = Dist(s.X, s.Z, t.AnchorX, t.AnchorZ);
            bool smallStronghold = size == FactionSiteMapSize.Small && s.Kind == FactionSiteKind.Stronghold;
            Need(smallStronghold || s.Farthest || d >= r.MinStartDistance, $"start distance {d:F0}");
            float pct = 100f * distances.Count(x => x < d) / (distances.Length - 1);
            Need(!r.Ranked || s.Farthest || (pct >= r.PercentileMin && pct <= r.PercentileMax), $"percentile {pct:F1}");
            Need(Math.Abs(pct - s.Percentile) < 0.01f, $"recorded percentile {s.Percentile:F1} vs {pct:F1}");
            Need(FootprintClear(s, t), "footprint overlaps water, a city, a POI or the map edge");
        }

        /// <summary>Dense 10 m scan of the yawed footprint rectangle.</summary>
        static bool FootprintClear(FactionSiteRecord s, IFactionSiteTerrain t)
        {
            float yaw = s.YawDegrees * MathF.PI / 180f, cos = MathF.Cos(yaw), sin = MathF.Sin(yaw);
            for (float u = -s.FootprintX / 2; u <= s.FootprintX / 2; u += 10f)
                for (float v = -s.FootprintZ / 2; v <= s.FootprintZ / 2; v += 10f)
                {
                    FactionSiteGround g = t.Sample(s.X + u * cos + v * sin, s.Z - u * sin + v * cos);
                    if (!g.IsLand || g.InsideCity || g.PoiClearance < 0f) return false;
                }
            return true;
        }

        static void CheckRoster(FactionSiteRecord s, List<string> fails)
        {
            string id = $"{s.Kind}#{s.SiteIndex}";
            if (s.Slots.Select(x => x.AnchorId).Distinct().Count() != s.Slots.Length) fails.Add($"{id}: duplicate anchors");
            if (s.ReserveCount != s.Slots.Count(x => x.BaseRank == FactionRank.RankAndFile)) fails.Add($"{id}: reserve");
            for (int i = 0; i < s.Slots.Length; i++)
            {
                FactionSlot slot = s.Slots[i];
                if (slot.SlotIndex != i) fails.Add($"{id}: slot index {i}");
                if (FactionTiers.FactionOf(slot.BaseTierId) != s.FactionId) fails.Add($"{id}: tier {slot.BaseTierId} not in {s.FactionId}");
            }
        }

        static void CheckSpacing(FactionSitePlan plan, List<string> fails)
        {
            for (int i = 0; i < plan.Sites.Count; i++)
                for (int j = i + 1; j < plan.Sites.Count; j++)
                {
                    FactionSiteRecord a = plan.Sites[i], b = plan.Sites[j];
                    float need = Math.Max(DocSpacing(a.Kind, b.Kind), DocSpacing(b.Kind, a.Kind));
                    if (RelaxedDrop(a) || RelaxedDrop(b)) // Director default: a relaxed gang, crew, base or post keeps half the spacing
                        need = Math.Max(need * 0.5f, FactionSiteRules.Get(a.Kind).HalfDiagonal + FactionSiteRules.Get(b.Kind).HalfDiagonal + 30f);
                    float d = Dist(a.X, a.Z, b.X, b.Z);
                    if (d < need) fails.Add($"spacing {a.Kind}#{a.SiteIndex}-{b.Kind}#{b.SiteIndex} {d:F0} < {need:F0}");
                }
        }

        /// <summary>The §3 spacing rows, restated from the doc rather than taken from the planner.</summary>
        static float DocSpacing(FactionSiteKind self, FactionSiteKind other)
        {
            bool bandit = other <= FactionSiteKind.RaiderCrew, gov = other >= FactionSiteKind.ArmyHq;
            return self switch
            {
                FactionSiteKind.Stronghold or FactionSiteKind.RaiderCrew => bandit ? 1500 : 0,
                FactionSiteKind.AmateurGang or FactionSiteKind.ThugGang => bandit ? 1000 : 0,
                FactionSiteKind.Town => bandit ? 2000 : 0,
                FactionSiteKind.TradingPost => other == FactionSiteKind.TradingPost ? 2500 : bandit ? 2000 : 0,
                FactionSiteKind.ArmyHq => bandit || other == FactionSiteKind.Town ? 3000 : 0,
                FactionSiteKind.ArmyBase => gov ? 3000 : 0,
                _ => 3000,
            };
        }

        static bool RelaxedDrop(FactionSiteRecord s) => s.Relaxed && !FactionSiteRules.Get(s.Kind).IsHeadquarters;

        static float Dist(float ax, float az, float bx, float bz) => MathF.Sqrt((ax - bx) * (ax - bx) + (az - bz) * (az - bz));
    }
}
