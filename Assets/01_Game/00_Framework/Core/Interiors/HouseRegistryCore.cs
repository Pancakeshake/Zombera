// Composition root for the pure house core: instances + spatial index + occupancy tracker + door state, behind the
// API the static Unity facade and the GrandPlan civilians will call. Query paths allocate nothing after warm-up.

using System;
using UnityEngine;

namespace Zombera.Interiors
{
    public sealed partial class HouseRegistryCore
    {
        private readonly HouseSpatialIndex _index;
        private readonly HouseOccupancyTracker _occupancy;
        private readonly HouseDoorStateStore _doors;
        private readonly HouseOwnershipStore _ownership;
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
        public event Action<int, int, bool> DoorChanged;
        public event Action<int, HouseOwner> OwnerChanged;

        public int HouseCount => _index.Count;

        /// <summary>Registers a house, assigning <see cref="HouseInstance.Id"/> when it is 0. Returns the id.</summary>
        public int Register(HouseInstance h)
        {
            if (h == null) return 0;
            if (h.Id == 0) h.Id = _nextId++;
            else if (h.Id >= _nextId) _nextId = h.Id + 1;

            if (_index.TryGet(h.Id, out _)) Unregister(h.Id);
            _index.Add(h);
            _ownership.OnHouseRegistered(h.Id, HouseOwnershipStore.BuildStableKey(h));
            return h.Id;
        }

        /// <summary>Exits everyone inside, drops the door state and removes the house from the index.</summary>
        public bool Unregister(int houseId)
        {
            if (!_index.TryGet(houseId, out _)) return false;
            _occupancy.OnHouseRemoved(houseId);
            _doors.Clear(houseId);
            _ownership.OnHouseUnregistered(houseId);
            _index.Remove(houseId);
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
