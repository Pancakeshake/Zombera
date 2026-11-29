// Program.cs - O1 outbreak lab: 30-day Monte Carlo over 5 seeds of the real OutbreakStep +
// PopulationStore, then the O1 exit gate. Usage: dotnet run -c Release -- <outDir>. Exit 1 = gate failed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Zombera.Systems;
using Zombera.World.Population;

namespace Zombera.OutbreakLab
{
    internal sealed class LabReport
    {
        public int[] seeds;
        public int days;
        public double elapsedSeconds, budgetSeconds;
        public Dictionary<string, bool> gates = new();
        public bool pass;
        public List<CapHarness.Result> capRuns;
        public string hordeManager ="compile-linked only (MonoBehaviour on native UnityEngine.Random)";
        public List<SeedRun> runs;
    }

    internal static class Program
    {
        private static readonly int[] Seeds = { 1, 2, 3, 4, 5 };
        internal static readonly int[] Tiers =
            { MaterializationBudget.Low, MaterializationBudget.Mid, MaterializationBudget.High, MaterializationBudget.Top };
        private static readonly int[] HeatmapDays = { 1, 7, 14, 30 };
        internal const int Days = 30;
        private const double BudgetSeconds = 5.0;
        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, IncludeFields = true };

        private static int Main(string[] args)
        {
            var outDir = args.Length > 0 ? args[0] : Path.Combine("obj", "run");
            Directory.CreateDirectory(outDir);
            OutbreakGateRules.ResetDefaults();
            if (args.Length == 2 && args[1] == "--million") return MillionRun.Run(outDir);
            var clock = Stopwatch.StartNew();
            var runs = Seeds.Select(seed => OutbreakSweep.Run(seed, Days, HeatmapDays)).ToList();
            clock.Stop();
            var replay = OutbreakSweep.Run(Seeds[0], Days, HeatmapDays);
            var report = BuildReport(runs, replay, clock.Elapsed.TotalSeconds);
            foreach (var day in HeatmapDays) Heatmap.Write(runs[0], day, Path.Combine(outDir, $"heatmap-day{day}.png"));
            Heatmap.WriteZones(runs[0], Path.Combine(outDir, "heatmap-zones.png"));
            File.WriteAllText(Path.Combine(outDir, "metrics.json"), JsonSerializer.Serialize(report, Json));
            PrintSummary(report);
            return report.pass ? 0 : 1;
        }

        private static LabReport BuildReport(List<SeedRun> runs, SeedRun replay, double seconds)
        {
            var report = new LabReport { seeds = Seeds, days = Days, elapsedSeconds = seconds, budgetSeconds = BudgetSeconds, runs = runs };
            report.gates["under_5s_for_5_seeds"] = seconds < BudgetSeconds;
            report.gates["zero_nan"] = runs.All(r => r.nanCount == 0);
            report.gates["person_id_conservation"] = runs.All(r => r.conservationDiff == 0 && r.idViolations == 0);
            report.gates["deterministic_replay"] = JsonSerializer.Serialize(replay.days, Json) == JsonSerializer.Serialize(runs[0].days, Json);
            // Guards against a vacuous pass: the outbreak must actually seed and turn people.
            report.gates["outbreak_ran"] = runs.All(r => r.days[^1].seeded > 0 && r.days[^1].turned > 0);
            report.gates["audit_catches_faults"] = OutbreakSweep.AuditSelfCheck();
            // O2: hordes must actually form, or a zero-violation pass is vacuous.
            report.gates["horde_claims_conserved"] = runs.All(r => r.hordeViolations == 0 && r.hordesFormed > 0);
            report.gates["horde_audit_catches_faults"] = HordeLab.AuditSelfCheck();
            report.gates["claim_api_contract"] = HordeLab.ContractCheck();
            // O3: noise must actually flow and pull hordes, or a closed ledger is vacuous.
            report.gates["noise_sums_conserved"] = runs.All(r => r.noiseLedgerError < 1e-6 && r.days[^1].noiseSubmitted > 0);
            report.gates["noise_decay_deterministic"] = HordeLab.NoiseDecayCheck();
            report.gates["zone_lookup_matches_reference"] = HordeLab.ZoneLookupCheck();
            report.gates["migration_toward_loudest_zone"] = HordeLab.MigrationCheck()
                && runs.All(r => r.maxHordeStep <= 8f && r.attractedSteps > 0);
            // O3 horde rules: each gate is a hand-built check, and o3_rules_catch_faults breaks each rule.
            report.gates["dense_sparse_area_ratio_35_65"] = HordeLab.SplitCheck();
            report.gates["drift_stays_on_cell_graph"] =
                runs.All(r => r.graphViolations == 0 && r.waypointMoves > 0) && HordeLab.GraphCheck();
            report.gates["attraction_hold_by_radius"] = HordeLab.HoldCheck();
            report.gates["returns_home_after_2min_quiet"] = HordeLab.ReturnCheck();
            report.gates["merge_within_25m_preserves_total"] = runs.All(r => r.merges > 0) && HordeLab.MergeCheck();
            report.gates["o3_rules_catch_faults"] = HordeLab.RulesCatchFaults();
            // O4: Stage I-V triggers, the day-30 survivor band, the overrun threshold and the siege caller.
            report.gates["stage_i_to_v_fire_once_in_order"] = StageChecks.TriggersInOrder();
            report.gates["survivors_day30_band_5_20pct"] = StageChecks.SurvivorBand(runs);
            report.gates["overrun_needs_1_5x_defenders"] = StageChecks.OverrunThresholdCheck(float.MaxValue);
            report.gates["siege_hourly_conserved"] = HordeLab.SiegeCheck();
            report.gates["siege_wired_in_sweep"] = runs.All(r => r.sieges > 0 && r.siegeKills > 0 && r.hordeViolations == 0);
            report.gates["o4_rules_catch_faults"] = StageChecks.RulesCatchFaults();
            AddCapGates(report);
            report.pass = report.gates.Values.All(ok => ok);
            return report;
        }

