using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.InventoryLab
{
    internal static class ReportWriter
    {
        public const string SandboxOutcome =
            "Sandbox: `--residents <residents-final.ndjson>` feeds S6 the real per-house snapshot " +
            "(4,451 houses on seed 1 day 7); without it S6 uses the hand fixture.";

        public static void Write(string artifactDir, ScenarioReport report, int[] seeds)
        {
            Directory.CreateDirectory(artifactDir);
            WriteDistribution(Path.Combine(artifactDir, "distribution.csv"), report);
            WriteReport(Path.Combine(artifactDir, "lab-report.md"), report, seeds);
        }

        private static void WriteDistribution(string path, ScenarioReport report)
        {
            var builder = new StringBuilder();
            builder.AppendLine("kind,stage,meanCount,fillRatio");
            for (var i = 0; i < report.Distribution.Count; i++)
            {
                var row = report.Distribution[i];
                builder.Append(row.Kind).Append(',')
                    .Append(row.Stage).Append(',')
                    .Append(Format(row.MeanCount, "F3")).Append(',')
                    .Append(Format(row.FillRatio, "F5")).AppendLine();
            }

            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
        }

        private static void WriteReport(string path, ScenarioReport report, int[] seeds)
        {
            var builder = new StringBuilder();
            builder.AppendLine("# Inventory offline lab (I1 + I2)");
            builder.AppendLine();
            builder.Append("Seeds: `").Append(JoinSeeds(seeds)).AppendLine("`.");
            builder.Append("Runner: `dotnet run --project tools/offline-world/inventory-lab/InventoryLab.csproj -c Release -- --all --seeds ")
                .Append(JoinSeeds(seeds)).AppendLine("`.");
            builder.AppendLine();
            builder.AppendLine("## Scenarios");
            builder.AppendLine();
            builder.AppendLine("| ID | Scenario | Expectation | Result | Detail |");
            builder.AppendLine("|---|---|---|---|---|");
            for (var id = 0; id <= 9; id++)
            {
                AddResult(builder, report.Find("S" + id));
            }

            builder.AppendLine();
            builder.AppendLine("## S2 distribution (mean item count / fill ratio)");
            builder.AppendLine();
            builder.AppendLine("| Kind | PreOutbreak | Outbreak | Collapse |");
            builder.AppendLine("|---|---:|---:|---:|");
            var kinds = new string[report.Distribution.Count / 3];
            var kindCount = 0;
            for (var i = 0; i < report.Distribution.Count; i += 3)
            {
                kinds[kindCount++] = report.Distribution[i].Kind;
            }

            for (var k = 0; k < kindCount; k++)
            {
                var pre = FindRow(report, kinds[k], "PreOutbreak");
                var outbreak = FindRow(report, kinds[k], "Outbreak");
                var collapse = FindRow(report, kinds[k], "Collapse");
                builder.Append("| ").Append(kinds[k]).Append(" | ")
                    .Append(Cell(pre)).Append(" | ")
                    .Append(Cell(outbreak)).Append(" | ")
                    .Append(Cell(collapse)).AppendLine(" |");
            }

            builder.AppendLine();
            builder.AppendLine(SandboxOutcome);
            builder.AppendLine();
            builder.AppendLine("Distribution CSV: `distribution.csv`.");
            File.WriteAllText(path, builder.ToString(), new UTF8Encoding(false));
        }

        private static void AddResult(StringBuilder builder, ScenarioResult result)
        {
            if (result == null)
            {
                return;
            }

            var marker = result.Passed ? "PASS" : "FAIL";
            if (result.Id == "S0")
            {
                marker += " (expected)";
            }

            builder.Append("| ").Append(result.Id).Append(" | ")
                .Append(result.Name).Append(" | ")
                .Append(result.Expectation).Append(" | ")
                .Append(marker).Append(" | ")
                .Append(result.Detail).AppendLine(" |");
        }

        private static DistributionRow FindRow(ScenarioReport report, string kind, string stage)
        {
            for (var i = 0; i < report.Distribution.Count; i++)
            {
                if (report.Distribution[i].Kind == kind &&
                    report.Distribution[i].Stage == stage)
                {
                    return report.Distribution[i];
                }
            }

            return null;
        }

        private static string Cell(DistributionRow row)
        {
            return row == null
                ? "-"
                : Format(row.MeanCount, "F2") + " / " + Format(row.FillRatio, "F4");
        }

        private static string JoinSeeds(int[] seeds)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < seeds.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }

                builder.Append(seeds[i].ToString(CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }

        private static string Format(double value, string format)
        {
            return value.ToString(format, CultureInfo.InvariantCulture);
        }
    }
}
