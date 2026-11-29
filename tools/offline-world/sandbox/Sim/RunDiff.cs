// RunDiff.cs — `Sandbox.dll diff <runA> <runB>` (brief 45B item 5).
//
// The two runs are compared through their own metrics.ndjson, so the report is made of the same numbers
// the golden hashes: a per-tick series (city sums), per-city end-of-run values and deltas, and the first
// tick where any city's metric differs (with the metric that diverged first).
//
// The frame diff uses the hourly PNGs the runs already wrote. Frames are only produced for one render
// city, so a divergence in a different city can be numerically real while its frame looks unchanged; the
// report says so rather than implying the image proves otherwise. `diff-<frameTick>.png` alternates
// dimmed unchanged pixels with red changed pixels. Exit 0 identical, 3 divergent, 2 bad input.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Zombera.Sandbox.Metrics;
using Zombera.Sandbox.Render;

namespace Zombera.Sandbox.Sim
{
    internal sealed class DiffFirst
    {
        public int Tick;
        public int Day;
        public string City;
        public string Metric;
        public double A;
        public double B;
        public double Delta;
    }

    internal sealed class DiffMax
    {
        public string Metric;
        public int Tick;
        public double Delta;
    }

    internal sealed class DiffCity
    {
        public string City;
        public bool PresentInA;
        public bool PresentInB;
        public int EndTick;
        public Dictionary<string, double> A = new(StringComparer.Ordinal);
        public Dictionary<string, double> B = new(StringComparer.Ordinal);
        public Dictionary<string, double> Delta = new(StringComparer.Ordinal);
        public int? FirstDivergenceTick;
        public string FirstDivergenceMetric;
        public DiffMax MaxAbs;
    }

    internal sealed class DiffTick
    {
        public int Tick;
        public int Day;
        public bool InA;
        public bool InB;
        public Dictionary<string, double> Delta = new(StringComparer.Ordinal);
    }

    internal sealed class DiffFrame
    {
        public int Tick;
        public string File;
        public int ChangedPixels;
        public int TotalPixels;
        public double ChangedFraction;
        public string Note;
    }

    internal sealed class DiffReport
    {
        public string RunA;
        public string RunB;
        public bool Identical;
        public int TickA;
        public int TickB;
        public string RenderCityA;
        public string RenderCityB;
        public int DivergentCityTicks;
        public string FramesNote;
        public int? FirstFrameWithChange;
        public DiffFirst FirstDivergence;
        public List<DiffCity> PerCity = new();
        public List<DiffTick> PerTick = new();
        public List<DiffFrame> Frames = new();
        public string Note;
    }

    internal static class RunDiff
    {
        private static readonly string[] Metrics =
        {
            "alive", "sheltering", "infected", "collapsed", "turned", "dead", "fled", "frontCells",
            "frontRadiusM"
        };

        public static int Run(string[] args)
        {
            try
            {
                return Execute(args);
            }
            catch (Exception exception) when (exception is IOException || exception is InvalidDataException ||
                                              exception is ArgumentException)
            {
                Console.Error.WriteLine("DIFF ERROR: " + exception.Message);
                return 2;
            }
        }

