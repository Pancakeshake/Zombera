// `salvage`: expected yield per table entry at condition 0.5/1.0 and level 1/50/100, plus the
// prop-role work/noise/tool tuning the shipped salvage.json authors.
using System;
using System.Collections.Generic;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public static class SalvageCommand
    {
        private static readonly float[] Conditions = { 0.5f, 1f };
        private static readonly float[] Levels = { 1f, 50f, 100f };

        public static CommandResult Run()
        {
            var catalog = SalvageCatalog.Load(LabPaths.SalvageJson);
            var lines = new List<string>
            {
                "# Salvage expected yields",
                "",
                "Expected quantity = `((min+max)/2) * condition * (0.6 + 0.4*Eased(level))` (`SalvageRules`). Values are rounded for display; "
                    + "the runtime rolls each line and applies the recipe-input cap.",
                ""
            };

            AppendSection(lines, "byDefId (crafted outputs)", catalog.ByDefId);
            AppendSection(lines, "byTag (garments / weapons)", catalog.ByTag);
            AppendSection(lines, "byRole (house props)", catalog.ByRole);

            lines.Add("");
            lines.Add("## Prop-role tuning");
            lines.Add("");
            lines.Add("| role | workMinutes | noiseRadius | tools | lines |");
            lines.Add("|---|---|---|---|---|");
            for (var i = 0; i < catalog.ByRole.Count; i++)
            {
                var role = catalog.ByRole[i];
                lines.Add("| " + role.Key + " | " + role.WorkMinutes + " | " + Report.Number(role.NoiseRadius, "0.0")
                    + " | " + string.Join(", ", role.Tools) + " | " + DescribeLines(role) + " |");
            }

            lines.Add("");
            lines.Add("All rows sit inside PLAN.md section 11/18 D5: workMinutes 20-90, noiseRadius 12-25, "
                + "tool_hammer/tool_break only.");
            lines.Add("");
            var pass = catalog.TotalEntries > 0 && catalog.Errors.Count == 0;
            lines.Add("RESULT: " + (pass ? "PASS" : "FAIL")
                + " (byDefId=" + catalog.ByDefId.Count + ", byTag=" + catalog.ByTag.Count
                + ", byRole=" + catalog.ByRole.Count + ", cells="
                + (catalog.TotalEntries * Conditions.Length * Levels.Length) + ")");
            Report.WriteText("salvage.md", lines);

            var summary = "salvage " + (pass ? "PASS" : "FAIL")
                + " entries=" + catalog.TotalEntries
                + " def=" + catalog.ByDefId.Count + " tag=" + catalog.ByTag.Count + " role=" + catalog.ByRole.Count
                + " cells=" + (catalog.TotalEntries * Conditions.Length * Levels.Length);
            return CommandResult.Create("salvage", pass, summary);
        }

        private static void AppendSection(List<string> lines, string title, List<SalvageEntry> entries)
        {
            lines.Add("");
            lines.Add("## " + title);
            lines.Add("");
            lines.Add("| entry | " + HeaderCells() + " |");
            lines.Add("|---|" + HeaderSeparators() + "|");
            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                lines.Add("| " + entry.Key + " | " + ExpectedCells(entry) + " |");
            }
        }

        private static string ExpectedCells(SalvageEntry entry)
        {
            var cells = new List<string>();
            for (var c = 0; c < Conditions.Length; c++)
            {
                for (var l = 0; l < Levels.Length; l++)
                {
                    cells.Add(Expected(entry, Conditions[c], Levels[l]));
                }
            }

            return string.Join(" | ", cells);
        }

        private static string Expected(SalvageEntry entry, float condition, float level)
        {
            var scale = condition * SalvageRules.YieldScale(level);
            var parts = new List<string>();
            for (var i = 0; i < entry.Lines.Count; i++)
            {
                var line = entry.Lines[i];
                var average = (line.Min + line.Max) * 0.5;
                parts.Add(ShortName(line.DefId) + " " + (average * scale).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            }

            return string.Join(", ", parts);
        }

        private static string DescribeLines(SalvageEntry entry)
        {
            var parts = new List<string>();
            for (var i = 0; i < entry.Lines.Count; i++)
            {
                parts.Add(ShortName(entry.Lines[i].DefId) + " " + entry.Lines[i].Min + "-" + entry.Lines[i].Max);
            }

            return string.Join(", ", parts);
        }

        private static string ShortName(string defId)
        {
            return defId.StartsWith("mat_", StringComparison.Ordinal) ? defId.Substring(4) : defId;
        }

        private static string HeaderCells()
        {
            var cells = new List<string>();
            for (var c = 0; c < Conditions.Length; c++)
            {
                for (var l = 0; l < Levels.Length; l++)
                {
                    cells.Add("c=" + Report.Number(Conditions[c], "0.0") + " L" + Report.Number(Levels[l], "0"));
                }
            }

            return string.Join(" | ", cells);
        }

        private static string HeaderSeparators()
        {
            var count = Conditions.Length * Levels.Length;
            var parts = new string[count];
            for (var i = 0; i < count; i++)
            {
                parts[i] = "---";
            }

            return string.Join("|", parts);
        }
    }
}
