// Entry point: load shipped data, run every scenario, write artifacts/farming-cooking/lab/report.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Zombera.OfflineFarming.Lab
{
    internal static class Program
    {
        private const int FixedSeed = 20261031;

        private static int Main(string[] args)
        {
            try
            {
                var data = LabData.Load();
                var results = new ScenarioRunner(data, FixedSeed).RunAll();

                var output = Path.Combine(data.RepoRoot, "artifacts", "farming-cooking", "lab", "report.md");
                Directory.CreateDirectory(Path.GetDirectoryName(output));
                File.WriteAllText(output, ReportWriter.Build(FixedSeed, results), new UTF8Encoding(false));

                var failures = 0;
                for (var i = 0; i < results.Count; i++)
                {
                    var result = results[i];
                    Console.WriteLine((result.Passed ? "PASS " : "FAIL ") + result.Name + " — " + result.Key);
                    if (!result.Passed)
                    {
                        failures++;
                    }
                }

                Console.WriteLine("report: " + output);
                return failures == 0 ? 0 : 1;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                return 2;
            }
        }
    }
}
