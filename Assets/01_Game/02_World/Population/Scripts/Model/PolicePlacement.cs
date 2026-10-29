// PolicePlacement.cs
// Scope: derives a city's police stations and officers from the world seed and the generated store. It runs
// AFTER every other generation step, consumes its OWN RNG stream (the generator's stream is never touched), and
// changes exactly two columns: Occupation and the tagged officers' WorkHouse. No Unity types, no save fields -
// a restored city regenerates the same force from the seed.
//
// GUESS: the officer formula (MinOfficersPerStation per station, plus one per ResidentsPerOfficer) is a
// deliberate first cut, not a measured value; the constants live in PolicePlacementOptions so it stays tunable.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>Pure, deterministic police-station and officer placement for one city.</summary>
    public static class PolicePlacement
    {
        private const string HospitalArchetypeFragment = "Hospital";

        /// <summary>
        ///     Places one city's police force. <paramref name="residents" /> is the city's resident record count
        ///     (not the store's persons). <paramref name="buffer" /> is reused for the eligible list and the
        ///     partial Fisher-Yates selection; pass null to let the call allocate one.
        /// </summary>
        public static PoliceCityReport Place(int seed, in SettlementRecord settlement,
            IReadOnlyList<HouseRecord> houses, PopulationStore store, int residents,
            PolicePlacementOptions options, int[] buffer)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            var report = new PoliceCityReport
            {
                CityId = settlement.Id,
                CityName = settlement.Name,
                CityOrdinal = store.CityOrdinal,
                Residents = residents
            };
            if (options != null && !options.Enabled) return report;

            var stationCount = StationCount(CountCandidates(houses, settlement), residents);
            if (stationCount <= 0) return report;
            var stations = new List<int>(stationCount);
            SelectStationHouses(houses, settlement, stationCount, stations);
            if (stations.Count == 0) return report;
            report.StationHouseIndices.AddRange(stations);

            var scratch = buffer != null && buffer.Length >= store.PersonCount
                ? buffer
                : new int[store.PersonCount];
            var eligible = CollectEligible(store, houses, scratch);
            var officers = OfficerCount(residents, stations.Count, eligible);
            PickOfficers(store, stations, scratch, eligible, officers, seed, settlement.Id);
            report.Officers = officers;
            return report;
        }

        /// <summary>
        ///     <c>min(candidates, 1 + floor(residents / ResidentsPerExtraStation))</c>: every city gets a station
        ///     when it has a candidate, and one more per 1500 residents.
        /// </summary>
        public static int StationCount(int candidateCount, int residents)
        {
            if (candidateCount <= 0) return 0;
            var wanted = 1 + Math.Max(0, residents) / PolicePlacementOptions.ResidentsPerExtraStation;
            return Math.Min(candidateCount, wanted);
        }

        /// <summary>
        ///     <c>min(eligible, max(MinOfficersPerStation * stations, floor(residents / ResidentsPerOfficer)))</c>.
        ///     The eligible cap is applied last, so a tiny city can never mark more officers than it has.
        /// </summary>
        public static int OfficerCount(int residents, int stationCount, int eligible)
        {
            if (stationCount <= 0 || eligible <= 0) return 0;
            var minimum = PolicePlacementOptions.MinOfficersPerStation * stationCount;
            var fromResidents = Math.Max(0, residents) / PolicePlacementOptions.ResidentsPerOfficer;
            return Math.Min(Math.Max(minimum, fromResidents), eligible);
        }

        /// <summary>
        ///     Candidate rule: a house of this settlement, in {Commercial, CityCore, Industrial}, whose archetype
        ///     does not contain "Hospital" (case-insensitive), and not owned by the player.
        /// </summary>
        public static bool IsCandidate(in HouseRecord house, in SettlementRecord settlement)
        {
            if (house.OwnedByPlayer) return false;
            if (!IsOfSettlement(house, settlement)) return false;
            if (house.Kind != HouseKind.Commercial && house.Kind != HouseKind.CityCore
                && house.Kind != HouseKind.Industrial) return false;
            return string.IsNullOrEmpty(house.Archetype)
                   || house.Archetype.IndexOf(HospitalArchetypeFragment, StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>
        ///     Fills <paramref name="stations" /> with up to <paramref name="stationCount" /> candidate house
        ///     indices. Station 1 is the best by (kind rank Commercial &lt; CityCore &lt; Industrial, then distance
        ///     to the settlement centre, then stable house key). Every later station is the farthest-point sample
        ///     over the remaining candidates - the one whose distance to its nearest chosen station is largest,
        ///     ties broken by stable house key - so extra stations spread across the city instead of clustering
        ///     on the centre. The live <see cref="HouseRecord.Id" /> is NEVER a tie-break: it is a
        ///     registration-order counter and would move stations between sessions.
        /// </summary>
        public static void SelectStationHouses(IReadOnlyList<HouseRecord> houses, in SettlementRecord settlement,
            int stationCount, List<int> stations)
        {
            if (stations == null) throw new ArgumentNullException(nameof(stations));
            stations.Clear();
            if (houses == null || stationCount <= 0) return;
            var wanted = Math.Min(stationCount, CountCandidates(houses, settlement));
            if (wanted <= 0) return;

            var first = -1;
            for (var i = 0; i < houses.Count; i++)
            {
                if (!IsCandidate(houses[i], settlement)) continue;
                if (first < 0 || CompareRankThenDistance(houses[i], houses[first], settlement) < 0) first = i;
            }

            stations.Add(first);
            while (stations.Count < wanted)
            {
                var next = -1;
                var farthest = -1f;
                for (var i = 0; i < houses.Count; i++)
                {
                    if (!IsCandidate(houses[i], settlement) || Contains(stations, i)) continue;
                    var distance = MinDistanceSquared(houses, i, stations);
                    if (next >= 0 && distance < farthest) continue;
                    if (next >= 0 && distance == farthest
                                   && HouseStableKeys.Compare(houses[i], houses[next]) >= 0) continue;
                    next = i;
                    farthest = distance;
                }

                if (next < 0) break;
                stations.Add(next);
            }
        }

        private static int CountCandidates(IReadOnlyList<HouseRecord> houses, in SettlementRecord settlement)
        {
            if (houses == null) return 0;
            var count = 0;
            for (var i = 0; i < houses.Count; i++)
                if (IsCandidate(houses[i], settlement)) count++;
            return count;
        }

        private static int CollectEligible(PopulationStore store, IReadOnlyList<HouseRecord> houses, int[] buffer)
        {
            var count = 0;
            for (var person = 0; person < store.PersonCount; person++)
            {
                if ((store.Flags[person] & (int)PersonFlags.Resident) == 0) continue;
                if (store.State[person] != (int)PersonState.Alive) continue;
                if ((store.Flags[person] & (int)PersonFlags.Barricaded) != 0) continue;
                var household = store.HouseholdId[person];
                if (household < 0 || household >= store.HouseholdCount || store.Barricaded[household]) continue;
                var home = store.HomeHouseId[person];
                if (home < 0 || home >= houses.Count || houses[home].OwnedByPlayer) continue;
                buffer[count++] = person;
            }

            return count;
        }

        /// <summary>
        ///     Partial Fisher-Yates over the eligible prefix: makes <paramref name="count" /> uniform picks without
        ///     shuffling the whole list. Officer k goes to station k % N (round-robin), and the station house
        ///     index is written straight into WorkHouse - SetWorkHouse would add the daytime-occupant flag, which
        ///     must stay identical to the pre-police generation.
        /// </summary>
        private static void PickOfficers(PopulationStore store, List<int> stations, int[] buffer, int eligible,
            int count, int seed, string settlementId)
        {
            if (count <= 0) return;
            var rng = new DeterministicRng(
                PopulationGenerator.MixSeed(seed, settlementId) ^ PolicePlacementOptions.PoliceSalt);
            for (var i = 0; i < count; i++)
            {
                var pick = i + rng.NextInt(eligible - i);
                var swap = buffer[i];
                buffer[i] = buffer[pick];
                buffer[pick] = swap;
                var person = buffer[i];
                store.Occupation[person] = (byte)PersonOccupation.Police;
                store.WorkHouse[person] = stations[i % stations.Count];
            }
        }

        private static int CompareRankThenDistance(in HouseRecord a, in HouseRecord b,
            in SettlementRecord settlement)
        {
            var rank = StationKindRank(a.Kind).CompareTo(StationKindRank(b.Kind));
            if (rank != 0) return rank;
            var distance = CenterDistanceSquared(a, settlement).CompareTo(CenterDistanceSquared(b, settlement));
            return distance != 0 ? distance : HouseStableKeys.Compare(a, b);
        }

        private static int StationKindRank(HouseKind kind)
        {
            switch (kind)
            {
                case HouseKind.Commercial: return 0;
                case HouseKind.CityCore: return 1;
                case HouseKind.Industrial: return 2;
                default: return 3;
            }
        }

        private static float CenterDistanceSquared(in HouseRecord house, in SettlementRecord settlement)
        {
            var dx = house.X - settlement.CenterX;
            var dz = house.Z - settlement.CenterZ;
            return dx * dx + dz * dz;
        }

        private static float MinDistanceSquared(IReadOnlyList<HouseRecord> houses, int houseIndex,
            List<int> stations)
        {
            var best = float.MaxValue;
            for (var s = 0; s < stations.Count; s++)
            {
                var dx = houses[houseIndex].X - houses[stations[s]].X;
                var dz = houses[houseIndex].Z - houses[stations[s]].Z;
                var distance = dx * dx + dz * dz;
                if (distance < best) best = distance;
            }

            return best;
        }

        private static bool Contains(List<int> values, int value)
        {
            for (var i = 0; i < values.Count; i++)
                if (values[i] == value) return true;
            return false;
        }

        private static bool IsOfSettlement(in HouseRecord house, in SettlementRecord settlement)
        {
            return string.IsNullOrEmpty(house.SettlementId)
                   || string.Equals(house.SettlementId, settlement.Id, StringComparison.Ordinal);
        }
    }
}
