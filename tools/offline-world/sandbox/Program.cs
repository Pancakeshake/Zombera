// Program.cs — the sandbox entry point. Loads the recorded seed inputs, builds the cities, runs the tick
// loop, then writes the deterministic outputs (metrics, summary, frames) plus wall-time timings. The
// golden file is written only on request, so a normal run cannot silently bless a divergence.
//
// Two entry modes exist for callers that cannot run PowerShell at all (brief 44b):
//   * a normal run with no --out chooses a unique out\seed-<n>\<runId>\ folder and prints it as OUT= last;
//   * --check-golden runs the sandbox twice into unique temp folders, compares metrics/summary/PNG hashes
//     and the committed golden\seed-<n>.json, and exits 8 on a mismatch. The old PowerShell golden check
//     is kept for callers that can use it; this one needs no .ps1.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Zombera.Sandbox.Inputs;
using Zombera.Sandbox.Metrics;
using Zombera.Sandbox.Sim;

namespace Zombera.Sandbox
{
    internal static partial class Program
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
                return 1;
            }
        }

        private static int Run(string[] args)
        {
            if (args.Length > 0 && string.Equals(args[0], "query", StringComparison.OrdinalIgnoreCase))
                return EventQuery.Run(args);
            if (args.Length > 0 && string.Equals(args[0], "diff", StringComparison.OrdinalIgnoreCase))
                return RunDiff.Run(args);
            if (args.Length > 0 && string.Equals(args[0], "drift", StringComparison.OrdinalIgnoreCase))
                return DriftReport.Run(args);
            if (args.Length > 0 && string.Equals(args[0], "navmesh", StringComparison.OrdinalIgnoreCase))
                return Nav.NavCommand.Run(args);
            if (args.Length > 0 && string.Equals(args[0], "squad", StringComparison.OrdinalIgnoreCase))
                return Squad.SquadCommand.Run(args);

            var options = Parse(args);
            if (options.SelfTest) return Tests.SandboxTests.RunAll();

            var repoRoot = options.RepoRoot ?? FindRepoRoot();
            if (options.CheckGolden) return CheckGolden(options, repoRoot);
            if (options.AllScenarios != null) return RunAllScenarios(options, repoRoot);
            if (options.ScenarioPath != null) return RunOneScenario(options, repoRoot);
            if (options.Seeds != null)
            {
                var defaultedSweepOut = options.OutDir == null;
                var sweepExit = SeedSweep.Run(options, repoRoot);
                if (defaultedSweepOut && options.OutDir != null) Console.WriteLine("OUT=" + options.OutDir);
                return sweepExit;
            }

            var inputs = ChainInputs.Load(repoRoot, options.Seed);
            var cities = CityHouses.Build(inputs, options.Seed, options.StoreysFromData, options.PlanFootprint);
            if (cities.Count == 0) throw new InvalidOperationException("no city has houses");
            var defaultedOut = options.OutDir == null;
            if (defaultedOut)
            {
                // Each run gets its own folder so concurrent chats never overwrite each other. The run id
                // matches Clean-Sandbox.ps1's pruning pattern: <UTC>-p<pid>-<4 hex>.
                options.OutDir = Path.Combine(repoRoot, "artifacts", "offline-world", "sandbox", "out",
                    "seed-" + options.Seed, NewRunId());
            }

            var result = SandboxRun.Run(inputs, cities, options);
            var metricsPath = Path.Combine(options.OutDir, "metrics.ndjson");
            var summaryPath = Path.Combine(options.OutDir, "summary.json");
            var metricsSha = Sha256(metricsPath);
            var summarySha = Sha256(summaryPath);
            WriteTimings(options, result);
            RunManifest.Write(options, repoRoot);

            var golden = new GoldenRoot
            {
                Seed = options.Seed,
                Days = options.Days,
                Cities = result.Summary.Totals.Cities,
                Records = result.Summary.Totals.Records,
                FrameCount = result.FrameCount,
                MetricsSha256 = metricsSha,
                SummarySha256 = summarySha,
                PerCity = result.Summary.Cities.Select(city => new GoldenCity
                {
                    Id = city.Id, Name = city.Name, Houses = city.Houses, Persons = city.Persons,
                    CitySeed = city.CitySeed, Day3 = city.Day3, Day7 = city.Day7
                }).ToList(),
                CitySeeds = result.Summary.Cities
                    .Select(city => new KeyValuePair<string, int>(city.Id, city.CitySeed)).ToList()
            };

            if (!string.IsNullOrEmpty(options.GoldenPath))
            {
                var directory = Path.GetDirectoryName(options.GoldenPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(options.GoldenPath, JsonSerializer.Serialize(golden, JsonOptions()) + "\n",
                    new UTF8Encoding(false));
            }

            var passed = 0;
            foreach (var invariant in result.Summary.Invariants)
                if (invariant.Passed) passed++;
            Console.WriteLine("seed=" + options.Seed + " days=" + options.Days + " cities=" +
                              result.Summary.Totals.Cities + " records=" + result.Summary.Totals.Records +
                              " goldMetrics=" + metricsSha + " goldSummary=" + summarySha);
            Console.WriteLine("invariants " + passed + "/" + result.Summary.Invariants.Count + " passed");
            foreach (var invariant in result.Summary.Invariants)
                Console.WriteLine((invariant.Passed ? "PASS " : "FAIL ") + invariant.Id + ": " + invariant.Detail);
            Console.WriteLine("frames=" + result.FrameCount + " out=" + options.OutDir +
                              " elapsedMs=" + result.ElapsedMs.ToString(CultureInfo.InvariantCulture));
            if (options.Trace) Console.WriteLine("events=" + CountEvents(options.OutDir));
            if (options.PopulationFallback || options.StoreysFromData || options.PlanFootprint)
                Console.WriteLine("population=" + (options.PopulationFallback ? "fallback" : "plans") +
                                  " storeys=" + (options.StoreysFromData ? "archetype" : "one") +
                                  " footprint=" + (options.PlanFootprint ? "plan" : "placed"));
            // OUT= must be the last line. Only printed when this process chose the folder; when --out was
            // supplied the caller already knows it (and Sandbox.dll's shim echoes it for the dotnet entry).
            if (defaultedOut) Console.WriteLine("OUT=" + options.OutDir);
            return 0;
        }

        // ---------------------------------------------------------------------------------------------
        // Scenario mode (brief 45A). The report is the deliverable; the exit code is 0 or 9.
        // ---------------------------------------------------------------------------------------------

        private static int RunOneScenario(SandboxOptions options, string repoRoot)
        {
            var path = Path.GetFullPath(options.ScenarioPath);
            if (!File.Exists(path)) throw new FileNotFoundException("scenario file missing", path);
            options.OutDir ??= Path.Combine(repoRoot, "artifacts", "offline-world", "sandbox", "out",
                "seed-" + options.Seed, NewRunId());
            var report = ScenarioRunner.RunOne(repoRoot, path, options.OutDir);
            var behaved = report.ExpectFail ? !report.Passed : report.Passed;
            if (!report.ExpectFail && !report.Passed)
                Console.WriteLine("SCENARIO exit 9: assertions failed as reported above");
            if (report.ExpectFail && report.Passed)
                Console.WriteLine("SCENARIO exit 9: expectFail control unexpectedly passed");
            return behaved ? 0 : ScenarioRunner.AssertionFailureExit;
        }

        private static int RunAllScenarios(SandboxOptions options, string repoRoot)
        {
            var directory = options.AllScenarios;
            if (string.IsNullOrEmpty(directory) || directory == "-")
                directory = Path.Combine(repoRoot, "tools", "offline-world", "sandbox", "scenarios");
            directory = Path.GetFullPath(directory);
            options.OutDir ??= Path.Combine(repoRoot, "artifacts", "offline-world", "sandbox", "out",
                "scenarios", NewRunId());
            return ScenarioRunner.RunAll(repoRoot, directory, options.OutDir);
        }

        private static int CountEvents(string runDir)
        {
            var path = Path.Combine(runDir, "events.ndjson");
            if (!File.Exists(path)) return 0;
            var count = 0;
            using (var reader = new StreamReader(path)) while (reader.ReadLine() != null) count++;
            return count;
        }

        // ---------------------------------------------------------------------------------------------
        // Golden check (no PowerShell): two isolated runs, then hashes and the committed golden file.
        // ---------------------------------------------------------------------------------------------

        private static int CheckGolden(SandboxOptions options, string repoRoot)
        {
            var goldenPath = Path.Combine(repoRoot, "tools", "offline-world", "sandbox", "golden",
                "seed-" + options.Seed + ".json");
            var first = Path.Combine(Path.GetTempPath(), "sandbox-golden-a-" + Guid.NewGuid().ToString("N"));
            var second = Path.Combine(Path.GetTempPath(), "sandbox-golden-b-" + Guid.NewGuid().ToString("N"));
            try
            {
                var firstExit = RunChild(options, repoRoot, first);
                if (firstExit != 0)
                {
                    Console.WriteLine("GOLDEN FAIL: sandbox run A failed with exit " + firstExit);
                    return firstExit;
                }
                var secondExit = RunChild(options, repoRoot, second);
                if (secondExit != 0)
                {
                    Console.WriteLine("GOLDEN FAIL: sandbox run B failed with exit " + secondExit);
                    return secondExit;
                }

                var treeError = CompareTree(first, second);
                if (treeError != null)
                {
                    Console.WriteLine("GOLDEN FAIL: " + treeError);
                    return 8;
                }

                var goldenError = CompareGolden(first, goldenPath);
                if (goldenError != null)
                {
                    Console.WriteLine("GOLDEN FAIL: " + goldenError);
                    return 8;
                }

                var frames = Directory.GetFiles(Path.Combine(first, "frames"), "*.png").Length;
                Console.WriteLine("GOLDEN PASS seed=" + options.Seed + " days=" + options.Days +
                    " frames=" + frames + " metrics=" + Sha256(Path.Combine(first, "metrics.ndjson")));
                return 0;
            }
            finally
            {
                TryDelete(first);
                TryDelete(second);
            }
        }

        /// <summary>
        /// Runs the built sandbox DLL in a child process, exactly as Check-Golden.ps1 does. Process
        /// isolation keeps the two golden runs from sharing any static state; stdout is captured so a
        /// passing check prints only GOLDEN PASS.
        /// </summary>
        private static int RunChild(SandboxOptions options, string repoRoot, string outDir)
        {
            var assembly = Assembly.GetEntryAssembly();
            var dll = assembly?.Location;
            if (string.IsNullOrEmpty(dll) || !File.Exists(dll))
                throw new InvalidOperationException("cannot locate the running sandbox assembly for --check-golden");

            var startInfo = new System.Diagnostics.ProcessStartInfo(DotnetPath())
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add(dll);
            startInfo.ArgumentList.Add("--seed");
            startInfo.ArgumentList.Add(options.Seed.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--days");
            startInfo.ArgumentList.Add(options.Days.ToString(CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--out");
            startInfo.ArgumentList.Add(outDir);
            startInfo.ArgumentList.Add("--repo-root");
            startInfo.ArgumentList.Add(repoRoot);

            using var process = System.Diagnostics.Process.Start(startInfo);
            if (process == null) throw new InvalidOperationException("could not start the sandbox child run");
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                Console.Error.WriteLine(stdout);
                Console.Error.WriteLine(stderr);
            }
            return process.ExitCode;
        }

        private static string CompareTree(string first, string second)
        {
            var firstMetrics = Sha256(Path.Combine(first, "metrics.ndjson"));
            var secondMetrics = Sha256(Path.Combine(second, "metrics.ndjson"));
            if (firstMetrics != secondMetrics) return "metrics SHA differs: " + firstMetrics + " vs " + secondMetrics;

            var firstSummary = Sha256(Path.Combine(first, "summary.json"));
            var secondSummary = Sha256(Path.Combine(second, "summary.json"));
            if (firstSummary != secondSummary) return "summary SHA differs: " + firstSummary + " vs " + secondSummary;

            var firstFrames = FrameFiles(first);
            var secondFrames = FrameFiles(second);
            if (firstFrames.Length != secondFrames.Length)
                return "frame count differs: " + firstFrames.Length + " vs " + secondFrames.Length;
            for (var i = 0; i < firstFrames.Length; i++)
            {
                if (Path.GetFileName(firstFrames[i]) != Path.GetFileName(secondFrames[i]))
                    return "frame name differs at " + i;
                if (Sha256(firstFrames[i]) != Sha256(secondFrames[i]))
                    return "frame SHA differs: " + Path.GetFileName(firstFrames[i]);
            }

            return null;
        }

        private static string CompareGolden(string runDir, string goldenPath)
        {
            if (!File.Exists(goldenPath)) return "golden file missing: " + goldenPath;
            var golden = JsonSerializer.Deserialize<GoldenRoot>(File.ReadAllText(goldenPath), JsonOptions());
            var summary = JsonSerializer.Deserialize<SummaryRoot>(
                File.ReadAllText(Path.Combine(runDir, "summary.json")), JsonOptions());
            if (golden == null || summary == null) return "could not read golden or summary JSON";

            var metricsSha = Sha256(Path.Combine(runDir, "metrics.ndjson"));
            var summarySha = Sha256(Path.Combine(runDir, "summary.json"));
            if (golden.MetricsSha256 != metricsSha) return "golden metrics SHA differs";
            if (golden.SummarySha256 != summarySha) return "golden summary SHA differs";
            if (golden.Cities != summary.Totals.Cities) return "golden city count differs";
            if (golden.Records != summary.Totals.Records) return "golden record count differs";
            if (golden.FrameCount != FrameFiles(runDir).Length) return "golden frame count differs";

            foreach (var goldenCity in golden.PerCity)
            {
                var city = summary.Cities.FirstOrDefault(candidate => candidate.Id == goldenCity.Id);
                if (city == null) return "golden city missing from run: " + goldenCity.Id;
                if (goldenCity.Persons != city.Persons) return "golden persons differ: " + goldenCity.Id;
                if (goldenCity.Houses != city.Houses) return "golden houses differ: " + goldenCity.Id;
                if (goldenCity.CitySeed != city.CitySeed) return "golden citySeed differs: " + goldenCity.Id;
                var day3 = DiffCounts(goldenCity.Day3, city.Day3);
                if (day3 != null) return "golden day3." + day3 + " differs: " + goldenCity.Id;
                var day7 = DiffCounts(goldenCity.Day7, city.Day7);
                if (day7 != null) return "golden day7." + day7 + " differs: " + goldenCity.Id;
            }

            return null;
        }

        private static string DiffCounts(CountBlock expected, CountBlock actual)
        {
            if (expected == null || actual == null) return "counts missing";
            if (expected.Alive != actual.Alive) return "alive";
            if (expected.Sheltering != actual.Sheltering) return "sheltering";
            if (expected.Infected != actual.Infected) return "infected";
            if (expected.Collapsed != actual.Collapsed) return "collapsed";
            if (expected.Turned != actual.Turned) return "turned";
            if (expected.Dead != actual.Dead) return "dead";
            if (expected.Fled != actual.Fled) return "fled";
            if (expected.FrontCells != actual.FrontCells) return "frontCells";
            return null;
        }

        private static string[] FrameFiles(string runDir)
        {
            var frames = Directory.GetFiles(Path.Combine(runDir, "frames"), "*.png");
            Array.Sort(frames, StringComparer.Ordinal);
            return frames;
        }

        internal static string NewRunId()
        {
            return DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ", CultureInfo.InvariantCulture) + "-p" +
                System.Environment.ProcessId + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
        }

        private static string DotnetPath()
        {
            var host = System.Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            if (!string.IsNullOrEmpty(host) && File.Exists(host)) return host;
            var processPath = System.Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath) &&
                Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            {
                return processPath;
            }
            return "dotnet";
        }

        private static void TryDelete(string directory)
        {
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void WriteTimings(SandboxOptions options, SandboxResult result)
        {
            var timing = new TimingOutput
            {
                ElapsedMs = result.ElapsedMs,
                SumTickMs = result.SumTickMs,
                MaxTickMs = result.MaxTickMs,
                WorldTicks = result.WorldTicks,
                Frames = result.FrameCount,
                Records = result.Summary.Totals.Records,
                TimingEnabled = options.Timing
            };
            File.WriteAllText(Path.Combine(options.OutDir, "timings.json"),
                JsonSerializer.Serialize(timing, JsonOptions()) + "\n", new UTF8Encoding(false));
        }

        private static JsonSerializerOptions JsonOptions()
        {
            return new JsonSerializerOptions { WriteIndented = true, IncludeFields = true };
        }

        /// <summary>Walks up from the binary and from the current directory looking for the repo root.</summary>
        internal static string FindRepoRoot()
        {
            var roots = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var start in roots)
            {
                var directory = new DirectoryInfo(start);
                while (directory != null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "Assets")) &&
                        File.Exists(Path.Combine(directory.FullName, "AGENTS.md")))
                        return directory.FullName;
                    directory = directory.Parent;
                }
            }

            throw new InvalidOperationException("could not locate the Zombera repo root; pass --repo-root");
        }

        private static string Sha256(string path)
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(stream);
            var builder = new StringBuilder(hash.Length * 2);
            foreach (var value in hash) builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return builder.ToString();
        }

        internal sealed class TimingOutput
        {
            public long ElapsedMs { get; set; }
            public double SumTickMs { get; set; }
            public double MaxTickMs { get; set; }
            public int WorldTicks { get; set; }
            public int Frames { get; set; }
            public int Records { get; set; }
            public bool TimingEnabled { get; set; }
        }
    }
}
