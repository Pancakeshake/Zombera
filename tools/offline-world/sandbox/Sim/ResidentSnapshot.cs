// ResidentSnapshot.cs — residents-final.ndjson, written once after the last tick when --resident-snapshot
// is passed: one line per registered house, in HouseLab.Houses order (city order, then record order).
//
//   {"city":"<id>","houseId":<lab id>,"stableKey":"<key>","residents":N,"living":N,"alive":N,
//    "infected":N,"collapsed":N,"sheltering":N,"fled":N,"turned":N,"dead":N}
//
// RESIDENTS are the people whose PopulationStore.HomeHouseId equals the house's CityHouseIndex in that
// city, counted by PersonState at the end of the run. Houses with 0 residents are still written, so a
// reader can tell "empty" from "missing".
//
// LIVING = residents - turned - dead. This is Inventory's rule: a fled or collapsed resident still counts
// as living (they are not gone), and only a turn or a death takes someone out of the living.
//
// The file is written ONLY when the flag is set. A run without it gets no extra file, and events.ndjson,
// metrics.ndjson and summary.json keep their shape either way. The writer mirrors EventTrace: a
// StringBuilder line builder, InvariantCulture numbers, UTF-8 without BOM and "\n" line endings.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Zombera.World.Population;

namespace Zombera.Sandbox.Sim
{
    internal static class ResidentSnapshot
    {
        public const string FileName = "residents-final.ndjson";

        /// <summary>One histogram slot per <see cref="PersonState" /> value, so the states sum to residents.</summary>
        private const int StateCount = PopulationStates.Count;

        /// <summary>Writes one line per registered house; a no-op when the run did not build a house lab.</summary>
        public static void Write(string runDirectory, IReadOnlyList<CityRuntime> cities, HouseLab houses)
        {
            if (houses == null) return;

            var tallies = Tally(cities, houses);
            var path = Path.Combine(runDirectory, FileName);
            using var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
            for (var i = 0; i < houses.Houses.Count; i++) writer.WriteLine(Line(houses.Houses[i], tallies));
        }

        /// <summary>City id -> per-house state histogram (7 ints per CityHouseIndex), built in one pass.</summary>
        private static Dictionary<string, int[]> Tally(IReadOnlyList<CityRuntime> cities, HouseLab houses)
        {
            var tallies = new Dictionary<string, int[]>(cities.Count, StringComparer.Ordinal);
            for (var c = 0; c < cities.Count; c++)
            {
                var city = cities[c];
                var houseCount = houses.CityHouses(city.Settlement.Id).Count;
                var counts = new int[houseCount * StateCount];
                var store = city.Store;
                for (var person = 0; person < store.PersonCount; person++)
                {
                    var home = store.HomeHouseId[person];
                    if (home < 0 || home >= houseCount) continue;
                    var state = store.State[person];
                    if (state < 0 || state >= StateCount) continue;
                    counts[home * StateCount + state]++;
                }

                tallies[city.Settlement.Id] = counts;
            }

            return tallies;
        }

        private static string Line(LabHouse house, Dictionary<string, int[]> tallies)
        {
            var counts = tallies[house.CityId];
            var first = house.CityHouseIndex * StateCount;
            var residents = 0;
            for (var state = 0; state < StateCount; state++) residents += counts[first + state];

            var living = residents - At(counts, first, PersonState.Turned) - At(counts, first, PersonState.Dead);
            var builder = new StringBuilder(256);
            builder.Append("{\"city\":\"").Append(house.CityId).Append('"');
            builder.Append(",\"houseId\":").Append(Number(house.Id));
            builder.Append(",\"stableKey\":\"").Append(house.StableKey).Append('"');
            builder.Append(",\"residents\":").Append(Number(residents));
            builder.Append(",\"living\":").Append(Number(living));
            builder.Append(",\"alive\":").Append(Number(At(counts, first, PersonState.Alive)));
            builder.Append(",\"infected\":").Append(Number(At(counts, first, PersonState.Infected)));
            builder.Append(",\"collapsed\":").Append(Number(At(counts, first, PersonState.Collapsed)));
            builder.Append(",\"sheltering\":").Append(Number(At(counts, first, PersonState.Sheltering)));
            builder.Append(",\"fled\":").Append(Number(At(counts, first, PersonState.Fled)));
            builder.Append(",\"turned\":").Append(Number(At(counts, first, PersonState.Turned)));
            builder.Append(",\"dead\":").Append(Number(At(counts, first, PersonState.Dead)));
            builder.Append('}');
            return builder.ToString();
        }

        private static int At(int[] counts, int first, PersonState state) => counts[first + (int)state];

        private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    }
}
