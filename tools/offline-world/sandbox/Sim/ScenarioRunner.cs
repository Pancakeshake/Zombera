// ScenarioRunner.cs — loads a scenario, turns it into a SandboxOptions run, evaluates its assertions and
// writes scenario-report.json. One entry point per mode: RunOne (--scenario) and RunAll (--all-scenarios).
//
// Exit codes follow the brief: 0 when every scenario behaved as declared, 9 when a scenario's assertions
// disagreed with its own expectation. An `expectFail: true` control is expected to FAIL its assertions;
// if it unexpectedly passes, that is reported as a suite failure too, because a control that cannot fail
// proves nothing.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Zombera.Sandbox.Inputs;

namespace Zombera.Sandbox.Sim
{
    internal static class ScenarioRunner
    {
        public const int AssertionFailureExit = 9;

        private static readonly JsonSerializerOptions ReadOptions = new()
        {
            PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true
        };

        /// <summary>Runs one scenario file into <paramref name="outDir" /> and writes its report there.</summary>
        public static ScenarioReport RunOne(string repoRoot, string scenarioPath, string outDir)
        {
            var scenario = Load(scenarioPath);
            var report = Execute(repoRoot, scenario, outDir);
            WriteReport(Path.Combine(outDir, "scenario-report.json"), report);
            Console.WriteLine("SCENARIO " + (report.Passed ? "PASS" : "FAIL") + " " + report.Name +
                              " assertions=" + report.Assertions.Count + " out=" + outDir);
            foreach (var assertion in report.Assertions)
                Console.WriteLine("  " + (assertion.Pass ? "PASS " : "FAIL ") + assertion.Kind + ": expected " +
                                  assertion.Expected + "; actual " + assertion.Actual);
            return report;
        }

        /// <summary>Runs every *.json in a folder, each into its own subfolder, and writes one suite report.</summary>
        public static int RunAll(string repoRoot, string scenarioDir, string outDir)
        {
            if (!Directory.Exists(scenarioDir))
                throw new DirectoryNotFoundException("scenario folder missing: " + scenarioDir);

            var files = Directory.GetFiles(scenarioDir, "*.json");
            Array.Sort(files, StringComparer.Ordinal);
            var suite = new ScenarioSuiteReport { Passed = true };
            var failure = false;
            foreach (var file in files)
            {
                var scenario = Load(file);
                var runDir = Path.Combine(outDir, SafeName(scenario.Name, Path.GetFileNameWithoutExtension(file)));
                var report = Execute(repoRoot, scenario, runDir);
                WriteReport(Path.Combine(runDir, "scenario-report.json"), report);
                suite.Scenarios.Add(report);
                // An expectFail control must FAIL its assertions; anything else must pass. A scenario that
                // disagrees with its own declaration is what turns the suite red.
                var misbehaved = scenario.ExpectFail ? report.Passed : !report.Passed;
                if (misbehaved) failure = true;
                Console.WriteLine("SCENARIO " + (report.Passed ? "PASS" : "FAIL") + " " + report.Name +
                                  (scenario.ExpectFail ? " (expectFail)" : string.Empty) + " out=" + runDir);
            }

            if (suite.Scenarios.Count == 0) throw new InvalidOperationException("no scenarios found in " + scenarioDir);
            if (failure) suite.Passed = false;
            WriteReport(Path.Combine(outDir, "scenario-report.json"), suite);
            Console.WriteLine("SCENARIOS " + suite.Scenarios.Count + " suite=" + (suite.Passed ? "PASS" : "FAIL") +
                              " out=" + outDir);
            return failure ? AssertionFailureExit : 0;
        }

