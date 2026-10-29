// PopulationService.HouseReadApi.cs
// Scope: the house-centred read API (approved D4 use): which PersonIds live in a house, that house's derived
// wealth tier, and the live-id <-> stable-key mapping. The heavy lifting is the model's HouseResidentIndex,
// built once at bootstrap; this partial only resolves a global house id/stable key to the right city and
// forwards. Nothing here allocates per call and no record is mutated.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    public sealed partial class PopulationService
    {
        private readonly Dictionary<string, string> _houseIdByStableKey = new(StringComparer.Ordinal);

        /// <summary>
        ///     Copies the global PersonIds living in <paramref name="houseId" /> (the live id, e.g. <c>house-13</c>)
        ///     into <paramref name="buffer" />. Returns the TOTAL resident count even when the buffer is short;
        ///     writes only what fits. Unknown/blank house, or no buffer, returns 0 / the total.
        /// </summary>
        public int CopyResidents(string houseId, int[] buffer)
        {
            return TryResolveHouse(houseId, out var location)
                ? location.City.HouseIndex.CopyResidents(location.HouseIndex, buffer)
                : 0;
        }

        /// <summary>Same as <see cref="CopyResidents" />, keyed by the house's stable key instead of its live id.</summary>
        public int CopyResidentsByStableKey(string stableKey, int[] buffer)
        {
            return TryResolveHouseByStableKey(stableKey, out var location)
                ? location.City.HouseIndex.CopyResidents(location.HouseIndex, buffer)
                : 0;
        }

        /// <summary>
        ///     Wealth tier of the household(s) living in <paramref name="houseId" />: the single household's tier,
        ///     or the most common tier when several live there. False for an unknown house or one with no
        ///     household (a workplace, an owned home).
        /// </summary>
        public bool TryGetHouseWealth(string houseId, out HouseholdWealth wealth)
        {
            wealth = HouseholdWealth.Poor;
            return TryResolveHouse(houseId, out var location)
                   && location.City.HouseIndex.TryGetWealth(location.HouseIndex, out wealth);
        }

        /// <summary>Same as <see cref="TryGetHouseWealth" />, keyed by the house's stable key.</summary>
        public bool TryGetHouseWealthByStableKey(string stableKey, out HouseholdWealth wealth)
        {
            wealth = HouseholdWealth.Poor;
            return TryResolveHouseByStableKey(stableKey, out var location)
                   && location.City.HouseIndex.TryGetWealth(location.HouseIndex, out wealth);
        }

        /// <summary>Stable key of the house with live id <paramref name="houseId" />; false when it is unknown.</summary>
        public bool TryGetStableKey(string houseId, out string stableKey)
        {
            stableKey = null;
            if (!TryResolveHouse(houseId, out var location)) return false;
            stableKey = location.City.HouseIndex.StableKeyOf(location.HouseIndex);
            return !string.IsNullOrEmpty(stableKey);
        }

        /// <summary>Live id of the house with <paramref name="stableKey" />; false when no bootstrapped house has it.</summary>
        public bool TryGetHouseId(string stableKey, out string houseId)
        {
            houseId = null;
            if (string.IsNullOrEmpty(stableKey)) return false;
            return _houseIdByStableKey.TryGetValue(stableKey, out houseId);
        }

        private bool TryResolveHouse(string houseId, out HouseLocation location)
        {
            location = null;
            if (string.IsNullOrEmpty(houseId)) return false;
            return _houseLocations.TryGetValue(houseId, out location) && location != null && location.City.HouseIndex != null;
        }

        private bool TryResolveHouseByStableKey(string stableKey, out HouseLocation location)
        {
            location = null;
            if (!TryGetHouseId(stableKey, out var houseId)) return false;
            return TryResolveHouse(houseId, out location);
        }

        /// <summary>
        ///     Builds one city's resident/wealth index and indexes its stable keys for the world lookup. Called for
        ///     each city at bootstrap, after <c>RegisterCityHouses</c>; a duplicate key keeps the first city's id.
        /// </summary>
        private void RegisterHouseReadIndex(CityRuntime city)
        {
            city.HouseIndex = new HouseResidentIndex(city.Store, city.Houses, _seed);
            for (var i = 0; i < city.Houses.Count; i++)
            {
                var key = HouseStableKeys.Of(city.Houses[i]);
                if (string.IsNullOrEmpty(key) || _houseIdByStableKey.ContainsKey(key)) continue;
                _houseIdByStableKey[key] = city.Houses[i].Id;
            }
        }

        /// <summary>Drops the stable-key lookup with the city ordinals, before a new bootstrap re-registers it.</summary>
        private void ClearHouseReadIndex()
        {
            _houseIdByStableKey.Clear();
        }
    }
}
