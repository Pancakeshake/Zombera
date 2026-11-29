// DriftReport.cs — `Sandbox.dll drift` (brief 45B item 8): the honesty dashboard for PLAN §4.
//
// It writes drift.json and drift.md with one row per PLAN §4 control. Row 1 is a real comparison: the
// recorded live probe (artifacts/population/live-probe-per-city.json) against a freshly generated seed-1
// sandbox population. Rows 2–6 have no captured live value for this sandbox, so they are NOT-MEASURED,
// not silently "passing". Nothing here tunes a number: the known 17-vs-13 / 5,695-vs-5,230 gap is
// reported as FAIL with the cause from live/FINDINGS.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Zombera.Sandbox.Inputs;
using Zombera.World.Population;

namespace Zombera.Sandbox.Metrics
{
    internal sealed class DriftRow
    {
        public string Id;
        public string Description;
        public string LiveValue;
        public string SandboxValue;
        public string Tolerance;
        public string Status;
        public string SourceFile;
        public string Date;
        public string Note;
    }

    internal sealed class DriftReportData
    {
        public string GeneratedUtc;
        public string LiveProbe;
        public string SandboxSource;
        public string CauseNote;
        public Dictionary<string, int> Summary = new();
        public List<DriftRow> Controls = new();
    }

    internal static partial class DriftReport
    {
        private const string FindingsRelative = "artifacts/offline-world/sandbox/live/FINDINGS.md";

        /// <summary>The recorded live session brief 48 names for the player-home control.</summary>
        private const string LiveHomeLogRelative = "artifacts/playtest/20261028-155703-run/console.log";

        public static int Run(string[] args)
        {
            try
            {
                return Execute(args);
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException ||
                                              exception is ArgumentException)
            {
                Console.Error.WriteLine("DRIFT ERROR: " + exception.Message);
                return 2;
            }
        }

