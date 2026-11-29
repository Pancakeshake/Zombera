// Scope: --roaming <days> mode, the F5 gate: plan faction sites on real Large WB maps, run the roaming groups for N game days
// three times per seed (twice straight for determinism, once with a save/reload at a seeded random tick) and check every rule.
// Usage: --roaming 30 --wb-maps <run>\maps[;<run>\maps] [--out <dir>] [--fault water|offsite|stuck|resurrect|relation|nondeterministic|save-drop]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Zombera.Factions;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.OfflineFactionSites
{
    static partial class Program
    {
        static readonly JsonSerializerOptions SaveJson = new() { IncludeFields = true };

        sealed class RoamingResult
        {
            public ulong Fingerprint;
            public string FinalState;
            public RoamingChecks Checks;
            public RoamingSim Sim;
        }

        static int RunRoaming(string[] args)
        {
            int days = int.Parse(Arg(args, "--roaming"));
            RoamingFaults.Name = Arg(args, "--fault") ?? "";
            string outDir = Arg(args, "--out");
            var rows = new List<object>();
            var failed = new HashSet<string>();
            var sw = Stopwatch.StartNew();
            string rules = RulesSelfCheck();
            Console.WriteLine("rules: " + (rules ?? "pass"));
            if (rules != null) failed.Add("rules");
            var worlds = new Dictionary<string, (string Label, string Plan)>();
            var duplicates = new List<string>();
            foreach (string maps in (Arg(args, "--wb-maps") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                for (int seed = 1; seed <= RealWbTerrain.SeedCount(maps); seed++)
                {
                    string layout = RealWbTerrain.LayoutHash(maps, seed);
                    if (worlds.TryGetValue(layout, out var first)) { duplicates.Add(DuplicateWorld(maps, seed, first)); continue; }
                    rows.Add(RunRoamingSeed(maps, seed, days, failed, out string plan));
                    worlds.Add(layout, (RunName(maps) + " seed " + seed, plan));
                }
            bool ok = rows.Count > 0 && failed.Count == 0;
            Console.WriteLine($"fault: {(RoamingFaults.Name.Length == 0 ? "none" : RoamingFaults.Name)}; failing checks: {(failed.Count == 0 ? "none" : string.Join(", ", failed.OrderBy(f => f)))}; {sw.ElapsedMilliseconds} ms");
            Console.WriteLine(ok ? "RESULT pass" : "RESULT FAIL");
            if (outDir != null) WriteRoamingReport(outDir, days, ok, failed, rows, duplicates);
            return ok ? 0 : 1;
        }

        static object RunRoamingSeed(string maps, int seed, int days, HashSet<string> failed, out string planPrint)
        {
            var terrain = new RealWbTerrain(maps, seed);
            var size = RealWbTerrain.SizeOf(maps);
            var plan = FactionSitePlanner.Plan(seed, size, terrain);
            planPrint = Fingerprint(plan);
            long total = days * RoamingSim.TicksPerDay;
            long reloadAt = 1 + (long)((uint)(seed * 2654435761u) % (ulong)(total - 1));
            var a = RunRoamingOnce(terrain, plan, size, seed, total, -1);
            var b = RunRoamingOnce(terrain, plan, size, seed, total, -1);
            var c = RunRoamingOnce(terrain, plan, size, seed, total, reloadAt);
            foreach (var check in a.Checks.FailCounts.Keys.Concat(c.Checks.FailCounts.Keys)) failed.Add(check);
            bool deterministic = a.Fingerprint == b.Fingerprint && a.FinalState == b.FinalState;
            bool parity = a.Fingerprint == c.Fingerprint && a.FinalState == c.FinalState;
            if (!deterministic) failed.Add("determinism");
            if (!parity) failed.Add("save-reload");
            string run = RunName(maps);
            var groups = a.Sim.Groups;
            Console.WriteLine($"{run} seed {seed}: {groups.Count(g => g.Kind != "Horde")} groups / {groups.Count(g => g.Kind == "Horde")} hordes, " +
                $"fights {a.Checks.FactionFights} faction + {a.Checks.HordeFights} horde, dead {Sum(a.Sim.Dead)}, turned {Sum(a.Sim.Turned)}, " +
                $"deterministic {deterministic}, reload@day {reloadAt / (double)RoamingSim.TicksPerDay:F2} parity {parity}, checks {(a.Checks.Fails.Count + c.Checks.Fails.Count == 0 ? "pass" : "FAIL")}");
            foreach (string f in a.Checks.Fails.Take(3)) Console.WriteLine("  " + f);
            return new
            {
                run, seed, groups = groups.Count(g => g.Kind != "Horde"), hordes = groups.Count(g => g.Kind == "Horde"),
                factionFights = a.Checks.FactionFights, hordeFights = a.Checks.HordeFights, dead = a.Sim.Dead, turned = a.Sim.Turned,
                deterministic, reloadTick = reloadAt, parity, failCounts = a.Checks.FailCounts, fails = a.Checks.Fails,
                groupsByKind = groups.GroupBy(g => g.Kind).ToDictionary(k => k.Key, k => k.Count()),
            };
        }

        static RoamingResult RunRoamingOnce(IFactionSiteTerrain terrain, FactionSitePlan plan, FactionSiteMapSize size, int seed, long total, long reloadAt)
        {
            var sim = NewRoamingSim(terrain, plan, size, seed, out var routes);
            var checks = new RoamingChecks(routes, plan, sim.Groups);
            checks.Attach(sim);
            while (sim.Tick < total)
            {
                sim.Step();
                checks.AfterStep(sim);
                if (sim.Tick != reloadAt) continue;
                string saved = JsonSerializer.Serialize(sim.Save(), SaveJson);
                sim = NewRoamingSim(terrain, plan, size, seed, out _);
                sim.Load(JsonSerializer.Deserialize<SimSave>(saved, SaveJson));
                checks.Attach(sim);
            }
            checks.Finish(sim);
            return new RoamingResult { Fingerprint = sim.Fingerprint, FinalState = JsonSerializer.Serialize(sim.Save(), SaveJson), Checks = checks, Sim = sim };
        }

        static RoamingSim NewRoamingSim(IFactionSiteTerrain terrain, FactionSitePlan plan, FactionSiteMapSize size, int seed, out RoamingRoutes routes)
        {
            routes = new RoamingRoutes(terrain, seed);
            var strength = new Dictionary<int, float>();
            var groups = RoamingSetup.Build(terrain, plan, size, seed, routes, strength);
            return new RoamingSim(groups, routes, strength, seed);
        }

        static int Sum(Dictionary<string, int> d) => d.Values.Sum();

        /// <summary>
        /// RoamingEncounterRules over 200,000 seeded fights: losses stay in [0, members], the winner keeps one member,
        /// a seed repeats its outcome, the square law matches design §5 (5 v 5 is a coin flip, 12.5 beats 6 about 81%),
        /// and only Hostile pairs within the avoid ratio engage. Returns null on pass.
        /// </summary>
        static string RulesSelfCheck()
        {
            ulong s = 12345;
            for (int i = 0; i < 200000; i++)
            {
                float a = 0.1f + (RoamingEncounterRules.Next(ref s) % 2000) / 100f, b = 0.1f + (RoamingEncounterRules.Next(ref s) % 2000) / 100f;
                int ma = 1 + (int)(RoamingEncounterRules.Next(ref s) % 60), mb = 1 + (int)(RoamingEncounterRules.Next(ref s) % 60);
                var o = RoamingEncounterRules.Resolve(a, b, ma, mb, (ulong)i);
                if (o.LossesA < 0 || o.LossesA > ma || o.LossesB < 0 || o.LossesB > mb) return $"fight {i}: losses {o.LossesA}/{ma}, {o.LossesB}/{mb}";
                if ((o.AWins ? ma - o.LossesA : mb - o.LossesB) < 1) return $"fight {i}: the winner kept no member";
                if (!o.Equals(RoamingEncounterRules.Resolve(a, b, ma, mb, (ulong)i))) return $"fight {i}: same seed, different outcome";
            }
            double even = WinRate(5f, 5f), squad = WinRate(12.5f, 6f);
            if (Math.Abs(even - 0.5) > 0.01 || Math.Abs(squad - 0.8127) > 0.01) return $"square law: 5v5 {even:F3}, 12.5v6 {squad:F3}";
            bool engage = RoamingEncounterRules.Engages(FactionRelation.Hostile, 1f, 2f)
                && !RoamingEncounterRules.Engages(FactionRelation.Hostile, 0.99f, 2f)
                && !RoamingEncounterRules.Engages(FactionRelation.Neutral, 1f, 1f)
                && !RoamingEncounterRules.Engages(FactionRelation.Allied, 1f, 1f);
            return engage ? null : "Engages: hostility or the 0.5 avoid ratio is wrong";
        }

        static double WinRate(float a, float b)
        {
            int wins = 0;
            for (int i = 0; i < 100000; i++) if (RoamingEncounterRules.Resolve(a, b, 10, 10, (ulong)i * 7919UL).AWins) wins++;
            return wins / 100000.0;
        }

        static string RunName(string maps) => Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(maps).TrimEnd('\\', '/')));

        /// <summary>A world already simulated under another run: not counted again, plan compared for the record.</summary>
        static string DuplicateWorld(string maps, int seed, (string Label, string Plan) first)
        {
            string plan = Fingerprint(FactionSitePlanner.Plan(seed, RealWbTerrain.SizeOf(maps), new RealWbTerrain(maps, seed)));
            string line = $"{RunName(maps)} seed {seed} = {first.Label} (same layout files, site plan {(plan == first.Plan ? "identical" : "differs")})";
            Console.WriteLine("  duplicate world, skipped: " + line);
            return line;
        }

        static void WriteRoamingReport(string dir, int days, bool ok, HashSet<string> failed, List<object> rows, List<string> duplicates)
        {
            Directory.CreateDirectory(dir);
            var report = new
            {
                gate = "f5-roaming-patrols-encounters", result = ok ? "pass" : "fail", days,
                fault = RoamingFaults.Name, failingChecks = failed.OrderBy(f => f).ToArray(), seeds = rows, duplicateWorlds = duplicates,
            };
            string name = RoamingFaults.Name.Length == 0 ? "report.json" : $"fault-{RoamingFaults.Name}.json";
            File.WriteAllText(Path.Combine(dir, name), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            Console.WriteLine("OUT=" + dir);
        }
    }
}
