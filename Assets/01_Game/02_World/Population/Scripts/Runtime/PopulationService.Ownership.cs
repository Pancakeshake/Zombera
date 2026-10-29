// PopulationService.Ownership.cs
// Scope: the player/faction ownership half of the population host. Seed-time ownership marks a house before the
// city is generated (PopulationGenerator then seeds no NPC family there); late changes arrive as house-layer
// events, are queued, and are applied at the top of the zone-driver step. No polling and no per-frame scan.
//
// The destruction of the family is entirely model-side (PopulationStore.OnHouseOwnershipChanged); this file only
// maps a house id to its city and rebuilds the outbreak index afterwards.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Population
{
    public sealed partial class PopulationService
    {
        private sealed class HouseLocation
        {
            public CityRuntime City;
            public int HouseIndex;
        }

        private sealed class OwnershipRequest
        {
            public CityRuntime City;
            public int HouseIndex;
            public bool OwnedByPlayer;
        }

        private readonly Dictionary<string, HouseLocation> _houseLocations = new(StringComparer.Ordinal);
        private readonly List<OwnershipRequest> _pendingOwnership = new();
        private IPopulationOwnershipSource _ownership;

        /// <summary>
        ///     Marks houses owned at seed time and subscribes to late changes. Called once per bootstrap, after the
        ///     house source has loaded and before the cities are grouped and generated.
        /// </summary>
        private void AttachOwnership(List<HouseRecord> houses)
        {
            DetachOwnership();
            _houseLocations.Clear();
            _ownership = PopulationOwnershipSources.Current;
            if (_ownership == null) return;
            _ownership.OwnershipChanged += OnOwnershipChanged;
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                house.OwnedByPlayer = _ownership.IsOwned(house.Id);
                houses[i] = house;
            }
        }

        private void DetachOwnership()
        {
            if (_ownership != null) _ownership.OwnershipChanged -= OnOwnershipChanged;
            _ownership = null;
        }

        /// <summary>House indices the generated stores were built with; saved so a reload keeps person indices.</summary>
        private static int[] CaptureOwned(IReadOnlyList<HouseRecord> houses)
        {
            var owned = new List<int>();
            for (var i = 0; i < houses.Count; i++)
                if (houses[i].OwnedByPlayer) owned.Add(i);
            return owned.ToArray();
        }

        /// <summary>Indexes a city's house list by population-layer id so a late event can find it.</summary>
        private void RegisterCityHouses(CityRuntime city)
        {
            for (var i = 0; i < city.Houses.Count; i++)
                _houseLocations[city.Houses[i].Id] = new HouseLocation { City = city, HouseIndex = i };
        }

        private void OnOwnershipChanged(string houseRecordId, bool ownedByPlayer)
        {
            OnHouseOwnershipChanged(houseRecordId, ownedByPlayer);
        }

        /// <summary>Queues one late ownership change; the last state for a house wins.</summary>
        public void OnHouseOwnershipChanged(string houseId, bool ownedByPlayer)
        {
            if (string.IsNullOrEmpty(houseId)) return;
            if (!_houseLocations.TryGetValue(houseId, out var location)) return;
            for (var i = _pendingOwnership.Count - 1; i >= 0; i--)
            {
                var pending = _pendingOwnership[i];
                if (pending.City != location.City || pending.HouseIndex != location.HouseIndex) continue;
                _pendingOwnership.RemoveAt(i);
            }

            _pendingOwnership.Add(new OwnershipRequest
            {
                City = location.City,
                HouseIndex = location.HouseIndex,
                OwnedByPlayer = ownedByPlayer
            });
        }

        /// <summary>Top of the zone-driver step: applies queued changes, never a scan of houses.</summary>
        private void ApplyPendingOwnership()
        {
            if (_pendingOwnership.Count == 0) return;
            for (var i = 0; i < _cities.Count; i++)
                if (_cities[i].Outbreak.TickInProgress) return;

            var applied = 0;
            var evicted = 0;
            for (var i = 0; i < _pendingOwnership.Count; i++)
            {
                var request = _pendingOwnership[i];
                var change = request.City.Store.OnHouseOwnershipChanged(request.City.Houses, request.HouseIndex,
                    request.OwnedByPlayer);
                if (!change.Applied) continue;
                request.City.Outbreak.Index.Rebuild(request.City.Store);
                // The eviction moved HomeHouseId / HouseholdHouseId, so the house -> residents ranges are stale.
                request.City.HouseIndex?.Rebuild();
                applied++;
                evicted += change.MembersEvicted;
            }

            _pendingOwnership.Clear();
            if (applied > 0)
            {
                OnOutbreakCountsChanged();
                Debug.Log("[Population] ownership applied to " + applied + " house(s); " + evicted +
                          " member(s) left without any record being deleted.");
            }
        }

        /// <summary>
        ///     Rebuilds one city for a saved delta. The delta carries the ownership mask the store was generated
        ///     with, so person indices still line up even when the house became owned after that generation.
        /// </summary>
        private bool RebuildCityFromDelta(CityRuntime city, string deltaJson)
        {
            if (string.IsNullOrEmpty(deltaJson)) return false;
            var owned = PopulationDeltaCodec.ReadGenerationOwned(deltaJson);
            SetOwnedFlags(city.Houses, owned);
            var store = PopulationGenerator.Generate(_seed, city.Settlement, city.Houses, city.Field, _bedrooms,
                city.Ordinal).Store;
            var baseline = PopulationGenerator.Generate(_seed, city.Settlement, city.Houses, city.Field, _bedrooms,
                city.Ordinal).Store;
            PopulationDeltaCodec.Load(deltaJson, store);
            store.BuildPeopleByCell(city.Field.CellCount);
            city.Store = store;
            city.Baseline = baseline;
            city.GenerationOwned = owned;
            city.Zones = new MaterializationZones(store, city.Field);
            city.HouseIndex = new HouseResidentIndex(store, city.Houses, _seed);
            city.Outbreak = new OutbreakStep(store, city.Field, CitySeed(city.Id));
            city.Outbreak.RebuildPendingFromStore();
            ApplyLiveOwnership(city);
            return true;
        }

        /// <summary>Flags exactly the saved generation mask: all clear first, then the listed indices.</summary>
        private static void SetOwnedFlags(List<HouseRecord> houses, int[] owned)
        {
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                house.OwnedByPlayer = false;
                houses[i] = house;
            }

            for (var i = 0; i < owned.Length; i++)
            {
                var index = owned[i];
                if (index < 0 || index >= houses.Count) continue;
                var house = houses[index];
                house.OwnedByPlayer = true;
                houses[index] = house;
            }
        }

        /// <summary>Re-applies the live ownership that postdates the save, so nothing owned holds a family.</summary>
        private void ApplyLiveOwnership(CityRuntime city)
        {
            var moved = false;
            for (var i = 0; i < city.Houses.Count; i++)
            {
                var live = _ownership != null && _ownership.IsOwned(city.Houses[i].Id);
                if (city.Houses[i].OwnedByPlayer == live) continue;
                var change = city.Store.OnHouseOwnershipChanged(city.Houses, i, live);
                moved = true;
                if (change.MembersEvicted > 0) city.Outbreak.Index.Rebuild(city.Store);
            }

            if (moved) city.HouseIndex?.Rebuild();
        }

        private void ClearOwnership()
        {
            _pendingOwnership.Clear();
            _houseLocations.Clear();
            DetachOwnership();
        }
    }
}
