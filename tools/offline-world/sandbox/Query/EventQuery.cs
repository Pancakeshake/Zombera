// EventQuery.cs — `Sandbox.dll query <runDir> <question>` over a finished run's events.ndjson.
//
// Three questions, each answerable from the trace alone:
//   why-turned <personId>      the whole recorded chain for one record: collapse -> turn/spawn -> death
//   first-infection <city>     the earliest collapse in a city (the first observable infection stage)
//   events [--city X] [--kind K] [--day D]   the matching trace lines, in file order
//
// The personId is the city-local PopulationStore.PersonId, which is what an event line carries; pass the
// city with --city when an id is ambiguous across cities. Exit 0 when something matched, 1 when nothing
// did (or the question was malformed), so a shell can branch on it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Zombera.Sandbox.Sim
{
    internal static class EventQuery
    {
        public static int Run(string[] args)
        {
            if (args.Length < 3)
            {
                Usage();
                return 1;
            }

            var runDir = args[1];
            var question = args[2];
            var path = Path.Combine(runDir, "events.ndjson");
            if (!File.Exists(path))
            {
                Console.Error.WriteLine("ERROR: " + path + " does not exist; run with --trace (scenario runs always trace)");
                return 1;
            }

            var cities = CityNames.Load(Path.Combine(runDir, "summary.json"));
            if (string.Equals(question, "why-turned", StringComparison.OrdinalIgnoreCase))
                return WhyTurned(path, args, cities);
            if (string.Equals(question, "first-infection", StringComparison.OrdinalIgnoreCase))
                return FirstInfection(path, args, cities);
            if (string.Equals(question, "events", StringComparison.OrdinalIgnoreCase))
                return Events(path, args, cities);

            Usage();
            return 1;
        }

        private static void Usage()
        {
            Console.Error.WriteLine("usage: Sandbox.dll query <runDir> why-turned <personId> [--city X]");
            Console.Error.WriteLine("       Sandbox.dll query <runDir> first-infection <city>");
            Console.Error.WriteLine("       Sandbox.dll query <runDir> events [--city X] [--kind K] [--day D]");
        }

        private static int WhyTurned(string path, string[] args, CityNames cities)
        {
            if (!int.TryParse(args[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var personId))
            {
                Console.Error.WriteLine("ERROR: why-turned needs a numeric personId");
                return 1;
            }

            var city = cities.Resolve(ValueOf(args, "--city"));
            var matches = new List<EventLine>();
            foreach (var line in File.ReadLines(path))
            {
                var parsed = EventLine.Parse(line);
                if (parsed == null || parsed.PersonId != personId) continue;
                if (city != null && !string.Equals(parsed.City, city, StringComparison.OrdinalIgnoreCase)) continue;
                matches.Add(parsed);
            }

            if (matches.Count == 0)
            {
                Console.WriteLine("no events for person " + personId + (city == null ? string.Empty : " in " + city));
                return 1;
            }

            Console.WriteLine("person " + personId + " (" + matches[0].City + ", house " + matches[0].HouseId + "):");
            foreach (var match in matches) Console.WriteLine("  " + match.Describe());
            return 0;
        }

        private static int FirstInfection(string path, string[] args, CityNames cities)
        {
            var city = cities.Resolve(args[3]);
            EventLine first = null;
            foreach (var line in File.ReadLines(path))
            {
                var parsed = EventLine.Parse(line);
                if (parsed == null) continue;
                if (!string.Equals(parsed.City, city, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(parsed.Kind, "collapse", StringComparison.OrdinalIgnoreCase)) continue;
                if (first != null && parsed.Tick >= first.Tick) continue;
                first = parsed;
            }

            if (first == null)
            {
                Console.WriteLine("no collapse event in " + city);
                return 1;
            }

            Console.WriteLine("first infection in " + city + ": " + first.Describe());
            return 0;
        }

        private static int Events(string path, string[] args, CityNames cities)
        {
            var city = cities.Resolve(ValueOf(args, "--city"));
            var kind = ValueOf(args, "--kind");
            var dayText = ValueOf(args, "--day");
            int? day = null;
            if (dayText != null) day = int.Parse(dayText, CultureInfo.InvariantCulture);

            var count = 0;
            foreach (var line in File.ReadLines(path))
            {
                var parsed = EventLine.Parse(line);
                if (parsed == null) continue;
                if (city != null && !string.Equals(parsed.City, city, StringComparison.OrdinalIgnoreCase)) continue;
                if (kind != null && !string.Equals(parsed.Kind, kind, StringComparison.OrdinalIgnoreCase)) continue;
                if (day.HasValue && parsed.Day != day.Value) continue;
                Console.WriteLine(parsed.Raw);
                count++;
            }

            Console.WriteLine("events=" + count);
            return count == 0 ? 1 : 0;
        }

        private static string ValueOf(string[] args, string name)
        {
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        /// <summary>
        ///     Maps a display name ("Metropolis_1") to the settlement id the event lines carry, using the
        ///     run's own summary.json. A value that is already an id (or unknown) passes through unchanged.
        /// </summary>
        private sealed class CityNames
        {
            private readonly Dictionary<string, string> _byName = new(StringComparer.OrdinalIgnoreCase);

            public static CityNames Load(string summaryPath)
            {
                var names = new CityNames();
                if (!File.Exists(summaryPath)) return names;
                try
                {
                    using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(summaryPath));
                    if (!TryProperty(document.RootElement, "cities", "Cities", out var cities)) return names;
                    foreach (var city in cities.EnumerateArray())
                    {
                        var id = TryProperty(city, "id", "Id", out var idValue) ? idValue.GetString() : null;
                        var name = TryProperty(city, "name", "Name", out var nameValue) ? nameValue.GetString() : null;
                        if (id == null) continue;
                        names._byName[id] = id;
                        if (!string.IsNullOrEmpty(name)) names._byName[name] = id;
                    }
                }
                catch (System.Text.Json.JsonException)
                {
                }

                return names;
            }

            // summary.json is serialized with the default PascalCase property names.
            private static bool TryProperty(System.Text.Json.JsonElement root, string lower, string upper,
                out System.Text.Json.JsonElement value)
            {
                return root.TryGetProperty(lower, out value) || root.TryGetProperty(upper, out value);
            }

            public string Resolve(string value)
            {
                if (value == null) return null;
                return _byName.TryGetValue(value, out var id) ? id : value;
            }
        }

        /// <summary>The printed fields of one trace line, plus the raw line for `events`.</summary>
        private sealed class EventLine
        {
            public int Tick;
            public int Day;
            public string Time;
            public string City;
            public int PersonId;
            public int HouseId;
            public string Kind;
            public string Cause;
            public float X;
            public float Z;
            public string Raw;

            public static EventLine Parse(string raw)
            {
                if (string.IsNullOrWhiteSpace(raw) || raw[0] != '{') return null;
                try
                {
                    using var document = System.Text.Json.JsonDocument.Parse(raw);
                    var root = document.RootElement;
                    return new EventLine
                    {
                        Tick = root.GetProperty("tick").GetInt32(),
                        Day = root.GetProperty("day").GetInt32(),
                        Time = root.GetProperty("time").GetString(),
                        City = root.GetProperty("city").GetString(),
                        PersonId = root.GetProperty("personId").GetInt32(),
                        HouseId = root.GetProperty("houseId").GetInt32(),
                        Kind = root.GetProperty("kind").GetString(),
                        Cause = root.GetProperty("cause").GetString(),
                        X = root.GetProperty("x").GetSingle(),
                        Z = root.GetProperty("z").GetSingle(),
                        Raw = raw
                    };
                }
                catch (Exception exception) when (exception is System.Text.Json.JsonException ||
                                                  exception is KeyNotFoundException)
                {
                    return null;
                }
            }

            public string Describe()
            {
                return "tick " + Tick.ToString(CultureInfo.InvariantCulture) + " day " +
                       Day.ToString(CultureInfo.InvariantCulture) + " " + Time + " " + City + " " + Kind +
                       " (" + Cause + ") at " + X.ToString("F2", CultureInfo.InvariantCulture) + "," +
                       Z.ToString("F2", CultureInfo.InvariantCulture);
            }
        }
    }
}
