// Offline riding lab entry point: run every scenario, write summary.json/summary.md and exit on invariants.
using System;
using System.IO;

namespace Zombera.RidingLab
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            var control = false;
            string outputArgument = null;
            foreach (var argument in args)
            {
                if (argument == "--control")
                {
                    control = true;
                }
                else if (!argument.StartsWith("--", StringComparison.Ordinal))
                {
                    outputArgument = argument;
                }
            }

            var outputDirectory = ResolveOutputDirectory(outputArgument);
            Directory.CreateDirectory(outputDirectory);
            var data = new LabRunner(control).RunAll();

            SummaryWriter.WriteJson(Path.Combine(outputDirectory, "summary.json"), data);
            SummaryWriter.WriteMarkdown(Path.Combine(outputDirectory, "summary.md"), data);

            foreach (var scenario in data.Scenarios)
            {
                foreach (var invariant in scenario.Invariants)
                {
                    var prefix = invariant.Passed ? "PASS " : "FAIL ";
                    Console.WriteLine(prefix + invariant.Name + " - " + invariant.Detail);
                }
            }

            Console.WriteLine(
                "Riding lab: " + data.Passed + " passed, " + data.Failed + " failed (control=" + control + ").");
            Console.WriteLine("Output: " + outputDirectory);
            return data.Failed == 0 ? 0 : 1;
        }

        private static string ResolveOutputDirectory(string argument)
        {
            if (!string.IsNullOrWhiteSpace(argument))
            {
                return Path.GetFullPath(argument);
            }

            return Path.Combine(FindRepoRoot(), "artifacts", "riding-horses", "lab");
        }

        private static string FindRepoRoot()
        {
            var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
            foreach (var start in starts)
            {
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "Assets"))
                        && Directory.Exists(Path.Combine(directory.FullName, "tools")))
                    {
                        return directory.FullName;
                    }

                    directory = directory.Parent;
                }
            }

            return Directory.GetCurrentDirectory();
        }
    }
}
