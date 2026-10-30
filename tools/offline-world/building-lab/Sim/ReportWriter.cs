// ReportWriter.cs — stable, invariant JSON for per-scenario details and the suite report.
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Zombera.BuildingLab.Sim
{
    public sealed class ScenarioReportEntry
    {
        public string Name;
        public string Kind;
        public string Verdict = "fail";
        public bool ExpectFail;
        public bool AsExpected;
        public string Error;
        public int Passed;
        public int Failed;
        public IReadOnlyList<AssertionResult> Assertions;
        public IReadOnlyList<Metric> Metrics;
        public IReadOnlyList<string> Frames;
    }

    public static class ReportWriter
    {
        public static void WriteScenario(string path, ScenarioReportEntry entry)
        {
            var json = new StringBuilder();
            json.Append("{\n");
            json.Append("  \"name\": ").Append(Quote(entry.Name)).Append(",\n");
            json.Append("  \"kind\": ").Append(Quote(entry.Kind)).Append(",\n");
            json.Append("  \"verdict\": ").Append(Quote(entry.Verdict)).Append(",\n");
            json.Append("  \"expectFail\": ").Append(Bool(entry.ExpectFail)).Append(",\n");
            json.Append("  \"asExpected\": ").Append(Bool(entry.AsExpected)).Append(",\n");
            if (entry.Error != null) json.Append("  \"error\": ").Append(Quote(entry.Error)).Append(",\n");
            json.Append("  \"passed\": ").Append(entry.Passed).Append(",\n");
            json.Append("  \"failed\": ").Append(entry.Failed).Append(",\n");
            json.Append("  \"assertions\": ");
            WriteAssertions(json, entry.Assertions);
            json.Append(",\n  \"metrics\": ");
            WriteMetrics(json, entry.Metrics);
            json.Append(",\n  \"frames\": ");
            WriteStrings(json, entry.Frames);
            json.Append("\n}\n");
            File.WriteAllText(path, json.ToString());
        }

        public static void WriteSuite(string path, IReadOnlyList<ScenarioReportEntry> entries)
        {
            var json = new StringBuilder();
            json.Append("{\n  \"scenarios\": [\n");
            for (int i = 0; i < entries.Count; i++)
            {
                ScenarioReportEntry entry = entries[i];
                json.Append("    {\"name\": ").Append(Quote(entry.Name))
                    .Append(", \"kind\": ").Append(Quote(entry.Kind))
                    .Append(", \"verdict\": ").Append(Quote(entry.Verdict))
                    .Append(", \"expectFail\": ").Append(Bool(entry.ExpectFail))
                    .Append(", \"asExpected\": ").Append(Bool(entry.AsExpected))
                    .Append(", \"passed\": ").Append(entry.Passed)
                    .Append(", \"failed\": ").Append(entry.Failed)
                    .Append(", \"frames\": ").Append(entry.Frames == null ? 0 : entry.Frames.Count);
                if (entry.Error != null) json.Append(", \"error\": ").Append(Quote(entry.Error));
                json.Append('}');
                json.Append(i + 1 < entries.Count ? ",\n" : "\n");
            }
            int passed = 0;
            int assertions = 0;
            int failedAssertions = 0;
            int unexpected = 0;
            foreach (ScenarioReportEntry entry in entries)
            {
                if (entry.Verdict == "pass") passed++;
                assertions += entry.Passed + entry.Failed;
                failedAssertions += entry.Failed;
                if (!entry.AsExpected) unexpected++;
            }
            json.Append("  ],\n  \"totals\": {\"scenarios\": ").Append(entries.Count)
                .Append(", \"passed\": ").Append(passed)
                .Append(", \"failed\": ").Append(entries.Count - passed)
                .Append(", \"unexpected\": ").Append(unexpected)
                .Append(", \"assertions\": ").Append(assertions)
                .Append(", \"failedAssertions\": ").Append(failedAssertions)
                .Append("}\n}\n");
            File.WriteAllText(path, json.ToString());
        }

        private static void WriteAssertions(StringBuilder json, IReadOnlyList<AssertionResult> assertions)
        {
            json.Append('[');
            if (assertions == null || assertions.Count == 0)
            {
                json.Append(']');
                return;
            }
            json.Append('\n');
            for (int i = 0; i < assertions.Count; i++)
            {
                AssertionResult assertion = assertions[i];
                json.Append("    {\"metric\": ").Append(Quote(assertion.Metric))
                    .Append(", \"expected\": ").Append(Quote(assertion.Expected))
                    .Append(", \"pass\": ").Append(Bool(assertion.Pass))
                    .Append(", \"measured\": ").Append(Quote(assertion.Measured))
                    .Append(", \"detail\": ").Append(Quote(assertion.Detail)).Append('}')
                    .Append(i + 1 < assertions.Count ? ",\n" : "\n");
            }
            json.Append("  ]");
        }

        private static void WriteMetrics(StringBuilder json, IReadOnlyList<Metric> metrics)
        {
            json.Append('[');
            if (metrics == null || metrics.Count == 0)
            {
                json.Append(']');
                return;
            }
            json.Append('\n');
            for (int i = 0; i < metrics.Count; i++)
            {
                json.Append("    {\"metric\": ").Append(Quote(metrics[i].Key))
                    .Append(", \"value\": ").Append(Quote(metrics[i].Value)).Append('}')
                    .Append(i + 1 < metrics.Count ? ",\n" : "\n");
            }
            json.Append("  ]");
        }

        private static void WriteStrings(StringBuilder json, IReadOnlyList<string> values)
        {
            json.Append('[');
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    if (i > 0) json.Append(", ");
                    json.Append(Quote(values[i]));
                }
            }
            json.Append(']');
        }

        private static string Bool(bool value) => value ? "true" : "false";

        public static string Quote(string value)
        {
            if (value == null) return "null";
            var builder = new StringBuilder(value.Length + 2);
            builder.Append('"');
            foreach (char c in value)
            {
                if (c == '"' || c == '\\') builder.Append('\\').Append(c);
                else if (c == '\n') builder.Append("\\n");
                else if (c == '\r') builder.Append("\\r");
                else if (c == '\t') builder.Append("\\t");
                else if (c < ' ') builder.Append(' ');
                else builder.Append(c);
            }
            builder.Append('"');
            return builder.ToString();
        }
    }
}