        private static int Execute(string[] args)
        {
            if (args.Length < 3)
            {
                Usage();
                return 2;
            }

            var runA = Path.GetFullPath(args[1]);
            var runB = Path.GetFullPath(args[2]);
            var outDir = ValueOf(args, "--out");
            outDir = outDir == null ? Path.Combine(runB, "diff") : Path.GetFullPath(outDir);
            foreach (var arg in args)
                if (arg.StartsWith("--", StringComparison.Ordinal) && arg != "--out")
                {
                    Console.Error.WriteLine("DIFF ERROR: unknown argument '" + arg + "'");
                    return 2;
                }

            var a = Load(runA);
            var b = Load(runB);
            var report = Compare(a, b, runA, runB);
            Directory.CreateDirectory(outDir);
            foreach (var stale in Directory.GetFiles(outDir, "diff-*.png")) File.Delete(stale);
            WriteFrames(report, a, b, outDir);

            var options = new JsonSerializerOptions
            {
                WriteIndented = true, IncludeFields = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            };
            var summaryPath = Path.Combine(outDir, "diff-summary.json");
            File.WriteAllText(summaryPath, JsonSerializer.Serialize(report, options) + "\n",
                new UTF8Encoding(false));

            if (report.Identical)
            {
                Console.WriteLine("DIFF identical runA=" + runA + " runB=" + runB + " ticks=" +
                                  (report.TickA + 1) + " summary=" + summaryPath);
            }
            else
            {
                var first = report.FirstDivergence;
                Console.WriteLine("DIFF divergent firstTick=" + first.Tick + " day=" + first.Day +
                                  " city=" + first.City + " metric=" + first.Metric + " a=" + N(first.A) +
                                  " b=" + N(first.B) + " delta=" + N(first.Delta) + " divergentCityTicks=" +
                                  report.DivergentCityTicks);
                Console.WriteLine("DIFF summary=" + summaryPath);
            }

            if (report.FramesNote != null) Console.WriteLine("DIFF frames: " + report.FramesNote);
            foreach (var frame in report.Frames)
                Console.WriteLine("DIFF frame=" + (frame.File ?? "(none)") + " changed=" + frame.ChangedPixels +
                                  "/" + frame.TotalPixels + (frame.Note == null ? string.Empty : " (" + frame.Note + ")"));
            return report.Identical ? 0 : 3;
        }

        private static void Usage()
        {
            Console.Error.WriteLine("usage: Sandbox.dll diff <runA> <runB> [--out <dir>]");
            Console.Error.WriteLine("       exit 0 = identical, 3 = divergent, 2 = bad input");
        }

        private static RunData Load(string runDir)
        {
            var metricsPath = Path.Combine(runDir, "metrics.ndjson");
            if (!File.Exists(metricsPath))
                throw new FileNotFoundException("metrics.ndjson missing in " + runDir, metricsPath);

            var data = new RunData { Dir = runDir };
            foreach (var row in MetricRows.Load(metricsPath).Rows)
            {
                data.ByCityTick[row.Tick + "|" + row.City] = row;
                data.Cities.Add(row.City);
                data.Ticks.Add(row.Tick);
                if (row.Tick > data.MaxTick) data.MaxTick = row.Tick;
                if (!data.Totals.TryGetValue(row.Tick, out var total))
                {
                    total = new MetricRow { Tick = row.Tick, Day = row.Day, City = "(all)" };
                    data.Totals[row.Tick] = total;
                }

                total.Add(row);
            }

            if (data.Ticks.Count == 0) throw new InvalidDataException("no metrics rows in " + metricsPath);
            data.RenderCity = ReadRenderCity(runDir);
            return data;
        }

        private static string ReadRenderCity(string runDir)
        {
            var path = Path.Combine(runDir, "summary.json");
            if (!File.Exists(path)) return null;
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(path));
                if (document.RootElement.TryGetProperty("RenderCity", out var value)) return value.GetString();
                if (document.RootElement.TryGetProperty("renderCity", out value)) return value.GetString();
            }
            catch (JsonException)
            {
            }

