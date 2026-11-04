using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.BuildingGenLab
{
    /// <summary>Per-rule tally. Counts are over buildings; offenders are distinct building labels.</summary>
    public sealed class RuleStat
    {
        public string Name = string.Empty;
        public int Checked;
        public int Offenders;
        public int Violations;
        public string First = string.Empty;
        public string Verdict = "pass";
        public List<string> OffenderLabels = new();
        public List<int> Seeds = new();
    }

    /// <summary>
    ///     Writes report.json, violations.txt and configs.txt. Manual JSON so key order is fixed and the
    ///     output is byte-identical between runs: no timestamps, invariant culture, sorted collections.
    /// </summary>
    public static class ReportWriter
    {
        public static List<RuleStat> BuildStats(IReadOnlyList<IPlanRule> rules, List<BuildingRun> runs,
            KnownIssues known)
        {
            var byRule = new Dictionary<string, List<Violation>>(StringComparer.Ordinal);
            foreach (var run in runs)
            foreach (var violation in run.Violations)
            {
                if (!byRule.TryGetValue(violation.Rule, out var list))
                    byRule[violation.Rule] = list = new List<Violation>();
                list.Add(violation);
            }

            var stats = new List<RuleStat>(rules.Count);
            foreach (var rule in rules)
            {
                var stat = new RuleStat { Name = rule.Name };
                stat.Checked = rule.Name == PlanWideRules.Computes || rule is PlanDeterministicRule
                    ? runs.Count
                    : CountComputed(runs);
                byRule.TryGetValue(rule.Name, out var found);
                Fill(stat, found, known);
                stats.Add(stat);
            }

            return stats;
        }

        private static int CountComputed(List<BuildingRun> runs)
        {
            var count = 0;
            foreach (var run in runs)
                if (run.Computed)
                    count++;
            return count;
        }

        private static void Fill(RuleStat stat, List<Violation> found, KnownIssues known)
        {
            var labels = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var seeds = new SortedSet<int>();
            if (found != null)
            {
                stat.Violations = found.Count;
                foreach (var violation in found)
                {
                    if (string.IsNullOrEmpty(stat.First))
                        stat.First = violation.Label;
                    if (seen.Add(violation.Label))
                        labels.Add(violation.Label);
                    seeds.Add(violation.Seed);
                }
            }

            labels.Sort(StringComparer.Ordinal);
            stat.OffenderLabels = labels;
            stat.Offenders = labels.Count;
            stat.Seeds = new List<int>(seeds);

            if (known.Contains(stat.Name))
                stat.Verdict = stat.Violations > 0 ? "expected-fail" : "unexpected-pass";
            else
                stat.Verdict = stat.Violations > 0 ? "fail" : "pass";
        }

        public static void WriteReport(string outDir, List<RuleStat> stats, List<BuildingRun> runs,
            List<string> configs, List<int> seeds, string mode)
        {
            var sb = new StringBuilder(64 * 1024);
            sb.Append("{\n");
            sb.Append("  \"mode\": ").Append(Quote(mode)).Append(",\n");
            sb.Append("  \"configCount\": ").Append(configs.Count).Append(",\n");
            sb.Append("  \"buildings\": ").Append(runs.Count).Append(",\n");
            AppendStringArray(sb, "configs", configs, 2);
            sb.Append("  \"seeds\": [");
            for (var i = 0; i < seeds.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(seeds[i].ToString(CultureInfo.InvariantCulture));
            }

            sb.Append("],\n");
            sb.Append("  \"rules\": [\n");
            for (var i = 0; i < stats.Count; i++)
            {
                AppendStat(sb, stats[i]);
                sb.Append(i == stats.Count - 1 ? "\n" : ",\n");
            }

            sb.Append("  ],\n");
            AppendTallies(sb, "ledger", TallyLedger(runs));
            sb.Append(",\n");
            AppendTallies(sb, "warnings", TallyWarnings(runs));
            sb.Append("\n}\n");
            File.WriteAllText(Path.Combine(outDir, "report.json"), sb.ToString(), new UTF8Encoding(false));
        }

        private static void AppendStat(StringBuilder sb, RuleStat stat)
        {
            sb.Append("    {\"rule\": ").Append(Quote(stat.Name));
            sb.Append(", \"checked\": ").Append(stat.Checked.ToString(CultureInfo.InvariantCulture));
            sb.Append(", \"offenders\": ").Append(stat.Offenders.ToString(CultureInfo.InvariantCulture));
            sb.Append(", \"violations\": ").Append(stat.Violations.ToString(CultureInfo.InvariantCulture));
            sb.Append(", \"verdict\": ").Append(Quote(stat.Verdict));
            sb.Append(", \"offenderLabels\": ");
            AppendArray(sb, stat.OffenderLabels);
            sb.Append(", \"seeds\": [");
            for (var i = 0; i < stat.Seeds.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(stat.Seeds[i].ToString(CultureInfo.InvariantCulture));
            }

            sb.Append("]}");
        }

        private static void AppendStringArray(StringBuilder sb, string key, List<string> values, int indent)
        {
            sb.Append(' ', indent).Append(Quote(key)).Append(": ");
            AppendArray(sb, values);
            sb.Append(",\n");
        }

        private static void AppendArray(StringBuilder sb, List<string> values)
        {
            sb.Append('[');
            for (var i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Quote(values[i]));
            }

            sb.Append(']');
        }

        private static void AppendTallies(StringBuilder sb, string key, List<KeyValuePair<string, int>> tallies)
        {
            sb.Append("  ").Append(Quote(key)).Append(": [");
            for (var i = 0; i < tallies.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append('{').Append(Quote(key == "ledger" ? "note" : "warning")).Append(": ")
                  .Append(Quote(tallies[i].Key)).Append(", \"count\": ")
                  .Append(tallies[i].Value.ToString(CultureInfo.InvariantCulture)).Append('}');
            }

            sb.Append(']');
        }

        public static List<KeyValuePair<string, int>> TallyLedger(List<BuildingRun> runs)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var run in runs)
            foreach (var note in run.First?.LedgerNotes ?? new List<string>())
            {
                var key = LedgerKey(note);
                counts.TryGetValue(key, out var count);
                counts[key] = count + 1;
            }

            return Sorted(counts);
        }

        public static List<KeyValuePair<string, int>> TallyWarnings(List<BuildingRun> runs)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var run in runs)
            foreach (var warning in run.First?.Warnings ?? new List<string>())
            {
                var text = warning ?? string.Empty;
                var key = text.Length <= 60 ? text : text.Substring(0, 60);
                counts.TryGetValue(key, out var count);
                counts[key] = count + 1;
            }

            return Sorted(counts);
        }

        private static string LedgerKey(string note)
        {
            if (string.IsNullOrWhiteSpace(note))
                return "(empty)";
            var index = note.IndexOf("rule=", StringComparison.Ordinal);
            var start = index >= 0 ? index + "rule=".Length : 0;
            var end = start;
            while (end < note.Length && !char.IsWhiteSpace(note[end]))
                end++;
            return end > start ? note.Substring(start, end - start) : "(unkeyed)";
        }

        private static List<KeyValuePair<string, int>> Sorted(Dictionary<string, int> counts)
        {
            var list = new List<KeyValuePair<string, int>>(counts);
            list.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            return list;
        }

        public static void WriteViolations(string outDir, List<BuildingRun> runs)
        {
            var lines = new List<string>();
            foreach (var run in runs)
            foreach (var violation in run.Violations)
                lines.Add(FormatViolation(violation));

            lines.Sort(StringComparer.Ordinal);
            File.WriteAllLines(Path.Combine(outDir, "violations.txt"), lines, new UTF8Encoding(false));
        }

        /// <summary>One text dump per building: the signature, the violation lines, then the room grids.</summary>
        public static void WriteDumps(string outDir, List<BuildingRun> runs, bool failuresOnly)
        {
            var dir = Path.Combine(outDir, "plans-txt");
            Directory.CreateDirectory(dir);
            foreach (var run in runs)
            {
                if (failuresOnly && run.Violations.Count == 0)
                    continue;
                var sb = new StringBuilder(8 * 1024);
                sb.Append(run.First.Signature());
                foreach (var violation in run.Violations)
                    sb.Append(FormatViolation(violation)).Append('\n');
                AppendGrids(sb, run.First);
                var name = PlanRenderer.SafeLabel(run.ConfigKey) + "_s" + run.First.Seed + ".txt";
                File.WriteAllText(Path.Combine(dir, name), sb.ToString(), new UTF8Encoding(false));
            }
        }

        private static void AppendGrids(StringBuilder sb, PlanView plan)
        {
            foreach (var level in plan.Levels)
                AppendGrid(sb, level);
        }

        private static void AppendGrid(StringBuilder sb, LevelView level)
        {
            sb.Append("GRID level=").Append(level.Level).Append(" size=").Append(level.Width).Append('x')
              .Append(level.Depth).Append('\n');
            if (level.RoomAt == null)
            {
                sb.Append("grid=null\n");
                return;
            }

            var gridWidth = level.RoomAt.GetLength(0);
            var gridDepth = level.RoomAt.GetLength(1);
            for (var iz = level.Depth - 1; iz >= 0; iz--)
            {
                sb.Append("iz=").Append(iz).Append(':');
                for (var ix = 0; ix < level.Width; ix++)
                {
                    var room = ix < gridWidth && iz < gridDepth ? level.RoomAt[ix, iz] : -1;
                    sb.Append(' ').Append(room >= 0 ? room.ToString(CultureInfo.InvariantCulture) : ".");
                }

                sb.Append('\n');
            }

            sb.Append("legend=");
            for (var i = 0; i < level.Rooms.Count; i++)
            {
                if (i > 0)
                    sb.Append(' ');
                sb.Append(level.Rooms[i].Index).Append('=').Append(level.Rooms[i].Type);
            }

            sb.Append(level.Rooms.Count == 0 ? "(none)" : string.Empty).Append('\n');
        }

        public static string FormatViolation(Violation violation) =>
            violation.Rule + "," + violation.Label + "," +
            violation.Seed.ToString(CultureInfo.InvariantCulture) + "," +
            violation.Level.ToString(CultureInfo.InvariantCulture) + "," +
            Sanitize(violation.Detail);

        public static void WriteConfigs(string outDir, List<string> configs) =>
            File.WriteAllLines(Path.Combine(outDir, "configs.txt"), configs, new UTF8Encoding(false));

        private static string Sanitize(string value) =>
            (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Replace(',', ';').Trim();

        private static string Quote(string value)
        {
            var sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            foreach (var ch in value ?? string.Empty)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                            sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(ch);
                        break;
                }
            }

            sb.Append('"');
            return sb.ToString();
        }
    }
}
