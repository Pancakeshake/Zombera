// ScenarioAssertions.cs — evaluates the four assertion kinds against a finished run's own files.
//
// metricAtDay reads metrics.ndjson (the same file the golden hashes), so the scenario verdict and the
// metric series can never disagree. eventExists reads events.ndjson. noZombiesNearPlayerHome reads the
// monitor the tick loop ran on every world tick. invariant reads summary.json's invariant list.
//
// metricAtDay is evaluated at the LAST world tick of the requested day: that is the day-boundary sample
// (tick = day * 4800 with no forced day), which is the sample summary.json's Day3/Day7 blocks use too.
//
// NOTE ON eventExists: an assertion's own `kind` is "eventExists", so the event kind it looks for is the
// separate `eventKind` field (or `name`, accepted as an alias). The brief's shorthand {kind, city?,
// beforeDay} cannot use `kind` twice; the shipped scenarios use "eventKind".

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Zombera.Sandbox.Sim
{
    internal static class ScenarioAssertions
    {
        public static AssertionReport Evaluate(ScenarioAssertion assertion, SandboxResult result, string runDir,
            Func<string, string> resolveCity)
        {
            var kind = assertion.Kind ?? string.Empty;
            if (string.Equals(kind, "metricAtDay", StringComparison.OrdinalIgnoreCase))
                return MetricAtDay(assertion, runDir, resolveCity);
            if (string.Equals(kind, "noZombiesNearPlayerHome", StringComparison.OrdinalIgnoreCase))
                return NearHome(assertion, result);
            if (string.Equals(kind, "invariant", StringComparison.OrdinalIgnoreCase))
                return Invariant(assertion, result);
            if (string.Equals(kind, "eventExists", StringComparison.OrdinalIgnoreCase))
                return EventExists(assertion, runDir, resolveCity);

            return new AssertionReport
            {
                Kind = kind, Pass = false, Expected = "a known assertion kind",
                Actual = "unknown kind '" + kind + "'"
            };
        }

        private static AssertionReport MetricAtDay(ScenarioAssertion assertion, string runDir,
            Func<string, string> resolveCity)
        {
            var metric = assertion.Metric ?? "turned";
            var day = assertion.Day ?? 0;
            var op = assertion.Op ?? ">=";
            var value = assertion.Value ?? 0d;
            var cityId = assertion.City == null ? null : resolveCity(assertion.City);
            var expected = metric + (assertion.City == null ? " (all cities)" : " in " + assertion.City) +
                           " @day" + day + " " + op + " " + value.ToString(CultureInfo.InvariantCulture);

            var rows = MetricRows.Load(Path.Combine(runDir, "metrics.ndjson"));
            var sample = rows.LastForDay(day, cityId);
            if (sample == null)
            {
                return new AssertionReport
                {
                    Kind = "metricAtDay", Pass = false, Expected = expected,
                    Actual = "no metrics sample for day " + day +
                             (assertion.City == null ? string.Empty : " city " + assertion.City + " (" +
                                 cityId + ")")
                };
            }

            var actual = sample.Value(metric);
            var pass = Compare(actual, op, value);
            return new AssertionReport
            {
                Kind = "metricAtDay", Pass = pass, Expected = expected,
                Actual = metric + " = " + actual.ToString("0.###", CultureInfo.InvariantCulture) + " at tick " +
                         sample.Tick.ToString(CultureInfo.InvariantCulture),
                FirstFailingTick = pass ? null : sample.Tick
            };
        }

        private static AssertionReport NearHome(ScenarioAssertion assertion, SandboxResult result)
        {
            var radius = assertion.RadiusM ?? 3f;
            if (result.PlayerHome == null)
            {
                return new AssertionReport
                {
                    Kind = "noZombiesNearPlayerHome", Pass = false,
                    Expected = "a resolved player home", Actual = "no player home was resolved"
                };
            }

            var pass = result.HomeViolations == 0;
            return new AssertionReport
            {
                Kind = "noZombiesNearPlayerHome", Pass = pass,
                Expected = "0 turned records within the home footprint + " +
                           radius.ToString("0.#", CultureInfo.InvariantCulture) + " m on every tick",
                Actual = pass
                    ? "0 violations over " + result.WorldTicks + " world ticks, home " + result.PlayerHome.Id +
                      " (" + result.PlayerHome.CityId + ")"
                    : result.HomeViolations + " turned records at the worst tick, " + result.HomeViolationTicks +
                      " failing ticks",
                FirstFailingTick = result.HomeFirstTick < 0 ? null : result.HomeFirstTick
            };
        }

        private static AssertionReport Invariant(ScenarioAssertion assertion, SandboxResult result)
        {
            var name = assertion.Name ?? string.Empty;
            var found = result.Summary.Invariants.Find(item =>
                string.Equals(item.Id, name, StringComparison.Ordinal));
            if (found == null)
            {
                return new AssertionReport
                {
                    Kind = "invariant", Pass = false, Expected = "invariant '" + name + "'",
                    Actual = "no such invariant in this run"
                };
            }

            return new AssertionReport
            {
                Kind = "invariant", Pass = found.Passed, Expected = "invariant '" + name + "' passes",
                Actual = (found.Passed ? "PASS: " : "FAIL: ") + found.Detail
            };
        }

        private static AssertionReport EventExists(ScenarioAssertion assertion, string runDir,
            Func<string, string> resolveCity)
        {
            var kind = assertion.EventKind ?? assertion.Name ?? "turn";
            var wanted = assertion.City == null ? null : resolveCity(assertion.City);
            var beforeDay = assertion.BeforeDay ?? int.MaxValue;
            var path = Path.Combine(runDir, "events.ndjson");
            var expected = "an event eventKind=" + kind + (wanted == null ? string.Empty : " city=" + wanted) +
                           " before day " + beforeDay;

            if (!File.Exists(path))
            {
                return new AssertionReport
                {
                    Kind = "eventExists", Pass = false, Expected = expected, Actual = "events.ndjson missing"
                };
            }

            var first = FindEvent(path, kind, wanted, beforeDay);
            return new AssertionReport
            {
                Kind = "eventExists", Pass = first != null, Expected = expected,
                Actual = first == null ? "no matching event" : "first match: " + first
            };
        }

        private static string FindEvent(string path, string kind, string city, int beforeDay)
        {
            foreach (var line in File.ReadLines(path))
            {
                if (line.Length == 0) continue;
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                if (!TryGet(root, "kind", out var eventKind) || eventKind != kind) continue;
                if (city != null && (!TryGet(root, "city", out var eventCity) || eventCity != city)) continue;
                if (root.TryGetProperty("day", out var day) && day.GetInt32() >= beforeDay) continue;
                return line;
            }

            return null;
        }

        private static bool TryGet(JsonElement root, string name, out string value)
        {
            value = null;
            if (!root.TryGetProperty(name, out var element)) return false;
            value = element.GetString();
            return value != null;
        }

        private static bool Compare(double actual, string op, double expected)
        {
            switch (op)
            {
                case ">=": return actual >= expected;
                case "<=": return actual <= expected;
                case ">": return actual > expected;
                case "<": return actual < expected;
                case "==": return Math.Abs(actual - expected) < 1e-9;
                case "!=": return Math.Abs(actual - expected) >= 1e-9;
                default: return false;
            }
        }
    }

    /// <summary>One metrics line, reduced to the fields an assertion can name.</summary>
    internal sealed class MetricRow
    {
        public int Tick;
        public int Day;
        public string City;
        public double Alive, Sheltering, Infected, Collapsed, Turned, Dead, Fled, FrontCells, FrontRadiusM;

        public double Value(string metric)
        {
            switch (metric)
            {
                case "alive": return Alive;
                case "sheltering": return Sheltering;
                case "infected": return Infected;
                case "collapsed": return Collapsed;
                case "turned": return Turned;
                case "dead": return Dead;
                case "fled": return Fled;
                case "frontCells": return FrontCells;
                case "frontRadiusM": return FrontRadiusM;
                default: return double.NaN;
            }
        }

        public void Add(MetricRow other)
        {
            Alive += other.Alive;
            Sheltering += other.Sheltering;
            Infected += other.Infected;
            Collapsed += other.Collapsed;
            Turned += other.Turned;
            Dead += other.Dead;
            Fled += other.Fled;
            FrontCells += other.FrontCells;
            if (other.FrontRadiusM > FrontRadiusM) FrontRadiusM = other.FrontRadiusM;
        }
    }

    internal sealed class MetricRows
    {
        private readonly List<MetricRow> _rows = new(16384);

        /// <summary>Every parsed line, in file order; the sweep needs the whole series, not one day.</summary>
        public IReadOnlyList<MetricRow> Rows => _rows;

        public static MetricRows Load(string path)
        {
            var rows = new MetricRows();
            if (!File.Exists(path)) return rows;
            foreach (var line in File.ReadLines(path))
            {
                if (line.Length == 0) continue;
                var row = Parse(line);
                if (row != null) rows._rows.Add(row);
            }

            return rows;
        }

        /// <summary>
        ///     The last sample of <paramref name="day" />: one city's row, or the sum across all cities at
        ///     that day's last tick when <paramref name="city" /> is null.
        /// </summary>
        public MetricRow LastForDay(int day, string city)
        {
            var lastTick = -1;
            for (var i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                if (row.Day != day) continue;
                if (city != null && !string.Equals(row.City, city, StringComparison.OrdinalIgnoreCase)) continue;
                if (row.Tick > lastTick) lastTick = row.Tick;
            }

            if (lastTick < 0) return null;
            if (city != null)
            {
                for (var i = _rows.Count - 1; i >= 0; i--)
                {
                    var row = _rows[i];
                    if (row.Tick == lastTick && row.Day == day &&
                        string.Equals(row.City, city, StringComparison.OrdinalIgnoreCase)) return row;
                }

                return null;
            }

            var total = new MetricRow { Tick = lastTick, Day = day, City = "(all)" };
            for (var i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                if (row.Tick == lastTick && row.Day == day) total.Add(row);
            }

            return total;
        }

        private static MetricRow Parse(string line)
        {
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                return new MetricRow
                {
                    Tick = root.GetProperty("tick").GetInt32(),
                    Day = root.GetProperty("day").GetInt32(),
                    City = root.GetProperty("city").GetString(),
                    Alive = Number(root, "alive"),
                    Sheltering = Number(root, "sheltering"),
                    Infected = Number(root, "infected"),
                    Collapsed = Number(root, "collapsed"),
                    Turned = Number(root, "turned"),
                    Dead = Number(root, "dead"),
                    Fled = Number(root, "fled"),
                    FrontCells = Number(root, "frontCells"),
                    FrontRadiusM = Number(root, "frontRadiusM")
                };
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static double Number(JsonElement root, string name) =>
            root.TryGetProperty(name, out var value) ? value.GetDouble() : 0d;
    }
}
