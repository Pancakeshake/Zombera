// LabDeterminismTests.cs — two runs of every scenario must produce identical report and scenario text.
using System.IO;
using NUnit.Framework;

namespace Zombera.BuildingLab.Tests
{
    public sealed class LabDeterminismTests
    {
        [Test]
        public void AllScenarios_Twice_ProduceIdenticalReports()
        {
            string first = LabTestSupport.NewDir("det-a");
            string second = LabTestSupport.NewDir("det-b");
            try
            {
                RunResult a = LabTestSupport.Invoke("--all-scenarios", LabTestSupport.ScenariosDir,
                    "--no-frames", "--out", first);
                RunResult b = LabTestSupport.Invoke("--all-scenarios", LabTestSupport.ScenariosDir,
                    "--no-frames", "--out", second);
                Assert.AreEqual(0, a.ExitCode, a.Stderr);
                Assert.AreEqual(0, b.ExitCode, b.Stderr);
                Assert.AreEqual(Clean(a.Stdout), Clean(b.Stdout));

                Assert.AreEqual(File.ReadAllText(Path.Combine(first, "report.json")),
                    File.ReadAllText(Path.Combine(second, "report.json")));

                foreach (string dir in Directory.GetDirectories(first))
                {
                    string name = Path.GetFileName(dir);
                    string left = Path.Combine(first, name, "scenario.json");
                    string right = Path.Combine(second, name, "scenario.json");
                    Assert.IsTrue(File.Exists(right), "missing " + right);
                    Assert.AreEqual(File.ReadAllText(left), File.ReadAllText(right), name + " scenario.json");
                    Assert.AreEqual(
                        File.ReadAllText(Path.Combine(first, name, "metrics.ndjson")),
                        File.ReadAllText(Path.Combine(second, name, "metrics.ndjson")), name + " metrics");
                }
            }
            finally
            {
                LabTestSupport.DeleteQuietly(first);
                LabTestSupport.DeleteQuietly(second);
            }
        }

        private static string Clean(string stdout)
        {
            var lines = new System.Collections.Generic.List<string>(stdout.Split('\n'));
            lines.RemoveAll(line => line.StartsWith("OUT=", System.StringComparison.Ordinal));
            return string.Join("\n", lines);
        }
    }
}