        private static void AddCapGates(LabReport report)
        {
            report.capRuns = new List<CapHarness.Result>(Tiers.Length * report.seeds.Length);
            foreach (var cap in Tiers)
                foreach (var seed in report.seeds)
                    report.capRuns.Add(CapHarness.Run(seed, CapHarness.Legacy.None, cap));
            report.gates["cap_tier_never_exceeded"] = CapHarness.CapHeld(report.capRuns);
            report.gates["no_population_id_twice"] = CapHarness.NoDoubles(report.capRuns);
            report.gates["cap_core_contract"] = CapHarness.ContractCheck();
            report.gates["o5_cap_catches_faults"] = Tiers.All(cap => CapHarness.CatchesFaults(report.seeds[0], cap));
            report.gates["budget_tiers"] = CapHarness.BudgetTiersCheck();
        report.gates["ambient_ramp_follows_cap"] = CapHarness.RampFollowsCapCheck();
        }

        private static void PrintSummary(LabReport report)
        {
            Console.WriteLine($"outbreak-lab {(report.pass ? "PASS" : "FAIL")} {report.elapsedSeconds:F2}s/{report.budgetSeconds}s");
            foreach (var gate in report.gates) Console.WriteLine($"  {gate.Key}={gate.Value}");
            foreach (var cap in report.capRuns)
            {
                Console.WriteLine($"  cap {cap.cap} seed {cap.seed}: maxActive={cap.maxActive} violations={cap.capViolations} " +
                    $"doubles={cap.doubleSpawns} reRequests={cap.liveReRequests} refusals={cap.refusals} " +
                    $"ambient={cap.ambientSpawns} region={cap.regionSpawns} population={cap.populationSpawns}");
            }
            foreach (var run in report.runs)
            {
                var last = run.days[^1];
                Console.WriteLine($"  seed {run.seed}: persons={run.persons} day{last.day} alive={last.alive} sheltering={last.sheltering} " +
                    $"infected={last.infected + last.collapsed} turned={last.turned} dead={last.dead} overrun={last.overrunHouseholds} " +
                    $"hordesFormed={run.hordesFormed} claimed={last.claimed} crossings={last.cellCrossings} " +
                    $"hordeViolations={run.hordeViolations} {run.firstHordeViolation} " +
                    $"noise={last.noiseSubmitted:F1} attracted={run.attractedSteps} maxStep={run.maxHordeStep:F2} "
                    + $"merges={run.merges} waypoints={run.waypointMoves} offGraph={run.graphViolations} "
                    + $"denseTurned={run.denseTurnedShare:P0} survivors={run.survivorShare:P1} "
                    + $"sieges={run.sieges} siegeHours={run.siegeHours} siegeKills={run.siegeKills}");
            }
        }
    }
}
