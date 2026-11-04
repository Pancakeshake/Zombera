// Composition root for the pure house core: instances + spatial index + occupancy tracker + door state, behind the
// API the static Unity facade and the GrandPlan civilians will call. Query paths allocate nothing after warm-up.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public sealed partial class HouseRegistryCore
    {
        private readonly HouseSpatialIndex _index;
        private readonly HouseOccupancyTracker _occupancy;
        private readonly HouseDoorStateStore _doors;
        private readonly HouseOwnershipStore _ownership;
        private readonly Dictionary<string, int> _idByStableKey = new(512);
        private readonly Dictionary<string, int> _idByLegacyKey = new(512);
        private readonly Dictionary<int, string> _legacyKeyByHouseId = new(512);
        private HouseInstance[] _nearBuffer = new HouseInstance[0];
        private int _nextId = 1;

        public HouseRegistryCore()
        {
            _index = new HouseSpatialIndex();
            _occupancy = new HouseOccupancyTracker(_index);
            _doors = new HouseDoorStateStore();
            _ownership = new HouseOwnershipStore();
            _occupancy.Changed += OnOccupancyChanged;
            _doors.Changed += OnDoorChanged;
            _ownership.OwnerChanged += OnOwnerChanged;
        }

        public event Action<HouseOccupancyEvent> OccupantEntered;
        public event Action<HouseOccupancyEvent> OccupantExited;
        /// <summary>Raised after a house is live in the index; the id is stable across a re-register.</summary>
        public event Action<int> HouseRegistered;
        /// <summary>Raised after a house leaves the index; its stable-key id is kept for the next registration.</summary>
        public event Action<int> HouseUnregistered;
        public event Action<int, int, bool> DoorChanged;
        public event Action<int, HouseOwner> OwnerChanged;

        public int HouseCount => _index.Count;

        /// <summary>
        ///     Registers a house, assigning <see cref="HouseInstance.Id"/> when it is 0. Returns the id. A house that
        ///     re-registers with the same stable key gets the id it had before, even after being unregistered: a
        ///     proxy/interactive swap or a tile SetActive toggle must not orphan ownership, doors or occupancy.
        /// </summary>
        public int Register(HouseInstance h)
        {
            if (h == null) return 0;
            var stableKey = HouseOwnershipStore.BuildStableKey(h);
            var legacyKey = HouseOwnershipStore.BuildLegacyKey(
                h.Position.x, h.Position.y, h.Position.z, h.ArchetypeKey);
            if (h.Id == 0) h.Id = ResolveRegistrationId(stableKey);
            else if (h.Id >= _nextId) _nextId = h.Id + 1;

            if (_index.TryGet(h.Id, out _)) Unregister(h.Id);
            _index.Add(h);
            if (!string.IsNullOrEmpty(stableKey)) _idByStableKey[stableKey] = h.Id;
            if (!string.IsNullOrEmpty(legacyKey))
            {
                _idByLegacyKey[legacyKey] = h.Id;
                _legacyKeyByHouseId[h.Id] = legacyKey;
                _doors.Rebind(legacyKey, stableKey);
            }

            _ownership.OnHouseRegistered(h.Id, stableKey, legacyKey);
            _doors.OnHouseRegistered(h.Id, stableKey);
            HouseRegistered?.Invoke(h.Id);
            return h.Id;
        }

        /// <summary>Reuses the id previously bound to this stable key; a key never seen before gets the next id.</summary>
        private int ResolveRegistrationId(string stableKey)
        {
            if (!string.IsNullOrEmpty(stableKey)
                && _idByStableKey.TryGetValue(stableKey, out var previousId)
                && !_index.TryGet(previousId, out _))
                return previousId;

            return _nextId++;
        }

        /// <summary>Exits everyone inside and removes the house; door state stays by stable key and returns with it.</summary>
        public bool Unregister(int houseId)
        {
            if (!_index.TryGet(houseId, out _)) return false;
            _occupancy.OnHouseRemoved(houseId);
            _doors.OnHouseUnregistered(houseId);
            _ownership.OnHouseUnregistered(houseId);
            _index.Remove(houseId);
            HouseUnregistered?.Invoke(houseId);
            return true;
        }

        public bool TryGetHouseAt(Vector3 worldPos, out HouseHandle house)
        {
            if (_index.TryFindContaining(worldPos, 0f, out var instance, out _))
            {
                house = new HouseHandle(instance);
                return true;
            }

            house = default;
            return false;
        }

        /// <summary>Looks a live house up by its registration id (the door runtime needs its plan pose).</summary>
        public bool TryGetHouse(int houseId, out HouseHandle house)
        {
            if (_index.TryGet(houseId, out var instance))
            {
                house = new HouseHandle(instance);
                return true;
            }

            house = default;
            return false;
        }

        /// <summary>Fills <paramref name="results"/> with houses near the point; returns how many entries were written.</summary>
        public int FindHousesNear(Vector3 pos, float radius, HouseHandle[] results)
        {
            if (results == null || results.Length == 0) return 0;
            if (_nearBuffer.Length < results.Length) _nearBuffer = new HouseInstance[results.Length];

            var count = _index.QueryRadius(pos, radius, _nearBuffer);
            if (count > results.Length) count = results.Length;
            for (var i = 0; i < count; i++) results[i] = new HouseHandle(_nearBuffer[i]);
            return count;
        }

        public void RegisterOccupant(int occupantId, HouseOccupantKind kind) => _occupancy.Register(occupantId, kind);

        public void UnregisterOccupant(int occupantId) => _occupancy.Unregister(occupantId);

        public void UpdateOccupant(int occupantId, Vector3 worldPos) => _occupancy.UpdateOccupant(occupantId, worldPos);

        public bool TryGetOccupiedHouse(int occupantId, out HouseHandle house)
        {
            if (_occupancy.TryGetHouse(occupantId, out var houseId, out _) && _index.TryGet(houseId, out var instance))
            {
                house = new HouseHandle(instance);
                return true;
            }

            house = default;
            return false;
        }

        public int CountOccupants(int houseId, HouseOccupantKind kind) => _occupancy.CountOccupants(houseId, kind);

        /// <summary>Hosts call this on a proxy&lt;-&gt;real swap; <see cref="HouseHandle.IsInteractive"/> reflects it.</summary>
        public void SetInteractive(int houseId, bool interactive)
        {
            if (_index.TryGet(houseId, out var instance)) instance.IsInteractive = interactive;
        }

        public HouseOwner GetOwner(int houseId) => _ownership.GetOwner(houseId);

        public void SetOwner(int houseId, HouseOwner owner) => _ownership.SetOwner(houseId, owner);

        public bool IsOwned(int houseId) => _ownership.IsOwned(houseId);

        public bool TryGetPlayerHome(out int houseId) => _ownership.TryGetPlayerHome(out houseId);

        /// <summary>The stable save key of a live house, or an empty string when it is not registered.</summary>
        public string GetHouseSaveKey(int houseId) => _ownership.GetHouseSaveKey(houseId);

        public bool TryGetPlayerHomeKey(out string key) => _ownership.TryGetPlayerHomeKey(out key);

        /// <summary>The old positional key of a live house, or empty. Read-only save fallback.</summary>
        public string GetHouseLegacySaveKey(int houseId) =>
            _legacyKeyByHouseId.TryGetValue(houseId, out var key) ? key : string.Empty;

        /// <summary>True while a registered house's old positional key is exactly <paramref name="legacyKey"/>.</summary>
        public bool IsLegacyKeyLive(string legacyKey) =>
            !string.IsNullOrEmpty(legacyKey)
            && _idByLegacyKey.TryGetValue(legacyKey, out var houseId)
            && _index.TryGet(houseId, out _);

        /// <summary>
        /// One-shot migration: rebinds the pending home and its door records from <paramref name="oldKey"/> to
        /// <paramref name="newKey"/>. A no-op unless the home is still pending on the old key.
        /// </summary>
        public bool MigratePlayerHome(string oldKey, string newKey)
        {
            var migrated = _ownership.MigratePlayerHome(oldKey, newKey);
            if (migrated) _doors.Rebind(oldKey, newKey);
            return migrated;
        }

        /// <summary>Drops one saved door/barricade record whose index no longer exists on the matched house.</summary>
        public void DropDoorRecord(string houseKey, int doorIndex) => _doors.Drop(houseKey, doorIndex);

        public void SetPendingPlayerHome(string key) => _ownership.SetPendingPlayerHome(key);

        private void OnOccupancyChanged(HouseOccupancyEvent e)
        {
            if (e.Entered) OccupantEntered?.Invoke(e);
            else OccupantExited?.Invoke(e);
        }

        private void OnDoorChanged(int houseId, int doorIndex, bool open) => DoorChanged?.Invoke(houseId, doorIndex, open);

        private void OnOwnerChanged(int houseId, HouseOwner owner) => OwnerChanged?.Invoke(houseId, owner);
    }
}