        private static int Execute(string[] args)
        {
            var repoRoot = ValueOf(args, "--repo-root");
            var outDir = ValueOf(args, "--out");
            foreach (var arg in args)
                if (arg.StartsWith("--", StringComparison.Ordinal) && arg != "--out" && arg != "--repo-root")
                {
                    Console.Error.WriteLine("DRIFT ERROR: unknown argument '" + arg + "'");
                    return 2;
                }

            repoRoot = repoRoot == null ? Program.FindRepoRoot() : Path.GetFullPath(repoRoot);
            outDir = outDir == null
                ? Path.Combine(repoRoot, "artifacts", "offline-world", "sandbox", "live", "drift")
                : Path.GetFullPath(outDir);
            Directory.CreateDirectory(outDir);

            var liveProbe = Path.Combine(repoRoot, "artifacts", "population", "live-probe-per-city.json");
            var probe = ReadProbe(liveProbe);
            var sandbox = MeasureSandbox(repoRoot, fallback: false, storeys: false, planFootprint: false);
            var fallback = MeasureSandbox(repoRoot, fallback: true, storeys: false, planFootprint: false);
            var fallbackLive = MeasureSandbox(repoRoot, fallback: true, storeys: false, planFootprint: true);
            var storeysControl = MeasureSandbox(repoRoot, fallback: false, storeys: true, planFootprint: false);
            var fallbackStoreys = MeasureSandbox(repoRoot, fallback: true, storeys: true, planFootprint: false);
            var sandboxHome = MeasureSandboxHome(repoRoot);
            var liveHome = ReadLiveHome(repoRoot);
            var report = new DriftReportData
            {
                GeneratedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                LiveProbe = Relative(repoRoot, liveProbe),
                SandboxSource = "fresh PopulationGenerator on seed 1 (this command)",
                CauseNote = "the 17 live cities are the 13 sandbox cities split differently (edge rows become " +
                            "spatial-N cities) and the recorded replica holds 3 small sites the live world does " +
                            "not, so cities stay FAIL (17 vs 13). Persons are a different story: the live host " +
                            "called PopulationGenerator WITHOUT a bedroom table, so every live house used the " +
                            "storeys/footprint fallback; the sandbox default uses the plan bedroom table. " +
                            "Reproduced offline as " + Describe(fallback) + " on the recorded footprints and " +
                            Describe(fallbackLive) + " on live plan-cell footprints (live 5,695; the 10 matched " +
                            "cities agree to ~1%, and both sides have exactly 3,125 matched residential " +
                            "houses). Storeys are a no-op: all 30 residential archetypes are 1 storey. See " +
                            FindingsRelative + " and PHASE1.md § Storeys. Nothing was tuned."
            };

            report.Controls.Add(PopulationRow(probe, sandbox, fallback, fallbackLive, storeysControl,
                fallbackStoreys));
            report.Controls.Add(NotMeasured("2", "zombies spawned, first 30 ticks after day 2", "±1 per tick",
                "PLAN.md §4 row 2"));
            report.Controls.Add(NotMeasured("3", "path length/time, 2 fixed street intersections in Metropolis_1",
                "±5% length, ±10% time", "PLAN.md §4 row 3"));
            report.Controls.Add(NotMeasured("4", "walkable area per city", "±3%", "PLAN.md §4 row 4"));
            report.Controls.Add(NotMeasured("5", "outbreak front, day 3 (per-city turned/sheltering, front cells)",
                "±1 day to 50% turned; per-city state counts ±2%", "PLAN.md §4 row 5"));
            report.Controls.Add(NotMeasured("6", "survivor attacks/s (only if combat joins the slice)",
                "±10%", "PLAN.md §4 row 6"));
            report.Controls.Add(HomeRow(liveHome, sandboxHome));

            report.Summary["pass"] = 0;
            report.Summary["fail"] = 0;
            report.Summary["notMeasured"] = 0;
            foreach (var row in report.Controls)
            {
                var key = row.Status == "PASS" ? "pass" : row.Status == "FAIL" ? "fail" : "notMeasured";
                report.Summary[key]++;
            }

            var options = new JsonSerializerOptions
            {
                WriteIndented = true, IncludeFields = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            File.WriteAllText(Path.Combine(outDir, "drift.json"),
                JsonSerializer.Serialize(report, options) + "\n", new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(outDir, "drift.md"), Markdown(report, outDir, repoRoot),
                new UTF8Encoding(false));

            Console.WriteLine("DRIFT rows=" + report.Controls.Count + " pass=" + Count(report, "pass") +
                              " fail=" + Count(report, "fail") + " notMeasured=" + Count(report, "notMeasured") +
                              " out=" + outDir);
            foreach (var row in report.Controls)
                Console.WriteLine("  " + row.Status + " " + row.Id + ": " + row.Description + " | live=" +
                                  row.LiveValue + " | sandbox=" + row.SandboxValue);
            return 0;
        }

        private static DriftRow PopulationRow(ProbeCounts probe, ProbeCounts sandbox, ProbeCounts fallback,
            ProbeCounts fallbackLive, ProbeCounts storeysControl, ProbeCounts fallbackStoreys)
        {
            var row = new DriftRow
            {
                Id = "1",
                Description = "population, seed 1 (cities / houses / persons)",
                LiveValue = probe.Available
                    ? probe.Cities + " cities, " + probe.Houses + " houses, " + probe.Persons + " persons"
                    : "not available (live probe missing)",
                SandboxValue = sandbox.Available
                    ? sandbox.Cities + " cities, " + sandbox.Houses + " houses, " + sandbox.Persons +
                      " persons (plan bedroom table); " + Describe(fallbackLive) +
                      " persons with the live inputs (fallback rule + plan-cell footprint)"
                    : "not available (" + sandbox.Error + ")",
                Tolerance = "exact per city; total within 34 records",
                SourceFile = "artifacts/population/live-probe-per-city.json; " + FindingsRelative,
                Date = "2026-10-28 (live) / generated now (sandbox)",
                Note = "Known cause, not tuning: " + (probe.Available
                    ? "17 live vs 13 sandbox cities (the recorded replica also holds 3 small sites the live " +
                      "world does not, and lacks its 5 extra clusters). " + probe.Persons + " live persons " +
                      "were generated on the fallback path (no bedroom table). Reproduced offline: " +
                      Describe(fallback) + " fallback with the recorded placed footprints, " +
                      Describe(fallbackLive) + " with live plan-cell footprints. The default plan-table run " +
                      "is " + Describe(sandbox) + ", which is what the population-sim bedroom fix will land on. " +
                      "Storeys are a no-op (" + Describe(storeysControl) + " with plans; " +
                      Describe(fallbackStoreys) + " with fallback) because every seed-1 residential " +
                      "archetype is 1 storey"
                    : "live probe could not be read") + "."
            };

            if (!probe.Available || !sandbox.Available)
            {
                row.Status = "NOT-MEASURED";
                return row;
            }

            var citiesMatch = probe.Cities == sandbox.Cities;
            var personsWithin = Math.Abs(probe.Persons - sandbox.Persons) <= 34;
            row.Status = citiesMatch && personsWithin ? "PASS" : "FAIL";
            if (!citiesMatch) row.Note += " Cities differ (" + probe.Cities + " vs " + sandbox.Cities + ").";
            if (!personsWithin)
                row.Note += " Persons differ by " + (probe.Persons - sandbox.Persons) + ", outside tolerance 34.";
            return row;
        }

        /// <summary>One shortened persons figure for a row string; never pretends a failed measure is a number.</summary>
        private static string Describe(ProbeCounts counts)
        {
            return counts.Available ? counts.Persons.ToString(CultureInfo.InvariantCulture) : "not measured";
        }

        private static DriftRow NotMeasured(string id, string description, string tolerance, string source)
        {
            return new DriftRow
            {
                Id = id,
                Description = description,
                LiveValue = "—",
                SandboxValue = "not measured",
                Tolerance = tolerance,
                Status = "NOT-MEASURED",
                SourceFile = source,
                Date = "no live capture in this brief",
                Note = id == "6"
                    ? "Reference only: offline-combat play capture mean 0.30/s, max 0.58/s (not a live session)."
                    : "Needs one Unity slot (PLAN §4); not inferred from the sandbox."
            };
        }

        private static ProbeCounts ReadProbe(string path)
        {
            var result = new ProbeCounts();
            if (!File.Exists(path))
            {
                result.Error = "missing " + Path.GetFileName(path);
                return result;
            }

            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                var root = document.RootElement;
                if (!root.TryGetProperty("totals", out var totals)) throw new InvalidDataException("no totals");
                result.Cities = totals.TryGetProperty("cities", out var cities) ? cities.GetInt32() : 0;
                result.Houses = totals.TryGetProperty("houses", out var houses) ? houses.GetInt32() : 0;
                result.Persons = totals.TryGetProperty("persons", out var persons) ? persons.GetInt32() : 0;
                result.Available = true;
            }
            catch (Exception exception) when (exception is JsonException || exception is InvalidDataException)
            {
                result.Error = "unreadable live probe: " + exception.Message;
            }

            return result;
        }

