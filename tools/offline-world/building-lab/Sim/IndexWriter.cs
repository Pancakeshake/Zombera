// IndexWriter.cs — a static, script-free review page: verdicts, assertions and key frames.
using System.Collections.Generic;
using System.Text;

namespace Zombera.BuildingLab.Sim
{
    public sealed class ScenarioIndexEntry
    {
        public string Name;
        public string Kind;
        public string Verdict;
        public string ExpectFail;
        public int Passed;
        public int Failed;
        public IReadOnlyList<AssertionResult> Assertions;
        public IReadOnlyList<Metric> Metrics;
        public IReadOnlyList<string> KeyFrames;
        public string ScenarioJson;
    }

    public static class IndexWriter
    {
        public static void Write(string path, IReadOnlyList<ScenarioIndexEntry> entries)
        {
            var html = new StringBuilder(entries.Count * 1100 + 1200);
            AppendHead(html);
            AppendVerdictTable(html, entries);
            foreach (ScenarioIndexEntry entry in entries) AppendScenario(html, entry);
            html.Append("</body></html>\n");
            System.IO.File.WriteAllText(path, html.ToString());
        }

        private static void AppendHead(StringBuilder html)
        {
            html.Append("<!doctype html>\n<html lang=\"en\"><head><meta charset=\"utf-8\">\n");
            html.Append("<title>building-lab run</title>\n<style>\n");
            html.Append("body{background:#121216;color:#d7d7dc;font:14px Consolas,monospace;margin:24px}\n");
            html.Append("h1{font-size:20px} h2{font-size:16px;margin:26px 0 6px;border-top:1px solid #2a2a32;padding-top:14px}\n");
            html.Append("table{border-collapse:collapse;margin:6px 0 10px} td,th{border:1px solid #33333c;padding:3px 7px;text-align:left;vertical-align:top}\n");
            html.Append(".pass{color:#6de08a}.fail{color:#e6504a}.expect{color:#e9c94a}\n");
            html.Append(".frames{display:flex;gap:12px;flex-wrap:wrap}.frames figure{margin:0}\n");
            html.Append(".frames img{max-width:360px;border:1px solid #3a3a46} figcaption{color:#9a9aa6;font-size:12px}\n");
            html.Append("details{margin:4px 0 8px} summary{cursor:pointer;color:#9a9aa6}\n");
            html.Append("</style></head><body>\n<h1>Building lab — scenario review</h1>\n");
        }

        private static void AppendVerdictTable(StringBuilder html, IReadOnlyList<ScenarioIndexEntry> entries)
        {
            int passes = 0;
            int unexpected = 0;
            foreach (ScenarioIndexEntry entry in entries)
            {
                if (entry.Verdict == "pass") passes++;
                if ((entry.Verdict == "pass") != (entry.ExpectFail != "true")) unexpected++;
            }
            html.Append("<p>").Append(entries.Count).Append(" scenarios, ").Append(passes)
                .Append(" passed, ").Append(unexpected).Append(" unexpected.</p>\n");
            html.Append("<table><tr><th>scenario</th><th>kind</th><th>verdict</th><th>expectFail</th><th>passed</th><th>failed</th></tr>\n");
            foreach (ScenarioIndexEntry entry in entries)
            {
                html.Append("<tr><td><a href=\"#").Append(Escape(entry.Name)).Append("\">").Append(Escape(entry.Name))
                    .Append("</a></td><td>").Append(Escape(entry.Kind))
                    .Append("</td><td class=\"").Append(entry.Verdict == "pass" ? "pass" : "fail").Append("\">")
                    .Append(Escape(entry.Verdict.ToUpperInvariant())).Append("</td><td>")
                    .Append(Escape(entry.ExpectFail)).Append("</td><td>").Append(entry.Passed)
                    .Append("</td><td>").Append(entry.Failed).Append("</td></tr>\n");
            }
            html.Append("</table>\n");
        }

