// --diag <Kind>: how many lattice candidates survive each §3 rule in turn, per map size (no spacing, no relaxation).
// --why <seed>: on one real seed, why a headquarters throws: rules, percentile window, footprint clearance, then spacing.
using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    static class Diagnostics
    {
        public static int Run(FactionSiteKind kind, int seeds, Func<int, IFactionSiteTerrain> real = null)
        {
            var checks = Checks(FactionSiteRules.Get(kind));
            var size = FactionSiteMapSize.Large; // F2 is Large only
            var survive = new long[checks.Length];
            long total = 0;
            for (int seed = 1; seed <= seeds; seed++)
                total += Count(real?.Invoke(seed) ?? new SyntheticTerrain(seed, size), checks, survive);
            Console.WriteLine($"{kind} {size}: {total / seeds} candidates/seed -> " +
                string.Join(" -> ", checks.Select((c, i) => $"{c.Name} {survive[i] / (double)seeds:F0}")));
            return 0;
        }

        static (string Name, Func<FactionSiteGround, float, bool> Pass)[] Checks(FactionSiteRule r) => new (string Name, Func<FactionSiteGround, float, bool> Pass)[]
        {
            ("biome", (g, d) => (g.Biome & r.Biomes) != 0),
            ("slope", (g, d) => g.SlopeDegrees <= r.MaxSlope),
            ("road", (g, d) => g.RoadDistance >= r.RoadMin && g.RoadDistance <= r.RoadMax),
            ("city", (g, d) => g.CityEdgeDistance >= Math.Max(r.CityEdgeMin, r.HalfDiagonal) && g.CityEdgeDistance <= r.CityEdgeMax),
            ("metro", (g, d) => g.MetropolisEdgeDistance >= r.MetroEdgeMin && g.MetropolisEdgeDistance <= r.MetroEdgeMax),
            ("other", (g, d) => g.OtherCityEdgeDistance >= r.OtherCityEdgeMin && g.OtherCityEdgeDistance <= r.OtherCityEdgeMax),
            ("water", (g, d) => g.WaterDistance >= Math.Max(r.WaterMin, r.HalfDiagonal)),
            ("fresh", (g, d) => g.FreshWaterDistance >= r.FreshWaterMin && g.FreshWaterDistance <= r.FreshWaterMax),
            ("poi", (g, d) => g.PoiClearance >= Math.Max(30f, r.HalfDiagonal)),
            ("start", (g, d) => d >= r.MinStartDistance),
        };

        static long Count(IFactionSiteTerrain t, (string Name, Func<FactionSiteGround, float, bool> Pass)[] checks, long[] survive)
        {
            var cells = Lattice(t);
            foreach (var c in cells)
                for (int k = 0; k < checks.Length && checks[k].Pass(c.G, c.D); k++) survive[k]++;
            return cells.Count;
        }

        static List<(float X, float Z, FactionSiteGround G, float D)> Lattice(IFactionSiteTerrain t)
        {
            var list = new List<(float, float, FactionSiteGround, float)>();
            int cells = (int)(t.SizeMeters / FactionSitePlanner.CandidateStepMeters);
            for (int i = 0; i < cells; i++)
            for (int j = 0; j < cells; j++)
            {
                float x = t.MinX + (i + 0.5f) * FactionSitePlanner.CandidateStepMeters, z = t.MinZ + (j + 0.5f) * FactionSitePlanner.CandidateStepMeters;
                FactionSiteGround g = t.Sample(x, z);
                if (!g.IsLand || g.InsideCity) continue;
                list.Add((x, z, g, MathF.Sqrt((x - t.AnchorX) * (x - t.AnchorX) + (z - t.AnchorZ) * (z - t.AnchorZ))));
            }
            return list;
        }

        public static int Why(int seed, IFactionSiteTerrain t, FactionSiteMapSize size)
        {
            try
            {
                var plan = FactionSitePlanner.Plan(seed, size, t);
                Console.WriteLine($"seed {seed}: every headquarters placed");
                ExplainDrops(plan, size, t);
                return 0;
            }
            catch (FactionSitePlacementException e)
            {
                Console.WriteLine(e.Message);
                var cells = Lattice(t);
                var sorted = cells.Select(c => c.D).OrderBy(d => d).ToList();
                var rule = FactionSiteRules.Get(e.Kind);
                Explain("normal", rule, cells, sorted, e.Plan, t);
                Explain("relaxed", rule.Relaxed(), cells, sorted, e.Plan, t);
                return 1;
            }
        }

        static void Explain(string label, FactionSiteRule r, List<(float X, float Z, FactionSiteGround G, float D)> cells, List<float> sorted, FactionSitePlan plan, IFactionSiteTerrain t)
        {
            var checks = Checks(r);
            var rules = cells;
            var funnel = new List<string>();
            foreach (var k in checks)
            {
                rules = rules.Where(c => k.Pass(c.G, c.D)).ToList();
                funnel.Add($"{k.Name} {rules.Count}");
            }
            Console.WriteLine($"  {label} funnel: {cells.Count} -> {string.Join(" -> ", funnel)}");
            var window = rules.Where(c => !r.Ranked || InWindow(FactionSitePlanner.PercentileOf(c.D, sorted), r)).ToList();
            var clear = window.Where(c => c.G.SettlementEdgeDistance >= r.HalfDiagonal && c.X - r.HalfDiagonal >= t.MinX && c.Z - r.HalfDiagonal >= t.MinZ
                && c.X + r.HalfDiagonal <= t.MinX + t.SizeMeters && c.Z + r.HalfDiagonal <= t.MinZ + t.SizeMeters).ToList();
            var blockedBy = plan.Sites.Select(s => $"{s.Kind}@({s.X:F0},{s.Z:F0}) {clear.Count(c => TooClose(c.X, c.Z, s, r.Kind))}");
            int free = clear.Count(c => plan.Sites.All(s => !TooClose(c.X, c.Z, s, r.Kind)));
            Console.WriteLine($"  {label}: rules {rules.Count} -> window {window.Count} -> clear {clear.Count} -> free {free}; blocked by {string.Join(", ", blockedBy)}");
        }

        // A dropped kind's funnel against the final plan, so "free" also counts sites placed after it.
        static void ExplainDrops(FactionSitePlan plan, FactionSiteMapSize size, IFactionSiteTerrain t)
        {
            var cells = Lattice(t);
            var sorted = cells.Select(c => c.D).OrderBy(d => d).ToList();
            foreach (var kind in FactionSiteRules.PlacementOrder)
            {
                int placed = plan.Sites.Count(s => s.Kind == kind);
                if (placed < FactionSiteRules.CountOf(size, kind))
                    Explain($"{kind} {placed}/{FactionSiteRules.CountOf(size, kind)}", FactionSiteRules.Get(kind), cells, sorted, plan, t);
            }
        }

        static bool InWindow(float p, FactionSiteRule r) => p >= r.PercentileMin && p <= r.PercentileMax;

        static bool TooClose(float x, float z, FactionSiteRecord s, FactionSiteKind kind) =>
            MathF.Sqrt((x - s.X) * (x - s.X) + (z - s.Z) * (z - s.Z)) < FactionSiteRules.RequiredSpacing(kind, s.Kind);
    }
}