        private static ProbeCounts MeasureSandbox(string repoRoot, bool fallback, bool storeys, bool planFootprint)
        {
            var result = new ProbeCounts();
            try
            {
                var inputs = ChainInputs.Load(repoRoot, 1);
                var cities = CityHouses.Build(inputs, 1, storeys, planFootprint);
                foreach (var city in cities)
                {
                    var field = DensityField.Build(city.Settlement);
                    var generation = PopulationGenerator.Generate(1, city.Settlement, city.Houses, field,
                        fallback ? null : inputs.Bedrooms);
                    result.Cities++;
                    result.Houses += city.Houses.Count;
                    result.Persons += generation.Persons;
                }

                result.Available = result.Cities > 0;
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException)
            {
                result.Error = exception.Message;
            }

            return result;
        }

        private static string Markdown(DriftReportData report, string outDir, string repoRoot)
        {
            var builder = new StringBuilder(2048);
            builder.AppendLine("# Drift dashboard — live vs sandbox (PLAN §4)");
            builder.AppendLine();
            builder.AppendLine("Generated " + report.GeneratedUtc + " by `Sandbox.dll drift`.");
            builder.AppendLine("Live population: `" + report.LiveProbe + "`. Sandbox: " + report.SandboxSource + ".");
            builder.AppendLine();
            builder.AppendLine("| # | control | live | sandbox | tolerance | status | source / date |");
            builder.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var row in report.Controls)
                builder.AppendLine("| " + row.Id + " | " + row.Description + " | " + row.LiveValue + " | " +
                                   row.SandboxValue + " | " + row.Tolerance + " | **" + row.Status + "** | " +
                                   row.SourceFile + " — " + row.Date + " |");
            builder.AppendLine();
            builder.AppendLine("**Row 1:** " + report.CauseNote);
            builder.AppendLine();
            foreach (var row in report.Controls)
                if (row.Id == "7")
                {
                    builder.AppendLine("**Row 7:** " + row.Note);
                    builder.AppendLine();
                    break;
                }

            builder.AppendLine("Rows 2–6 are **NOT-MEASURED**: they need a live Unity capture (PLAN §4), and this");
            builder.AppendLine("brief is read-only and never calls Unity. No number was tuned to make a row pass.");
            builder.AppendLine("Row 7 is expected **FAIL** for the recorded stand-ins, as documented above.");
            builder.AppendLine();
            builder.AppendLine("Regenerate: `dotnet tools\\offline-world\\sandbox\\.build\\current\\Sandbox.dll drift`");
            builder.AppendLine("(writes `drift.json` and this file to `" + Relative(repoRoot, outDir) + "`).");
            return builder.ToString();
        }

        private static int Count(DriftReportData report, string key) =>
            report.Summary.TryGetValue(key, out var count) ? count : 0;

        private static string ValueOf(string[] args, string name)
        {
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static string Relative(string repoRoot, string path)
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetFullPath(repoRoot).TrimEnd(Path.DirectorySeparatorChar) +
                       Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(root.Length).Replace('\\', '/')
                : full;
        }

        private sealed class ProbeCounts
        {
            public bool Available;
            public int Cities;
            public int Houses;
            public int Persons;
            public string Error;
        }
    }
}
