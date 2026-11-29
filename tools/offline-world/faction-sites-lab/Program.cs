// F2 gate: plan faction sites over N seeds of the Large synthetic map (or real WB output via --wb-maps <run>\maps), validate every rule, check determinism,
// the difficulty gradient and a negative control. Exit 0 = all pass, 1 = any failure. Usage: [--seeds N] [--out <dir>]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    static partial class Program
    {
        static int Main(string[] args)
        {
            int seeds = int.Parse(Arg(args, "--seeds") ?? "50");
            string outDir = Arg(args, "--out");
            SyntheticTerrain.MajorCitiesOnly = Arg(args, "--city-scope") != "all"; // Director default: major
            if (Arg(args, "--roaming") != null) return RunRoaming(args);
            Console.WriteLine($"city scope: {(SyntheticTerrain.MajorCitiesOnly ? "major (metropolis + cities)" : "all city sites (doc literal)")}");
            string maps = Arg(args, "--wb-maps");
            if (Arg(args, "--why") is string why)
                return maps != null
                    ? Diagnostics.Why(int.Parse(why), new RealWbTerrain(maps, int.Parse(why)), RealWbTerrain.SizeOf(maps))
                    : Diagnostics.Why(int.Parse(why), new SyntheticTerrain(int.Parse(why), FactionSiteMapSize.Large), FactionSiteMapSize.Large);
            if (Arg(args, "--diag") is string kind)
                return maps == null ? Diagnostics.Run(Enum.Parse<FactionSiteKind>(kind), seeds)
                    : Diagnostics.Run(Enum.Parse<FactionSiteKind>(kind), RealWbTerrain.SeedCount(maps), seed => new RealWbTerrain(maps, seed));
            if (maps != null) return RunRealMaps(maps, outDir);
            var sizes = new List<object>();
            bool ok = true;
            ok &= RunSize(FactionSiteMapSize.Large, seeds, sizes, knownFailures: SyntheticKnownFailures); // Cody 2026-11-29: F2 uses the Large map only
            bool control = NegativeControl();
            ok &= control;
            Console.WriteLine($"negative control (amateur moved onto the anchor is rejected): {(control ? "pass" : "FAIL")}");
            bool knownControl = KnownFailuresControl();
            ok &= knownControl;
            Console.WriteLine($"known-failures control (unlisted failing seed 10 fails the size): {(knownControl ? "pass" : "FAIL")}");
            Console.WriteLine(ok ? "RESULT pass" : "RESULT FAIL");
            if (outDir != null) WriteReport(outDir, seeds, ok, control, sizes);
            return ok ? 0 : 1;
        }

        // Director default 2026-11-29: the real Large WB maps are the F2 gate; synthetic Large is informational,
    // and seeds 10 and 20 (no Army HQ spot >= 2,500 m from start in the cordon) are its accepted failures.
    static readonly int[] SyntheticKnownFailures = { 10, 20 };

    static double Mean(long total, int count) => count <= 0 ? 0 : Math.Round((double)total / count, 1);

        static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        static bool RunSize(FactionSiteMapSize size, int seeds, List<object> into, Func<int, IFactionSiteTerrain> real = null, int[] knownFailures = null)
        {
            var sw = Stopwatch.StartNew();
            int passed = 0, relaxed = 0, known = 0;
            var failures = new List<string>();
            var meanDistance = new Dictionary<FactionSiteKind, List<float>>();
            int throws = 0;
            long sites = 0, alive = 0, reserve = 0;
            for (int seed = 1; seed <= seeds; seed++)
            {
                List<string> fails = RunSeed(seed, size, meanDistance, out FactionSitePlan plan, real?.Invoke(seed));
                if (fails.Count == 0) passed++;
                else
            {
                failures.Add($"seed {seed}: " + string.Join(" | ", fails.Take(6)));
                if (Array.IndexOf(knownFailures ?? Array.Empty<int>(), seed) >= 0) known++;
            }
                relaxed += plan?.Sites.Count(s => s.Relaxed) ?? 0;
                if (plan == null) { throws++; continue; }
                sites += plan.Sites.Count;
                alive += plan.Sites.Sum(s => s.Slots.Length);
                reserve += plan.Sites.Sum(s => s.ReserveCount);
            }
            bool gradient = GradientHolds(meanDistance, out string means);
            var target = SiteValidator.Targets[size];
            Console.WriteLine($"{size}: {passed}/{seeds} seeds pass ({known} known failures), target {target.Sites} sites / {target.Alive} alive + {target.Reserve} reserve, " +
                $"HQ throws {throws}, mean placed on the other seeds {Mean(sites, seeds - throws)} sites / {Mean(alive, seeds - throws)} alive + " +
                $"{Mean(reserve, seeds - throws)} reserve, relaxed sites {relaxed}, gradient {(gradient ? "pass" : "FAIL")} ({means}), {sw.ElapsedMilliseconds} ms");
            foreach (string f in failures.Take(5)) Console.WriteLine("  " + f);
            into.Add(new
            {
                size = size.ToString(), seeds, passed, knownFailures = known, relaxedSites = relaxed, gradient, meanDistanceByKind = means,
                target = new { sites = target.Sites, alive = target.Alive, reserve = target.Reserve },
                headquartersThrows = throws, meanPlacedSites = Mean(sites, seeds - throws), meanPlacedAlive = Mean(alive, seeds - throws),
                meanPlacedReserve = Mean(reserve, seeds - throws), failures = failures.Take(20).ToArray(), ms = sw.ElapsedMilliseconds,
            });
            return passed + known == seeds && gradient;
        }

        static List<string> RunSeed(int seed, FactionSiteMapSize size, Dictionary<FactionSiteKind, List<float>> distances, out FactionSitePlan plan, IFactionSiteTerrain real = null)
        {
            IFactionSiteTerrain terrain = real ?? new SyntheticTerrain(seed, size);
            try
            {
                plan = FactionSitePlanner.Plan(seed, size, terrain);
            }
            catch (FactionSitePlacementException e)
            {
                plan = null;
                return new List<string> { e.Message };
            }
            List<string> fails = SiteValidator.Check(plan, terrain, size);
            if (Fingerprint(plan) != Fingerprint(FactionSitePlanner.Plan(seed, size, real ?? new SyntheticTerrain(seed, size))))
                fails.Add("not deterministic");
            foreach (FactionSiteRecord s in plan.Sites)
            {
                if (!distances.TryGetValue(s.Kind, out List<float> list)) distances[s.Kind] = list = new List<float>();
                list.Add(MathF.Sqrt((s.X - terrain.AnchorX) * (s.X - terrain.AnchorX) + (s.Z - terrain.AnchorZ) * (s.Z - terrain.AnchorZ)));
            }
            return fails;
        }

        /// <summary>Difficulty gradient: mean distance from the start rises amateur, thug, raider, stronghold (kinds present only).</summary>
        static bool GradientHolds(Dictionary<FactionSiteKind, List<float>> d, out string means)
        {
            var order = new[] { FactionSiteKind.AmateurGang, FactionSiteKind.ThugGang, FactionSiteKind.RaiderCrew, FactionSiteKind.Stronghold };
            float[] m = order.Where(d.ContainsKey).Select(k => d[k].Average()).ToArray();
            means = string.Join(" < ", order.Where(d.ContainsKey).Select(k => $"{k} {d[k].Average():F0} m"));
            for (int i = 1; i < m.Length; i++)
                if (m[i] <= m[i - 1]) return false;
            return m.Length > 1;
        }

        static string Fingerprint(FactionSitePlan plan)
        {
            var sb = new StringBuilder();
            foreach (FactionSiteRecord s in plan.Sites)
                sb.Append(s.StableId).Append(':').Append(s.Kind).Append(':').Append(s.X).Append(',').Append(s.Z).Append(':').Append(s.YawDegrees).Append(';');
            return sb.ToString();
        }

        /// <summary>Seed 10 fails on synthetic Large: listed it is a known failure, unlisted the same 10-seed run must fail.</summary>
        static bool KnownFailuresControl()
        {
            var scratch = new List<object>();
            bool listed = RunSize(FactionSiteMapSize.Large, 10, scratch, knownFailures: new[] { 10 });
            bool unlisted = RunSize(FactionSiteMapSize.Large, 10, scratch, knownFailures: new[] { 20 });
            return listed && !unlisted;
        }

        /// <summary>The validator must reject a plan with an amateur gang moved onto the anchor (start distance 0, percentile 0).</summary>
        static bool NegativeControl()
        {
            for (int seed = 1; seed <= 50; seed++)
            {
                var terrain = new SyntheticTerrain(seed, FactionSiteMapSize.Large);
                try { return NegativeControl(terrain, FactionSitePlanner.Plan(seed, FactionSiteMapSize.Large, terrain)); }
                catch (FactionSitePlacementException) { } // try the next seed: the control needs a placed amateur gang
            }
            return false;
        }

        static bool NegativeControl(IFactionSiteTerrain terrain, FactionSitePlan plan)
        {
            FactionSiteRecord gang = plan.Sites.FirstOrDefault(s => s.Kind == FactionSiteKind.AmateurGang);
            if (gang == null) return false;
            string fault = $"AmateurGang#{gang.SiteIndex}: start distance";
            if (SiteValidator.Check(plan, terrain, FactionSiteMapSize.Large).Any(f => f.StartsWith(fault))) return false;
            gang.X = terrain.AnchorX;
            gang.Z = terrain.AnchorZ;
            return SiteValidator.Check(plan, terrain, FactionSiteMapSize.Large).Any(f => f.StartsWith(fault));
        }

        static void WriteReport(string dir, int seeds, bool ok, bool control, List<object> sizes)
        {
            Directory.CreateDirectory(dir);
            var report = new { gate = "f2-place-faction-sites-offline", result = ok ? "pass" : "fail", seedsPerSize = seeds, negativeControl = control, sizes };
            File.WriteAllText(Path.Combine(dir, "report.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("OUT=" + dir);
        }
    }
}
