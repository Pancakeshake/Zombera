// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\ReportTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Writes tools\offline-combat\results\matrix.md: the scenario x oracle table, the survivor's observed
    ///     attack rate against the allowed rate, and the first failure message of every failing oracle.
    ///     Always passes: it is the reporting surface, not a verdict.
    /// </summary>
    [TestFixture]
    public sealed class ReportTests
    {
        [Test]
        [Category("Report")]
        public void Report_WriteScenarioMatrix()
        {
            var builder = new StringBuilder();
            builder.AppendLine("# Offline combat oracle matrix");
            builder.AppendLine();
            builder.AppendLine($"Seed {ScenarioMatrix.Seed}. Each cell aggregates 6 frame profiles x 3 timeScales " +
                               $"({CombatSim.DefaultDurationSeconds:0} s scaled per run).");
            builder.AppendLine();
            builder.AppendLine("| scenario | unit under test | its attacks/s | allowed/s | O1 | O2 | O3 | O4 |");
            builder.AppendLine("|---|---|---|---|---|---|---|---|");

            foreach (var scenario in new[] { Scenario.S1, Scenario.S2, Scenario.S3, Scenario.S4 })
            {
                var audit = ScenarioMatrix.Audit(scenario);
                var first = ScenarioMatrix.Get(scenario, FrameProfile.Fixed(60), 1f);
                var kindName = SwingTable.Name(CombatRecorder.KindOf(first.Survivor));
                builder.AppendLine(
                    $"| {scenario} | {kindName} | {audit.SurvivorObservedPerSecond:0.00} | {audit.SurvivorAllowedPerSecond:0.00} | " +
                    $"{Verdict(audit.O1)} | {Verdict(audit.O2)} | {Verdict(audit.O3)} | {Verdict(audit.O4)} |");
            }

            builder.AppendLine();
            builder.AppendLine("| oracle | result | summary |");
            builder.AppendLine("|---|---|---|");
            builder.AppendLine($"| O5 pair dedupe | {Verdict(Oracles.O5(ScenarioMatrix.Seed))} | {Escape(Oracles.O5(ScenarioMatrix.Seed).Summary)} |");
            var o6 = ScenarioMatrix.O6();
            builder.AppendLine($"| O6 time scale | {Verdict(o6)} | {Escape(o6.Summary)} |");

            builder.AppendLine();
            builder.AppendLine("## Worst observed per scenario and oracle");
            foreach (var scenario in new[] { Scenario.S1, Scenario.S2, Scenario.S3, Scenario.S4 })
            {
                var audit = ScenarioMatrix.Audit(scenario);
                foreach (var check in audit.All)
                    builder.AppendLine($"- {scenario} {check.Oracle}: {Escape(check.Summary)}");
            }

            builder.AppendLine();
            builder.AppendLine("## First failure message per failing oracle");
            foreach (var scenario in new[] { Scenario.S1, Scenario.S2, Scenario.S3, Scenario.S4 })
            {
                var audit = ScenarioMatrix.Audit(scenario);
                foreach (var check in audit.All)
                    if (!check.Pass)
                        builder.AppendLine($"- **{scenario} {check.Oracle}**: {Escape(check.FirstFailure)}");
            }

            var o5 = Oracles.O5(ScenarioMatrix.Seed);
            if (!o5.Pass) builder.AppendLine($"- **O5**: {Escape(o5.FirstFailure)}");
            if (!o6.Pass) builder.AppendLine($"- **O6**: {Escape(o6.FirstFailure)}");

            var directory = Environment.GetEnvironmentVariable("OFFLINE_COMBAT_RESULTS")
                            ?? Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "results"));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "matrix.md");
            File.WriteAllText(path, builder.ToString());
            TestContext.WriteLine($"matrix written to {path}");
        }

        private static string Verdict(OracleCheck check) => check.Pass ? "PASS" : "**FAIL**";

        private static string Escape(string value) => (value ?? string.Empty).Replace("|", "\\|");
    }
}
