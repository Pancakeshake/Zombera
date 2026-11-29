// EventTrace.cs — events.ndjson: one line per turn, collapse, spawn (a materialised zombie), death and
// shelter change, with the fixed shape the brief asks for:
//   {tick, day, time, city, personId, houseId, kind, cause, x, z}
//
// It is written ONLY when --trace (or a scenario that needs it) is passed. The golden hashes metrics,
// summary and the PNGs, and an extra file would still be invisible there, but keeping the default run's
// folder byte-identical is the stronger guarantee, so the writer is opt-in.
//
// The events are DERIVED from the product's own state column, not from a parallel model: a world tick
// snapshot before/after OutbreakStep.Step is compared per record, and the first state transition wins.
// That is why an event's tick is the tick the product actually changed the record on.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    internal sealed class SimEvent
    {
        public int Tick { get; set; }
        public int Day { get; set; }
        public string Time { get; set; }
        public string City { get; set; }
        public int PersonId { get; set; }
        public int HouseId { get; set; }
        public string Kind { get; set; }
        public string Cause { get; set; }
        public float X { get; set; }
        public float Z { get; set; }

        public string ToLine()
        {
            var builder = new StringBuilder(192);
            builder.Append("{\"tick\":").Append(Tick.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"day\":").Append(Day.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"time\":\"").Append(Time).Append('"');
            builder.Append(",\"city\":\"").Append(City).Append('"');
            builder.Append(",\"personId\":").Append(PersonId.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"houseId\":").Append(HouseId.ToString(CultureInfo.InvariantCulture));
            builder.Append(",\"kind\":\"").Append(Kind).Append('"');
            builder.Append(",\"cause\":\"").Append(Cause).Append('"');
            builder.Append(",\"x\":").Append(Number(X));
            builder.Append(",\"z\":").Append(Number(Z));
            builder.Append('}');
            return builder.ToString();
        }

        private static string Number(float value) =>
            value.ToString("F2", CultureInfo.InvariantCulture);
    }

    internal sealed class EventTrace : IDisposable
    {
        private readonly Dictionary<string, int[]> _previous = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int[]> _labHouseIds = new(StringComparer.Ordinal);
        private readonly List<SimEvent> _tick = new(256);
        private StreamWriter _writer;

        public EventTrace(string runDirectory, bool enabled, Dictionary<string, int[]> labHouseIds = null)
        {
            if (!enabled) return;
            if (labHouseIds != null) _labHouseIds = labHouseIds;
            var path = System.IO.Path.Combine(runDirectory, "events.ndjson");
            _writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        }

        /// <summary>Injects an event that the state diff cannot see (a scenario trigger).</summary>
        public void Add(SimEvent value)
        {
            if (_writer == null) return;
            _tick.Add(value);
        }

        /// <summary>Records every state change since the previous world tick, then writes the tick's lines.</summary>
        public void Observe(CityRuntime city, SimClock clock, int day, PopulationStore store)
        {
            if (_writer == null) return;

            var cityId = city.Settlement.Id;
            if (!_previous.TryGetValue(cityId, out var previous))
            {
                previous = new int[store.PersonCount];
                for (var i = 0; i < previous.Length; i++) previous[i] = store.State[i];
                _previous[cityId] = previous;
                Flush();
                return;
            }

            var time = Time(clock.DayFraction);
            for (var person = 0; person < store.PersonCount; person++)
            {
                var state = store.State[person];
                if (state == previous[person]) continue;
                Emit(city, clock.Tick, day, time, person, previous[person], state, store);
                previous[person] = state;
            }

            Flush();
        }

        private void Emit(CityRuntime city, int tick, int day, string time, int person, int before, int after,
            PopulationStore store)
        {
            var house = LabHouseId(store.HomeHouseId[person], city.Settlement.Id);
            var x = store.X[person];
            var z = store.Z[person];
            var personId = store.PersonId[person];
            var cityId = city.Settlement.Id;

            if (after == (int)PersonState.Turned)
            {
                AddEvent(tick, day, time, cityId, personId, house, "turn", CauseFor(before), x, z);
                // The turn materialises a zombie: DeathTurnService.SpawnZombieFromPrefab is what live calls
                // at the same moment. Two records, one for the population transition and one for the body.
                AddEvent(tick, day, time, cityId, personId, house, "spawn", "turn", x, z);
                return;
            }

            if (after == (int)PersonState.Collapsed)
            {
                AddEvent(tick, day, time, cityId, personId, house, "collapse", "infection", x, z);
                return;
            }

            if (after == (int)PersonState.Dead)
            {
                AddEvent(tick, day, time, cityId, personId, house, "death",
                    before == (int)PersonState.Turned ? "turn-death" : "unknown", x, z);
                return;
            }

            if (after == (int)PersonState.Sheltering)
            {
                AddEvent(tick, day, time, cityId, personId, house, "shelter", "barricade", x, z);
                return;
            }

            if (before == (int)PersonState.Sheltering)
            {
                AddEvent(tick, day, time, cityId, personId, house, "shelter", "leave", x, z);
            }
        }

        /// <summary>Maps the model's per-city house index to the same lab id the IHouseRecord adapter exposes.</summary>
        private int LabHouseId(int cityHouseIndex, string cityId)
        {
            if (_labHouseIds.TryGetValue(cityId, out var ids) && cityHouseIndex >= 0 &&
                cityHouseIndex < ids.Length) return ids[cityHouseIndex];
            return cityHouseIndex + 1;
        }

        private static string CauseFor(int before)        {
            if (before == (int)PersonState.Infected) return "incubation";
            if (before == (int)PersonState.Sheltering) return "overrun";
            return "rise";
        }

        private void AddEvent(int tick, int day, string time, string city, int personId, int houseId, string kind,
            string cause, float x, float z)
        {
            _tick.Add(new SimEvent
            {
                Tick = tick, Day = day, Time = time, City = city, PersonId = personId, HouseId = houseId,
                Kind = kind, Cause = cause, X = x, Z = z
            });
        }

        private void Flush()
        {
            if (_writer == null)
            {
                _tick.Clear();
                return;
            }

            for (var i = 0; i < _tick.Count; i++) _writer.WriteLine(_tick[i].ToLine());
            _tick.Clear();
        }

        /// <summary>Deterministic clock label for a day fraction, e.g. 0.5 -> "12:00".</summary>
        public static string Time(float dayFraction)
        {
            var minutes = (int)Math.Round(dayFraction * 1440f, MidpointRounding.AwayFromZero);
            if (minutes < 0) minutes = 0;
            if (minutes > 1439) minutes = 1439;
            var hour = minutes / 60;
            var minute = minutes % 60;
            return hour.ToString("00", CultureInfo.InvariantCulture) + ":" +
                   minute.ToString("00", CultureInfo.InvariantCulture);
        }

        public void Dispose()        {
            if (_writer == null) return;
            _writer.Dispose();
            _writer = null;
        }
    }
}