            return null;
        }

        private static DiffReport Compare(RunData a, RunData b, string runA, string runB)
        {
            var report = new DiffReport
            {
                RunA = runA, RunB = runB, TickA = a.MaxTick, TickB = b.MaxTick,
                RenderCityA = a.RenderCity, RenderCityB = b.RenderCity
            };

            var ticks = new SortedSet<int>(a.Ticks);
            ticks.UnionWith(b.Ticks);
            foreach (var tick in ticks)
            {
                a.Totals.TryGetValue(tick, out var sumA);
                b.Totals.TryGetValue(tick, out var sumB);
                var delta = new DiffTick { Tick = tick, Day = (sumA ?? sumB)?.Day ?? 0, InA = sumA != null,
                    InB = sumB != null };
                if (sumA != null && sumB != null)
                    foreach (var metric in Metrics)
                    {
                        var difference = sumB.Value(metric) - sumA.Value(metric);
                        if (Math.Abs(difference) > 1e-9) delta.Delta[metric] = difference;
                    }

                report.PerTick.Add(delta);
                CompareCitiesAtTick(report, a, b, tick);
            }

            BuildPerCity(report, a, b);
            report.Identical = report.FirstDivergence == null && report.DivergentCityTicks == 0;
            if (report.Identical) report.Note = "metrics are identical for every city and tick";
            else if (report.RenderCityA != null && report.RenderCityB != null &&
                     !string.Equals(report.RenderCityA, report.RenderCityB, StringComparison.Ordinal))
                report.Note = "runs render different cities (" + report.RenderCityA + " vs " + report.RenderCityB +
                              "); a frame diff cannot speak for the other city";
            return report;
        }

        private static void CompareCitiesAtTick(DiffReport report, RunData a, RunData b, int tick)
        {
            var cities = new SortedSet<string>(a.Cities);
            cities.UnionWith(b.Cities);
            foreach (var city in cities)
            {
                var hasA = a.ByCityTick.TryGetValue(tick + "|" + city, out var rowA);
                var hasB = b.ByCityTick.TryGetValue(tick + "|" + city, out var rowB);
                if (hasA && hasB)
                {
                    var first = FirstMetric(rowA, rowB);
                    if (first == null) continue;
                    report.DivergentCityTicks++;
                    report.FirstDivergence ??= Divergence(tick, rowA.Day, city, first, rowA.Value(first), rowB.Value(first));
                }
                else if (hasA != hasB)
                {
                    report.DivergentCityTicks++;
                    report.FirstDivergence ??= Divergence(tick, (rowA ?? rowB).Day, city, "row", hasA ? 1 : 0,
                        hasB ? 1 : 0);
                }
            }
        }

        private static string FirstMetric(MetricRow rowA, MetricRow rowB)
        {
            foreach (var metric in Metrics)
                if (Math.Abs(rowA.Value(metric) - rowB.Value(metric)) > 1e-9) return metric;
            return null;
        }

        private static DiffFirst Divergence(int tick, int day, string city, string metric, double a, double b)
        {
            return new DiffFirst { Tick = tick, Day = day, City = city, Metric = metric, A = a, B = b, Delta = b - a };
        }

        private static void BuildPerCity(DiffReport report, RunData a, RunData b)
        {
            var endTick = Math.Min(a.MaxTick, b.MaxTick);
            var cities = new SortedSet<string>(a.Cities);
            cities.UnionWith(b.Cities);
            foreach (var city in cities)
            {
                var hasA = a.ByCityTick.TryGetValue(endTick + "|" + city, out var rowA);
                var hasB = b.ByCityTick.TryGetValue(endTick + "|" + city, out var rowB);
                var cityReport = new DiffCity { City = city, EndTick = endTick, PresentInA = hasA, PresentInB = hasB };
                if (hasA) Fill(cityReport.A, rowA);
                if (hasB) Fill(cityReport.B, rowB);
                if (hasA && hasB)
                    foreach (var metric in Metrics)
                    {
                        var difference = rowB.Value(metric) - rowA.Value(metric);
                        cityReport.Delta[metric] = difference;
                    }

                var first = FirstCityDivergence(a, b, city);
                cityReport.FirstDivergenceTick = first?.Tick;
                cityReport.FirstDivergenceMetric = first?.Metric;
                cityReport.MaxAbs = MaxAbs(a, b, city);
                report.PerCity.Add(cityReport);
            }
        }

        private static DiffFirst FirstCityDivergence(RunData a, RunData b, string city)
        {
            var ticks = new SortedSet<int>(a.Ticks);
            ticks.UnionWith(b.Ticks);
            foreach (var tick in ticks)
            {
                var hasA = a.ByCityTick.TryGetValue(tick + "|" + city, out var rowA);
                var hasB = b.ByCityTick.TryGetValue(tick + "|" + city, out var rowB);
                if (hasA && hasB)
                {
                    var metric = FirstMetric(rowA, rowB);
                    if (metric != null) return Divergence(tick, rowA.Day, city, metric, rowA.Value(metric), rowB.Value(metric));
                }
                else if (hasA != hasB)
                {
                    return Divergence(tick, (rowA ?? rowB).Day, city, "row", hasA ? 1 : 0, hasB ? 1 : 0);
                }
            }

            return null;
        }

        private static DiffMax MaxAbs(RunData a, RunData b, string city)
        {
            DiffMax best = null;
            foreach (var tick in a.Ticks)
            {
                if (!a.ByCityTick.TryGetValue(tick + "|" + city, out var rowA)) continue;
                if (!b.ByCityTick.TryGetValue(tick + "|" + city, out var rowB)) continue;
                foreach (var metric in Metrics)
                {
                    var difference = Math.Abs(rowB.Value(metric) - rowA.Value(metric));
                    if (best != null && difference <= Math.Abs(best.Delta)) continue;
                    best = new DiffMax { Metric = metric, Tick = tick, Delta = rowB.Value(metric) - rowA.Value(metric) };
                }
            }

            return best;
        }

        private static void Fill(Dictionary<string, double> target, MetricRow row)
        {
            foreach (var metric in Metrics) target[metric] = row.Value(metric);
        }

        private static void WriteFrames(DiffReport report, RunData a, RunData b, string outDir)
        {
            var framesA = FrameMap(a.Dir);
            var framesB = FrameMap(b.Dir);
            var common = new SortedSet<int>(framesA.Keys);
            common.IntersectWith(framesB.Keys);
            if (common.Count == 0)
            {
                report.Note = (report.Note == null ? string.Empty : report.Note + "; ") +
                              "no common frame ticks to diff";
                report.FramesNote = "no common frame ticks";
                return;
            }

            var renderCity = report.RenderCityA ?? report.RenderCityB ?? "(unknown)";
            var first = report.FirstDivergence;
            var note = "frames render " + renderCity + " only";
            if (first != null)
            {
                note += "; metric first divergence tick " + first.Tick + " in " + first.City;
            }

            var wanted = new SortedSet<int>();
            var firstNote = (string)null;
            if (first != null)
            {
                var after = -1;
                foreach (var tick in common)
                    if (tick >= first.Tick)
                    {
                        after = tick;
                        break;
                    }

                var startTick = after >= 0 ? after : common.Max;
                var visible = FirstChangedFrame(common, startTick, framesA, framesB);
                report.FirstFrameWithChange = visible;
                firstNote = visible.HasValue
                    ? "first frame with changed pixels is tick " + visible.Value
                    : "no frame shows a changed pixel";
                note += "; " + firstNote;
                wanted.Add(visible ?? startTick);
            }

            report.FramesNote = note;
            wanted.Add(common.Max);
            foreach (var tick in wanted)
                WriteFrame(report, framesA[tick], framesB[tick], tick, outDir,
                    first != null && tick == wanted.Min ? firstNote : null);
        }

        private static int? FirstChangedFrame(SortedSet<int> common, int fromTick,
            SortedDictionary<int, string> framesA, SortedDictionary<int, string> framesB)
        {
            foreach (var tick in common)
            {
                if (tick < fromTick) continue;
                if (FrameDiff.HasVisibleChange(framesA[tick], framesB[tick])) return tick;
            }

            return null;
        }

        private static void WriteFrame(DiffReport report, string pathA, string pathB, int tick, string outDir,
            string note)
        {
            var result = FrameDiff.Compare(pathA, pathB, tick, outDir);
            if (result == null) return;
            report.Frames.Add(new DiffFrame
            {
                Tick = tick, File = result.File, ChangedPixels = result.ChangedPixels,
                TotalPixels = result.TotalPixels, ChangedFraction = result.ChangedFraction,
                Note = result.Note ?? note
            });
        }

        private static SortedDictionary<int, string> FrameMap(string runDir)
        {
            var map = new SortedDictionary<int, string>();
            var directory = Path.Combine(runDir, "frames");
            if (!Directory.Exists(directory)) return map;
            foreach (var path in Directory.GetFiles(directory, "*.png"))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                if (name.Length < 2 || name[0] != 't') continue;
                if (int.TryParse(name.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var tick))
                    map[tick] = path;
            }

            return map;
        }

        private static string ValueOf(string[] args, string name)
        {
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private sealed class RunData
        {
            public string Dir;
            public string RenderCity;
            public readonly Dictionary<string, MetricRow> ByCityTick = new(StringComparer.Ordinal);
            public readonly SortedDictionary<int, MetricRow> Totals = new();
            public readonly SortedSet<string> Cities = new(StringComparer.Ordinal);
            public readonly SortedSet<int> Ticks = new();
            public int MaxTick = -1;
        }
    }
}
