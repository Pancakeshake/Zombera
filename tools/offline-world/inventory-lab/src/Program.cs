using System;
using System.Globalization;
using System.IO;
using Zombera.Inventory;

namespace Zombera.InventoryLab
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                return Run(args);
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("ERROR: " + exception.Message);
                return 2;
            }
        }

        private static int Run(string[] args)
        {
            if (HasFlag(args, "--help"))
            {
                Console.WriteLine(
                    "InventoryLab --scenario <S0..S9> | --all [--seeds 1,2,3,7,42] [--residents <ndjson>] | " +
                    "--kind-coverage");
                return 0;
            }

            var repoRoot = FindRepoRoot();
            if (HasFlag(args, "--kind-coverage"))
            {
                KindCoverage.Run(repoRoot);
                return 0;
            }

            var data = LabData.Load(repoRoot);
            var seeds = ParseSeeds(ValueOf(args, "--seeds") ?? "1,2,3,7,42");
            var scenario = ValueOf(args, "--scenario");
            var residentsPath = ResolvePath(repoRoot, ValueOf(args, "--residents"));
            var report = ScenarioRunner.RunAll(data, seeds, residentsPath);
            var artifactDir = Path.Combine(repoRoot, "artifacts", "inventory", "i2");
            ReportWriter.Write(artifactDir, report, seeds);
            Print(report);
            Console.WriteLine("report=" + Path.Combine(artifactDir, "lab-report.md"));
            Console.WriteLine("distribution=" + Path.Combine(artifactDir, "distribution.csv"));
            if (!string.IsNullOrEmpty(residentsPath))
            {
                Console.WriteLine("residents=" + residentsPath);
            }
            return ExitCode(report, scenario);
        }

        private static void Print(ScenarioReport report)
        {
            for (var id = 0; id <= 9; id++)
            {
                var result = report.Find("S" + id);
                if (result == null)
                {
                    continue;
                }

                var marker = result.Passed ? "PASS" : "FAIL";
                if (id == 0)
                {
                    marker += " (expected)";
                }

                Console.WriteLine("S" + id + " " + marker + " " + result.Detail);
            }
        }

        private static int ExitCode(ScenarioReport report, string scenario)
        {
            if (!string.IsNullOrEmpty(scenario))
            {
                var selected = report.Find(scenario.Trim().ToUpperInvariant());
                if (selected == null)
                {
                    return 2;
                }

                if (selected.Id == "S0")
                {
                    return selected.Passed ? 1 : 0;
                }

                return selected.Passed ? 0 : 1;
            }

            var s0 = report.Find("S0");
            if (s0 == null || s0.Passed)
            {
                return 1;
            }

            for (var id = 1; id <= 9; id++)
            {
                var result = report.Find("S" + id);
                if (result == null || !result.Passed)
                {
                    return 1;
                }
            }

            return 0;
        }

        private static string ResolvePath(string repoRoot, string path)
        {
            if (string.IsNullOrEmpty(path) || Path.IsPathRooted(path))
            {
                return path;
            }

            return Path.GetFullPath(Path.Combine(repoRoot, path));
        }

        private static int[] ParseSeeds(string text)
        {
            var parts = (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries);
            var seeds = new int[parts.Length];
            for (var i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out var seed) || seed < 1)
                {
                    throw new ArgumentException("--seeds expects positive integers");
                }

                seeds[i] = seed;
            }

            if (seeds.Length == 0)
            {
                throw new ArgumentException("--seeds needs at least one seed");
            }

            return seeds;
        }

        private static string ValueOf(string[] args, string name)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == name && i + 1 < args.Length)
                {
                    return args[i + 1];
                }
            }

            return null;
        }

        private static bool HasFlag(string[] args, string name)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == name)
                {
                    return true;
                }
            }

            return false;
        }

        private static string FindRepoRoot()
        {
            var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
            for (var i = 0; i < starts.Length; i++)
            {
                var directory = new DirectoryInfo(starts[i]);
                while (directory != null)
                {
                    if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md")) &&
                        Directory.Exists(Path.Combine(directory.FullName, "Assets")))
                    {
                        return directory.FullName;
                    }

                    directory = directory.Parent;
                }
            }

            throw new InvalidOperationException("could not locate the Zombera worktree root");
        }
    }
}
