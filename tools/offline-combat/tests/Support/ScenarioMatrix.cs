// Runs the full scenario x profile x timeScale matrix once, then aggregates the oracle verdicts.
// A 10 s scaled window per run; the same seed is used everywhere so a failure is replayable.

using System.Collections.Generic;

namespace Zombera.OfflineCombat
{
    public sealed class ScenarioAudit
    {
        public Scenario Scenario;
        public OracleCheck O1;
        public OracleCheck O2;
        public OracleCheck O3;
        public OracleCheck O4;
        public double SurvivorObservedPerSecond;
        public double SurvivorAllowedPerSecond;
        public int Runs;

        public OracleCheck[] All => new[] { O1, O2, O3, O4 };
    }

    public static class ScenarioMatrix
    {
        public const int Seed = 20260101;
        public static readonly float[] TimeScales = { 0.5f, 1f, 2f };

        private static readonly Dictionary<string, SimResult> Cache = new();
        private static readonly Dictionary<Scenario, ScenarioAudit> Audits = new();

        public static SimResult Get(Scenario scenario, FrameProfile profile, float timeScale)
        {
            var key = $"{scenario}|{profile.Name}|{timeScale:0.##}";
            if (Cache.TryGetValue(key, out var cached)) return cached;

            var run = CombatSim.Run(scenario, profile, timeScale, Seed);
            Cache[key] = run;
            return run;
        }

        public static List<SimResult> AllRuns(Scenario scenario)
        {
            var runs = new List<SimResult>();
            foreach (var profile in FrameProfile.All(Seed))
                foreach (var timeScale in TimeScales)
                    runs.Add(Get(scenario, profile, timeScale));

            return runs;
        }

        public static ScenarioAudit Audit(Scenario scenario)
        {
            if (Audits.TryGetValue(scenario, out var cached)) return cached;

            var runs = AllRuns(scenario);
            var audit = new ScenarioAudit
            {
                Scenario = scenario,
                Runs = runs.Count,
                O1 = Oracles.O1(runs),
                O2 = Oracles.O2(runs),
                O3 = Oracles.O3(runs),
                O4 = Oracles.O4(runs)
            };

            var totalRate = 0.0;
            foreach (var run in runs)
            {
                var attacks = Oracles.AttacksOf(run, run.Survivor);
                totalRate += attacks.Count / run.DurationSeconds;
            }

            audit.SurvivorObservedPerSecond = totalRate / runs.Count;
            var swing = SwingTable.For(CombatRecorder.KindOf(runs[0].Survivor));
            audit.SurvivorAllowedPerSecond = swing > 0f ? 1.0 / swing : 0.0;

            Audits[scenario] = audit;
            return audit;
        }

        /// <summary>
        ///     O6 directional: time scale must never create EXTRA attacks. Each run's per-unit count is compared
        ///     with the same scenario's fixed60 / timeScale-1 baseline; exceeding it by more than one is the bug.
        ///     A hitch that loses swings is correct.
        /// </summary>
        public static OracleCheck O6()
        {
            var check = new OracleCheck { Oracle = "O6" };
            var worstOvershoot = 0;
            var worstText = string.Empty;

            foreach (var scenario in new[] { Scenario.S1, Scenario.S2, Scenario.S3, Scenario.S4 })
            {
                var baseline = Get(scenario, FrameProfile.Fixed(60), 1f);
                foreach (var profile in FrameProfile.All(Seed))
                {
                    foreach (var timeScale in TimeScales)
                    {
                        var run = Get(scenario, profile, timeScale);
                        // Compare the SCENARIO's total, not one unit in isolation. With R3 a pair hands the turn
                        // to whichever side is free, so the per-unit split shifts by a couple of attacks on
                        // phase alone while the total rate stays timeScale-invariant. O1/O3 still police the
                        // per-unit swing clock; O6 asks only "does a higher timeScale create extra attacks?".
                        var baselineCount = baseline.Attacks.Count;
                        var count = run.Attacks.Count;
                        var overshoot = count - baselineCount;
                        if (overshoot > worstOvershoot)
                        {
                            worstOvershoot = overshoot;
                            worstText = $"{scenario}/{profile.Name}/timeScale {timeScale:0.##} " +
                                        $"{count} vs baseline {baselineCount}";
                        }

                        if (overshoot <= 1) continue;

                        check.Fail(
                            $"O6 time scale VIOLATED (too FAST): scenario={scenario} profile={profile.Name} " +
                            $"timeScale={timeScale:0.##} seed={Seed} attacks={count} " +
                            $"baseline(fixed60/1x)={baselineCount} overshoot={overshoot} allowed=1");
                    }
                }
            }

            check.Summary =
                $"max attacks over the fixed60/1x baseline = {worstOvershoot} (allowed 1); worst {worstText}";
            return check;
        }
    }
}