        private static ScenarioReport Execute(string repoRoot, ScenarioFile scenario, string outDir)
        {
            var options = new SandboxOptions
            {
                Seed = scenario.Seed,
                Days = scenario.Days,
                OutDir = outDir,
                RepoRoot = repoRoot,
                Trace = true,
                Scenario = scenario
            };
            ApplyOverrides(options, scenario);

            Directory.CreateDirectory(outDir);
            var inputs = ChainInputs.Load(repoRoot, options.Seed);
            var cities = CityHouses.Build(inputs, options.Seed);
            cities = FilterCities(cities, scenario.Cities);
            if (cities.Count == 0) throw new InvalidOperationException("scenario '" + scenario.Name +
                                                                      "' selected no city");
            if (string.IsNullOrEmpty(options.City)) options.City = cities[0].Settlement.Id;

            var result = SandboxRun.Run(inputs, cities, options);
            var report = new ScenarioReport
            {
                Name = scenario.Name ?? Path.GetFileName(outDir),
                Seed = options.Seed,
                Days = options.Days,
                ExpectFail = scenario.ExpectFail,
                RunDir = outDir
            };

            var assertions = scenario.Assertions ?? new List<ScenarioAssertion>();
            var resolver = CityResolver(cities);
            var passed = true;
            foreach (var assertion in assertions)
            {
                var assertionReport = ScenarioAssertions.Evaluate(assertion, result, outDir, resolver);
                report.Assertions.Add(assertionReport);
                if (!assertionReport.Pass) passed = false;
            }

            report.Passed = passed;
            return report;
        }

        /// <summary>Maps a scenario's city spelling (settlement id or display name) to the metrics id.</summary>
        private static Func<string, string> CityResolver(List<CityDefinition> cities)
        {
            var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var city in cities)
            {
                byName[city.Settlement.Id] = city.Settlement.Id;
                if (!string.IsNullOrEmpty(city.Settlement.Name)) byName[city.Settlement.Name] = city.Settlement.Id;
            }

            return value => byName.TryGetValue(value, out var id) ? id : value;
        }

        private static void ApplyOverrides(SandboxOptions options, ScenarioFile scenario)
        {
            var overrides = scenario.Overrides;
            if (overrides != null)
            {
                if (overrides.ForceDay.HasValue) options.DayShift = overrides.ForceDay.Value - 1;
                if (overrides.Rules != null)
                {
                    options.RulesTurning = overrides.Rules.Turning;
                    options.ClaimPlayerHome = overrides.Rules.PlayerHome;
                    if (overrides.Rules.HomeRadiusM.HasValue)
                        options.HomeRadiusM = overrides.Rules.HomeRadiusM.Value;
                }
            }

            // The assertion's own radius drives the per-tick monitor unless the rules block overrode it,
            // so a scenario cannot claim a radius the run did not actually measure.
            foreach (var assertion in scenario.Assertions ?? new List<ScenarioAssertion>())
            {
                if (!string.Equals(assertion.Kind, "noZombiesNearPlayerHome", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (assertion.RadiusM.HasValue &&
                    (overrides?.Rules?.HomeRadiusM == null)) options.HomeRadiusM = assertion.RadiusM.Value;
            }
        }

        private static List<CityDefinition> FilterCities(List<CityDefinition> cities, List<string> wanted)
        {
            if (wanted == null || wanted.Count == 0) return cities;

            var filtered = new List<CityDefinition>(wanted.Count);
            foreach (var city in cities)
            {
                foreach (var id in wanted)
                {
                    if (!string.Equals(city.Settlement.Id, id, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(city.Settlement.Name, id, StringComparison.OrdinalIgnoreCase)) continue;
                    filtered.Add(city);
                    break;
                }
            }

            return filtered;
        }

        private static ScenarioFile Load(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("scenario file missing", path);
            var scenario = JsonSerializer.Deserialize<ScenarioFile>(File.ReadAllText(path), ReadOptions);
            if (scenario == null) throw new InvalidDataException("empty scenario JSON: " + path);
            if (scenario.Days < 1) throw new InvalidDataException("scenario days must be at least 1: " + path);
            if (string.IsNullOrEmpty(scenario.Name)) scenario.Name = Path.GetFileNameWithoutExtension(path);
            return scenario;
        }

        private static readonly JsonSerializerOptions WriteOptions = new()
        {
            WriteIndented = true, IncludeFields = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        private static void WriteReport(string path, ScenarioReport report)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(report, WriteOptions) + "\n",
                new UTF8Encoding(false));
        }

        private static void WriteReport(string path, ScenarioSuiteReport suite)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(suite, WriteOptions) + "\n",
                new UTF8Encoding(false));
        }

        private static string SafeName(string name, string fallback)
        {
            var source = string.IsNullOrEmpty(name) ? fallback : name;
            var builder = new StringBuilder(source.Length);
            foreach (var character in source)
                builder.Append(char.IsLetterOrDigit(character) || character == '-' || character == '_'
                    ? character
                    : '-');
            return builder.ToString();
        }
    }
}
