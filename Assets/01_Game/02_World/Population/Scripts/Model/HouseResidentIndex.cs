// HouseResidentIndex.cs
// Scope: the arrays behind the "residents of a house" read API (approved D4 use). One build per city turns the
// store's HomeHouseId column into contiguous per-house person ranges and seeds one wealth value per household,
// so CopyResidents and the wealth reads never allocate or scan the city. Unity-free: popsim2d and the EditMode
// tests link this file, and the PopulationService partial only forwards a global house id to the right city.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     House -> resident persons (global PersonIds) and household -> wealth tier, for one city. Arrays only:
    ///     <see cref="Rebuild" /> is called at bootstrap and after an ownership eviction or a delta restore, never
    ///     per query. A house with no resident (a workplace, an owned home) answers 0 / false.
    /// </summary>
    public sealed class HouseResidentIndex
    {
        private readonly PopulationStore _store;
        private readonly IReadOnlyList<HouseRecord> _houses;
        private readonly int _worldSeed;
        private readonly Dictionary<string, int> _indexByStableKey = new(StringComparer.Ordinal);

        private int[] _personStart = Array.Empty<int>();
        private int[] _residents = Array.Empty<int>();
        private int[] _householdStart = Array.Empty<int>();
        private int[] _households = Array.Empty<int>();
        private int[] _householdSeed = Array.Empty<int>();
        private readonly int[] _wealthCounts = new int[4];

        public HouseResidentIndex(PopulationStore store, IReadOnlyList<HouseRecord> houses, int worldSeed)
        {
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _houses = houses ?? Array.Empty<HouseRecord>();
            _worldSeed = worldSeed;
            BuildStableKeyIndex();
            Rebuild();
        }

        /// <summary>Number of houses in the city list this index was built from.</summary>
        public int HouseCount => _houses.Count;

        /// <summary>Total residents the index holds (persons with a valid home house).</summary>
        public int ResidentCount => _residents.Length;

        /// <summary>
        ///     Copies the global PersonIds of the house's residents into <paramref name="buffer" />, in ascending
        ///     person order. Returns the TOTAL resident count even when the buffer is too short (only what fits is
        ///     written). An unknown house returns 0. Allocates nothing.
        /// </summary>
        public int CopyResidents(int houseIndex, int[] buffer)
        {
            if (houseIndex < 0 || houseIndex >= _houses.Count) return 0;
            var start = _personStart[houseIndex];
            var total = _personStart[houseIndex + 1] - start;
            if (buffer == null || buffer.Length == 0) return total;

            var write = total < buffer.Length ? total : buffer.Length;
            for (var i = 0; i < write; i++) buffer[i] = _store.PersonId[_residents[start + i]];
            return total;
        }

        /// <summary>The same copy keyed by the house's <see cref="HouseRecord.StableKey" />; 0 when no key matches.</summary>
        public int CopyResidentsByStableKey(string stableKey, int[] buffer)
        {
            if (string.IsNullOrEmpty(stableKey) || !_indexByStableKey.TryGetValue(stableKey, out var houseIndex))
                return 0;
            return CopyResidents(houseIndex, buffer);
        }

        /// <summary>
        ///     Wealth tier of the house's household, or the most common tier (lowest tier wins a tie) when more than
        ///     one household lives there. False when the house holds no household.
        /// </summary>
        public bool TryGetWealth(int houseIndex, out HouseholdWealth wealth)
        {
            wealth = HouseholdWealth.Poor;
            if (houseIndex < 0 || houseIndex >= _houses.Count) return false;
            var start = _householdStart[houseIndex];
            var end = _householdStart[houseIndex + 1];
            if (start == end) return false;

            _wealthCounts[0] = 0;
            _wealthCounts[1] = 0;
            _wealthCounts[2] = 0;
            _wealthCounts[3] = 0;
            for (var i = start; i < end; i++)
            {
                var tier = ResolveTier(houseIndex, _householdSeed[_households[i]]);
                _wealthCounts[(int)tier]++;
            }

            var best = 0;
            for (var tier = 1; tier < _wealthCounts.Length; tier++)
                if (_wealthCounts[tier] > _wealthCounts[best]) best = tier;
            wealth = (HouseholdWealth)best;
            return true;
        }

        /// <summary>
        ///     Wealth tier of one person's household. A person with no home (or an invalid household row) is
        ///     <see cref="HouseholdWealth.Poor" />, as the read model promises. Allocates nothing.
        /// </summary>
        public HouseholdWealth WealthOf(int personIndex)
        {
            if (personIndex < 0 || personIndex >= _store.PersonCount) return HouseholdWealth.Poor;
            var home = _store.HomeHouseId[personIndex];
            if (home < 0 || home >= _houses.Count) return HouseholdWealth.Poor;
            var household = _store.HouseholdId[personIndex];
            var seed = household >= 0 && household < _householdSeed.Length ? _householdSeed[household] : 0;
            return ResolveTier(home, seed);
        }

        /// <summary>Index of the house with this stable key, or false. A duplicate key keeps the lowest index.</summary>
        public bool TryGetHouseIndex(string stableKey, out int houseIndex)
        {
            houseIndex = -1;
            if (string.IsNullOrEmpty(stableKey)) return false;
            return _indexByStableKey.TryGetValue(stableKey, out houseIndex);
        }

        /// <summary>Stable key of a house, or null when the index is out of range.</summary>
        public string StableKeyOf(int houseIndex)
        {
            return houseIndex >= 0 && houseIndex < _houses.Count ? HouseStableKeys.Of(_houses[houseIndex]) : null;
        }

        /// <summary>Rebuilds every array from the store. Called after an eviction or a delta restore, never per query.</summary>
        public void Rebuild()
        {
            BuildPersonRanges();
            BuildHouseholdRanges();
        }

        private HouseholdWealth ResolveTier(int houseIndex, int householdSeed)
        {
            return HouseholdWealthPolicy.Resolve(_houses[houseIndex], householdSeed);
        }

        private void BuildPersonRanges()
        {
            var houseCount = _houses.Count;
            _personStart = new int[houseCount + 1];
            var personCount = _store.PersonCount;
            for (var person = 0; person < personCount; person++)
            {
                var home = _store.HomeHouseId[person];
                if (home >= 0 && home < houseCount) _personStart[home + 1]++;
            }

            for (var house = 0; house < houseCount; house++) _personStart[house + 1] += _personStart[house];
            _residents = new int[_personStart[houseCount]];
            if (_residents.Length == 0) return;

            var fill = new int[houseCount];
            for (var person = 0; person < personCount; person++)
            {
                var home = _store.HomeHouseId[person];
                if (home < 0 || home >= houseCount) continue;
                _residents[_personStart[home] + fill[home]++] = person;
            }
        }

        private void BuildHouseholdRanges()
        {
            var houseCount = _houses.Count;
            _householdStart = new int[houseCount + 1];
            var householdCount = _store.HouseholdCount;
            for (var household = 0; household < householdCount; household++)
            {
                var home = _store.HouseholdHouseId[household];
                if (home >= 0 && home < houseCount) _householdStart[home + 1]++;
            }

            for (var house = 0; house < houseCount; house++) _householdStart[house + 1] += _householdStart[house];
            _households = new int[_householdStart[houseCount]];
            _householdSeed = new int[householdCount];
            if (_households.Length == 0) return;

            var fill = new int[houseCount];
            var ordinal = new int[houseCount];
            for (var household = 0; household < householdCount; household++)
            {
                var home = _store.HouseholdHouseId[household];
                if (home < 0 || home >= houseCount) continue;
                _households[_householdStart[home] + fill[home]++] = household;
                _householdSeed[household] = HouseholdWealthPolicy.HouseholdSeed(_worldSeed, _houses[home], ordinal[home]);
                ordinal[home]++;
            }
        }

        private void BuildStableKeyIndex()
        {
            _indexByStableKey.Clear();
            for (var house = 0; house < _houses.Count; house++)
            {
                var key = HouseStableKeys.Of(_houses[house]);
                if (string.IsNullOrEmpty(key) || _indexByStableKey.ContainsKey(key)) continue;
                _indexByStableKey[key] = house;
            }
        }
    }
}
