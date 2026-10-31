// Summary output: camel-case JSON and a set of Markdown tables for the console numbers and invariants.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Zombera.RidingLab
{
    internal static class SummaryWriter
    {
        private static readonly string[] ScenarioOrder =
        {
            "headingslope", "treegrid", "gaits", "stamina", "slope", "river", "crash", "xp", "aim", "lance",
            "lance-tunnelling", "lance-friendly", "lance-recouch", "trample"
        };

        public static void WriteJson(string path, LabData data)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            File.WriteAllText(path, JsonSerializer.Serialize(data, options));
        }

        public static void WriteMarkdown(string path, LabData data)
        {
            var builder = new StringBuilder();
            builder.AppendLine("# Riding lab summary");
            builder.AppendLine();
            builder.AppendLine("Fixed step " + data.FixedStep + " s. Control mode: " + (data.Control ? "on" : "off")
                + ". Invariants: " + data.Passed + " passed, " + data.Failed + " failed.");
            builder.AppendLine();
            AppendInvariants(builder, data);
            AppendValues(builder, data);
            File.WriteAllText(path, builder.ToString());
        }

        private static void AppendInvariants(StringBuilder builder, LabData data)
        {
            builder.AppendLine("## Invariants");
            builder.AppendLine();
            builder.AppendLine("| Scenario | Level | Invariant | Result | Detail |");
            builder.AppendLine("|---|---:|---|---|---|");
            foreach (var scenario in data.Scenarios)
            {
                foreach (var invariant in scenario.Invariants)
                {
                    builder.AppendLine("| " + scenario.Name + " | " + scenario.Level + " | " + invariant.Name
                        + " | " + (invariant.Passed ? "PASS" : "FAIL") + " | " + invariant.Detail + " |");
                }
            }
        }

        private static void AppendValues(StringBuilder builder, LabData data)
        {
            builder.AppendLine();
            builder.AppendLine("## Scenario values");
            foreach (var name in ScenarioOrder)
            {
                var rows = Select(data, name);
                if (rows.Count == 0)
                {
                    continue;
                }

                var keys = Keys(rows);
                builder.AppendLine();
                builder.AppendLine("### " + name);
                builder.AppendLine();
                builder.Append("| Level |");
                foreach (var key in keys)
                {
                    builder.Append(" " + key + " |");
                }

                if (HasHits(rows))
                {
                    builder.Append(" hitOffsets |");
                }

                builder.AppendLine();
                builder.Append("|---:|");
                foreach (var key in keys)
                {
                    builder.Append("---:|");
                }

                if (HasHits(rows))
                {
                    builder.Append("---|");
                }

                builder.AppendLine();
                foreach (var row in rows)
                {
                    builder.Append("| " + row.Level + " |");
                    foreach (var key in keys)
                    {
                        builder.Append(" " + Cell(row, key) + " |");
                    }

                    if (HasHits(rows))
                    {
                        builder.Append(" " + HitCell(row) + " |");
                    }

                    builder.AppendLine();
                }
            }
        }

        private static List<ScenarioResult> Select(LabData data, string name)
        {
            var rows = new List<ScenarioResult>();
            foreach (var scenario in data.Scenarios)
            {
                if (scenario.Name == name)
                {
                    rows.Add(scenario);
                }
            }

            return rows;
        }

        private static List<string> Keys(List<ScenarioResult> rows)
        {
            var keys = new List<string>();
            foreach (var row in rows)
            {
                foreach (var key in row.Values.Keys)
                {
                    if (!keys.Contains(key))
                    {
                        keys.Add(key);
                    }
                }
            }

            return keys;
        }

        private static bool HasHits(List<ScenarioResult> rows)
        {
            foreach (var row in rows)
            {
                if (row.HitOffsets.Count > 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static string Cell(ScenarioResult row, string key)
        {
            return row.Values.TryGetValue(key, out var value) ? LabMath.Fmt(value) : "-";
        }

        private static string HitCell(ScenarioResult row)
        {
            if (row.HitOffsets.Count == 0)
            {
                return "-";
            }

            var text = new StringBuilder();
            for (var i = 0; i < row.HitOffsets.Count; i++)
            {
                if (i > 0)
                {
                    text.Append(", ");
                }

                text.Append(LabMath.Fmt(row.HitOffsets[i]));
            }

            return text.ToString();
        }
    }
}
