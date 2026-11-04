// `quality`: seeded tier distribution at levels 1/10/25/50/75/100 for minLevel 0 and 25 recipes,
// station tier 1 vs 3 and tool tier 0 vs 2, with avg input tier Common. 10,000 rolls per cell.
using System;
using System.Collections.Generic;
using Zombera.Core;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class QualityRow
    {
        public int Level;
        public int MinLevel;
        public int StationTier;
        public int ToolTier;
        public int[] Counts = new int[5];
        public int Total;
    }

    public static class QualityCommand
    {
        private const int RollsPerCell = 10000;
        private static readonly int[] Levels = { 1, 10, 25, 50, 75, 100 };
        private static readonly int[] MinLevels = { 0, 25 };

        public static CommandResult Run()
        {
            var rows = new List<QualityRow>();
            var masterworkBelow50 = 0;
            var totalRolls = 0;
            for (var l = 0; l < Levels.Length; l++)
            {
                for (var m = 0; m < MinLevels.Length; m++)
                {
                    for (var station = 1; station <= 3; station += 2)
                    {
                        for (var tool = 0; tool <= 2; tool += 2)
                        {
                            var row = RollCell(Levels[l], MinLevels[m], station, tool);
                            rows.Add(row);
                            totalRolls += row.Total;
                            if (row.Level < CraftRules.MasterworkLevel)
                            {
                                masterworkBelow50 += row.Counts[4];
                            }
                        }
                    }
                }
            }

            var pass = masterworkBelow50 == 0;
            WriteReport(rows, masterworkBelow50, totalRolls);
            var summary = "quality " + (pass ? "PASS" : "FAIL")
                + " rolls=" + totalRolls
                + " rows=" + rows.Count
                + " masterworkBelow50=" + masterworkBelow50;
            return CommandResult.Create("quality", pass, summary);
        }

        private static QualityRow RollCell(int level, int minLevel, int stationTier, int toolTier)
        {
            var row = new QualityRow
            {
                Level = level,
                MinLevel = minLevel,
                StationTier = stationTier,
                ToolTier = toolTier
            };
            var seed = (level * 100000) + (minLevel * 1000) + (stationTier * 100) + toolTier + 17;
            var random = new SystemRandomSource(seed);
            for (var i = 0; i < RollsPerCell; i++)
            {
                var tier = CraftRules.RollQuality(
                    QualityMode.Rolled, level, 1f, stationTier, toolTier, minLevel, random);
                row.Counts[tier]++;
            }

            row.Total = RollsPerCell;
            return row;
        }

        private static void WriteReport(List<QualityRow> rows, int masterworkBelow50, int totalRolls)
        {
            var lines = new List<string>
            {
                "# Quality roll distribution — 10,000 seeded rolls per cell",
                "",
                "`CraftRules.RollQuality(Rolled, level, avgInputTier=1, stationTier, toolTier, minLevel, SystemRandomSource(seed))`.",
                "Masterwork additionally requires level >= " + CraftRules.MasterworkLevel + " (`CraftRules.TierForScore`).",
                "",
                "| level | minLevel | station | tool | Poor % | Common % | Good % | Excellent % | Masterwork % | Masterwork n |",
                "|---|---|---|---|---|---|---|---|---|---|"
            };

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                lines.Add("| " + row.Level + " | " + row.MinLevel + " | " + row.StationTier + " | " + row.ToolTier
                    + " | " + Report.Percent(row.Counts[0], row.Total, "0.0")
                    + " | " + Report.Percent(row.Counts[1], row.Total, "0.0")
                    + " | " + Report.Percent(row.Counts[2], row.Total, "0.0")
                    + " | " + Report.Percent(row.Counts[3], row.Total, "0.0")
                    + " | " + Report.Percent(row.Counts[4], row.Total, "0.0")
                    + " | " + row.Counts[4] + " |");
            }

            lines.Add("");
            lines.Add("**Masterwork below level 50: " + masterworkBelow50 + " rolls across " + totalRolls
                + " — " + (masterworkBelow50 == 0 ? "PASS (must be 0)" : "FAIL (must be 0)") + ".**");
            lines.Add("");
            lines.Add("RESULT: " + (masterworkBelow50 == 0 ? "PASS" : "FAIL")
                + " (rolls=" + totalRolls + ", cells=" + rows.Count + ")");
            Report.WriteText("quality.md", lines);
        }
    }
}