        private static void AppendScenario(StringBuilder html, ScenarioIndexEntry entry)
        {
            html.Append("<section id=\"").Append(Escape(entry.Name)).Append("\"><h2>").Append(Escape(entry.Name))
                .Append(" <span class=\"").Append(entry.Verdict == "pass" ? "pass" : "fail").Append("\">")
                .Append(Escape(entry.Verdict.ToUpperInvariant())).Append("</span> ")
                .Append("<span class=\"expect\">(").Append(entry.Passed).Append(" passed / ")
                .Append(entry.Failed).Append(" failed");
            if (entry.ExpectFail == "true") html.Append(", expectFail");
            html.Append(")</span></h2>\n");
            AppendAssertions(html, entry.Assertions);
            AppendMetrics(html, entry.Metrics);
            if (!string.IsNullOrEmpty(entry.ScenarioJson))
                html.Append("<p><a href=\"").Append(Escape(entry.ScenarioJson)).Append("\">scenario.json</a></p>\n");
            AppendFrames(html, entry.KeyFrames);
            html.Append("</section>\n");
        }

        private static void AppendAssertions(StringBuilder html, IReadOnlyList<AssertionResult> assertions)
        {
            if (assertions == null || assertions.Count == 0)
            {
                html.Append("<p>no assertions</p>\n");
                return;
            }
            html.Append("<table><tr><th>metric</th><th>expected</th><th>pass</th><th>measured</th><th>detail</th></tr>\n");
            foreach (AssertionResult assertion in assertions)
            {
                html.Append("<tr><td>").Append(Escape(assertion.Metric)).Append("</td><td>")
                    .Append(Escape(assertion.Expected)).Append("</td><td class=\"")
                    .Append(assertion.Pass ? "pass" : "fail").Append("\">")
                    .Append(assertion.Pass ? "yes" : "NO").Append("</td><td>")
                    .Append(Escape(assertion.Measured)).Append("</td><td>")
                    .Append(Escape(assertion.Detail)).Append("</td></tr>\n");
            }
            html.Append("</table>\n");
        }

        private static void AppendMetrics(StringBuilder html, IReadOnlyList<Metric> metrics)
        {
            if (metrics == null || metrics.Count == 0) return;
            html.Append("<details><summary>metrics (").Append(metrics.Count).Append(")</summary>\n");
            html.Append("<table><tr><th>metric</th><th>value</th></tr>\n");
            foreach (Metric metric in metrics)
            {
                html.Append("<tr><td>").Append(Escape(metric.Key)).Append("</td><td>")
                    .Append(Escape(metric.Value)).Append("</td></tr>\n");
            }
            html.Append("</table></details>\n");
        }

        private static void AppendFrames(StringBuilder html, IReadOnlyList<string> frames)
        {
            if (frames == null || frames.Count == 0)
            {
                html.Append("<p>no frames</p>\n");
                return;
            }
            html.Append("<div class=\"frames\">\n");
            for (int i = 0; i < frames.Count; i++)
            {
                html.Append("<figure><a href=\"").Append(Escape(frames[i])).Append("\"><img src=\"")
                    .Append(Escape(frames[i])).Append("\" loading=\"lazy\"></a><figcaption>")
                    .Append(KeyLabel(i, frames.Count)).Append("</figcaption></figure>\n");
            }
            html.Append("</div>\n");
        }

        private static string KeyLabel(int index, int count)
        {
            if (index == 0) return "first";
            if (index == count - 1) return "last";
            return "middle";
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            var builder = new StringBuilder(value.Length + 8);
            foreach (char c in value)
            {
                switch (c)
                {
                    case '&': builder.Append("&amp;"); break;
                    case '<': builder.Append("&lt;"); break;
                    case '>': builder.Append("&gt;"); break;
                    case '"': builder.Append("&quot;"); break;
                    default: builder.Append(c); break;
                }
            }
            return builder.ToString();
        }
    }
}
