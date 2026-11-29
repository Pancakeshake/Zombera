// SeedSweep.cs — `--seeds 1,2,3,7,42` (brief 45B item 7). Runs the same shipped simulation once per
// seed and reports, per metric, mean / p5 / p95 / min / max plus a per-seed table in sweep.json.
//
// A seed whose recorded chain or city-layout replica is absent is reported as NOT-AVAILABLE and is left
// out of the statistics. Nothing is generated here: the city-layout lab's runner is a different tool and
// this brief is read-only over its output. Day 3 and day 7 are always measured, so a shorter --days is
// raised to 7 (and reported as such).
//
// Time to 50% turned is the first world tick whose city-summed `turned` reaches half the run's records,
// converted to in-game days (TicksPerGameDay = 4,800). It is null when the run never reaches it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Zombera.Sandbox.Inputs;
using Zombera.Sandbox.Sim;

namespace Zombera.Sandbox.Metrics
{
    internal sealed class SweepStat
    {
        public int Count;
        public double Mean;
        public double P5;
        public double P95;
        public double Min;
        public double Max;
    }

    internal sealed class SweepSeed
    {
        public int Seed;
        public string Status;
        public string Reason;
        public string RunDir;
        public double? TurnedDay3;
        public double? DeadDay3;
        public double? ShelteringDay3;
        public double? FrontRadiusDay3;
        public double? TurnedDay7;
        public double? DeadDay7;
        public double? ShelteringDay7;
        public double? FrontRadiusDay7;
        public double? TimeTo50TurnedDays;
        public string TimeTo50TurnedBasis;
    }

    internal sealed class SweepReport
    {
        public List<int> Seeds = new();
        public int Days;
        public string GeneratedUtc;
        public string MetricNote;
        public List<SweepSeed> PerSeed = new();
        public Dictionary<string, SweepStat> Metrics = new();
    }

    internal static class SeedSweep
    {
        private static readonly string[] MetricNames =
        {
            "turnedDay3", "deadDay3", "shelteringDay3", "frontRadiusDay3",
            "turnedDay7", "deadDay7", "shelteringDay7", "frontRadiusDay7", "timeTo50TurnedDays"
        };

        public static int Run(SandboxOptions options, string repoRoot)
        {
            options.Days = Math.Max(options.Days, 7);
            options.OutDir = Path.GetFullPath(options.OutDir ?? Path.Combine(repoRoot, "artifacts",
                "offline-world", "sandbox", "out", "sweep", Program.NewRunId()));
            Directory.CreateDirectory(options.OutDir);

            var report = new SweepReport
            {
                Seeds = new List<int>(options.Seeds),
                Days = options.Days,
                GeneratedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                MetricNote = "frontRadius is the maximum over cities; timeTo50TurnedDays is null when never reached"
            };
            Console.WriteLine("SWEEP seeds=" + string.Join(",", options.Seeds) + " days=" + options.Days +
                              " out=" + options.OutDir);

            foreach (var seed in options.Seeds)
            {
                var row = Measure(seed, options, repoRoot);
                report.PerSeed.Add(row);
                if (row.Status == "MEASURED")
                    Console.WriteLine("SWEEP seed=" + seed + " turned@3=" + F(row.TurnedDay3) +
                                      " turned@7=" + F(row.TurnedDay7) + " sheltering@7=" +
                                      F(row.ShelteringDay7) + " t50=" + F(row.TimeTo50TurnedDays) + " d");
                else
                    Console.WriteLine("SWEEP seed=" + seed + " NOT-AVAILABLE: " + row.Reason);
            }

            BuildStatistics(report);
            Write(report, Path.Combine(options.OutDir, "sweep.json"));
            foreach (var pair in report.Metrics)
                Console.WriteLine("  " + pair.Key + " mean=" + N(pair.Value.Mean) + " p5=" + N(pair.Value.P5) +
                                  " p95=" + N(pair.Value.P95) + " min=" + N(pair.Value.Min) + " max=" +
                                  N(pair.Value.Max) + " n=" + pair.Value.Count);
            var measured = report.PerSeed.Count(row => row.Status == "MEASURED");
            Console.WriteLine("SWEEP measured=" + measured + "/" + report.PerSeed.Count + " sweep=" +
                              Path.Combine(options.OutDir, "sweep.json"));
            return 0;
        }

        private static SweepSeed Measure(int seed, SandboxOptions options, string repoRoot)
        {
            var chain = Path.Combine(repoRoot, "artifacts", "offline-world", "chain", "seed-" + seed);
            var layout = Path.Combine(repoRoot, "artifacts", "offline-world", "city-layout", "seed-" + seed);
            if (!Directory.Exists(chain) || !Directory.Exists(layout))
            {
                return new SweepSeed
                {
                    Seed = seed, Status = "NOT-AVAILABLE",
                    Reason = "seed-" + seed + " inputs are not recorded (" +
                             (Directory.Exists(chain) ? "chain present" : "chain missing") + ", " +
                             (Directory.Exists(layout) ? "layout present" : "layout missing") + ")"
                };
            }

            var runDir = Path.GetFullPath(Path.Combine(options.OutDir, "seed-" + seed));
            var runOptions = new SandboxOptions
            {
                Seed = seed, Days = options.Days, OutDir = runDir, RepoRoot = repoRoot,
                PopulationFallback = options.PopulationFallback, StoreysFromData = options.StoreysFromData,
                PlanFootprint = options.PlanFootprint
            };
            try
            {
                var inputs = ChainInputs.Load(repoRoot, seed);
                var cities = CityHouses.Build(inputs, seed, options.StoreysFromData, options.PlanFootprint);
                if (cities.Count == 0)
                    return new SweepSeed { Seed = seed, Status = "NOT-AVAILABLE", Reason = "seed-" + seed + " has no houses" };
                var result = SandboxRun.Run(inputs, cities, runOptions);
                return FromResult(seed, runDir, result);
            }
            catch (Exception exception) when (exception is DirectoryNotFoundException ||
                                              exception is FileNotFoundException)
            {
                return new SweepSeed
                {
                    Seed = seed, Status = "NOT-AVAILABLE", Reason = exception.Message
                };
            }
        }

        private static SweepSeed FromResult(int seed, string runDir, SandboxResult result)
        {
            var summary = result.Summary;
            var rows = MetricRows.Load(Path.Combine(runDir, "metrics.ndjson")).Rows;
            var records = summary.Totals.Records;
            var row = new SweepSeed
            {
                Seed = seed, Status = "MEASURED", RunDir = runDir,
                TurnedDay3 = Sum(summary, 3, block => block.Turned),
                DeadDay3 = Sum(summary, 3, block => block.Dead),
                ShelteringDay3 = Sum(summary, 3, block => block.Sheltering),
                FrontRadiusDay3 = Max(summary, 3),
                TurnedDay7 = Sum(summary, 7, block => block.Turned),
                DeadDay7 = Sum(summary, 7, block => block.Dead),
                ShelteringDay7 = Sum(summary, 7, block => block.Sheltering),
                FrontRadiusDay7 = Max(summary, 7)
            };

            var half = TimeToHalfTurned(rows, records);
            row.TimeTo50TurnedDays = half;
            row.TimeTo50TurnedBasis = "first world tick with city-summed turned at least " +
                                      (records * 0.5).ToString("0", CultureInfo.InvariantCulture) +
                                      " of " + records + " records";
            return row;
        }

        /// <summary>First tick whose sum over cities reaches half of the run's records, in in-game days.</summary>
        private static double? TimeToHalfTurned(IReadOnlyList<MetricRow> rows, int records)
        {
            if (records <= 0) return null;
            var target = records * 0.5;
            var totals = new SortedDictionary<int, double>();
            foreach (var row in rows)
            {
                totals.TryGetValue(row.Tick, out var sum);
                totals[row.Tick] = sum + row.Turned;
            }

            foreach (var pair in totals)
                if (pair.Value >= target)
                    return pair.Key / (double)SimClock.TicksPerGameDay;
            return null;
        }

        private static double? Sum(SummaryRoot summary, int day, Func<CountBlock, double> select)
        {
            double total = 0;
            var found = false;
            foreach (var city in summary.Cities)
            {
                var block = day == 3 ? city.Day3 : city.Day7;
                if (block == null) continue;
                total += select(block);
                found = true;
            }

            return found ? total : null;
        }

        private static double? Max(SummaryRoot summary, int day)
        {
            double max = 0;
            var found = false;
            foreach (var city in summary.Cities)
            {
                var block = day == 3 ? city.Day3 : city.Day7;
                if (block == null) continue;
                if (block.FrontRadiusM > max) max = block.FrontRadiusM;
                found = true;
            }

            return found ? max : null;
        }

        private static void BuildStatistics(SweepReport report)
        {
            var measured = report.PerSeed.Where(row => row.Status == "MEASURED").ToList();
            foreach (var metric in MetricNames)
            {
                var values = new List<double>();
                foreach (var row in measured)
                {
                    var value = Value(row, metric);
                    if (value.HasValue) values.Add(value.Value);
                }

                if (values.Count == 0) continue;
                values.Sort();
                report.Metrics[metric] = new SweepStat
                {
                    Count = values.Count,
                    Mean = values.Average(),
                    P5 = Percentile(values, 0.05),
                    P95 = Percentile(values, 0.95),
                    Min = values[0],
                    Max = values[values.Count - 1]
                };
            }
        }

        /// <summary>Linear-interpolated percentile over a sorted list (n=1 returns the only value).</summary>
        private static double Percentile(List<double> sorted, double percentile)
        {
            if (sorted.Count == 1) return sorted[0];
            var rank = (sorted.Count - 1) * percentile;
            var low = (int)Math.Floor(rank);
            var high = (int)Math.Ceiling(rank);
            if (low == high) return sorted[low];
            var fraction = rank - low;
            return sorted[low] + (sorted[high] - sorted[low]) * fraction;
        }

        private static double? Value(SweepSeed row, string metric)
        {
            switch (metric)
            {
                case "turnedDay3": return row.TurnedDay3;
                case "deadDay3": return row.DeadDay3;
                case "shelteringDay3": return row.ShelteringDay3;
                case "frontRadiusDay3": return row.FrontRadiusDay3;
                case "turnedDay7": return row.TurnedDay7;
                case "deadDay7": return row.DeadDay7;
                case "shelteringDay7": return row.ShelteringDay7;
                case "frontRadiusDay7": return row.FrontRadiusDay7;
                case "timeTo50TurnedDays": return row.TimeTo50TurnedDays;
                default: return null;
            }
        }

        private static void Write(SweepReport report, string path)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true, IncludeFields = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            File.WriteAllText(path, JsonSerializer.Serialize(report, options) + "\n", new UTF8Encoding(false));
        }

        private static string F(double? value) =>
            value.HasValue ? value.Value.ToString("0.##", CultureInfo.InvariantCulture) : "n/a";

        private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
