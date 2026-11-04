// Static Unity facade over HouseRegistryCore for gameplay code (design §2): house queries, explicit occupant
// registration, door state, and the identity register/unregister pair. No MonoBehaviour host yet (P2); the owning
// scene lives in Zombera.Core so Gameplay, AI and World can all reach it.
// TickOccupants reuses its buffers, so the steady-state tick allocates nothing.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    /// <summary>One process-wide house registry plus the live occupant transforms the tick walks.</summary>
    public static class HouseRegistry
    {
        private static HouseRegistryCore _core;
        private static readonly Dictionary<int, Transform> _occupants = new(64);
        private static readonly List<int> _deadOccupants = new(16);

        static HouseRegistry() => ResetCore();

        /// <summary>Raised after a house is live; a re-register with the same stable key reuses its previous id.</summary>
        public static event Action<int> HouseRegistered;

        /// <summary>Raised after a house leaves the registry but before any later re-registration.</summary>
        public static event Action<int> HouseUnregistered;

        /// <summary>Raised after an occupant is found inside a house by a tick.</summary>
        public static event Action<HouseOccupancyEvent> OccupantEntered;

        /// <summary>Raised after an occupant leaves a house, is unregistered, or its house is removed.</summary>
        public static event Action<HouseOccupancyEvent> OccupantExited;

        /// <summary>Raised for every house whose owner changes, including a cleared previous home.</summary>
        public static event Action<int, HouseOwner> OwnerChanged;

        /// <summary>Raised after a door's stored open state changes; carries the live house id and plan index.</summary>
        public static event Action<int, int, bool> DoorChanged;

        public static int HouseCount => _core.HouseCount;

        /// <summary>Registers a house (identity/components) and returns its id, assigning one when it is 0.</summary>
        public static int Register(HouseInstance house) => _core.Register(house);

        public static void Unregister(int houseId) => _core.Unregister(houseId);

        public static bool TryGetHouseAt(Vector3 worldPos, out HouseHandle house) =>
            _core.TryGetHouseAt(worldPos, out house);

        public static bool TryGetHouse(int houseId, out HouseHandle house) => _core.TryGetHouse(houseId, out house);

        /// <summary>Fills <paramref name="results"/> with houses near the point; returns how many were written.</summary>
        public static int FindHousesNear(Vector3 pos, float radius, HouseHandle[] results) =>
            _core.FindHousesNear(pos, radius, results);

        public static HouseOwner GetOwner(int houseId) => _core.GetOwner(houseId);

        public static void SetOwner(int houseId, HouseOwner owner) => _core.SetOwner(houseId, owner);

        public static bool IsOwned(int houseId) => _core.IsOwned(houseId);

        public static bool TryGetPlayerHome(out int houseId) => _core.TryGetPlayerHome(out houseId);

        /// <summary>The stable save key of a live house, or an empty string when it is not registered.</summary>
        public static string GetHouseSaveKey(int houseId) => _core.GetHouseSaveKey(houseId);

        public static bool TryGetPlayerHomeKey(out string key) => _core.TryGetPlayerHomeKey(out key);

        /// <summary>The old positional key of a live house, or empty. Read-only save fallback.</summary>
        public static string GetHouseLegacySaveKey(int houseId) => _core.GetHouseLegacySaveKey(houseId);

        /// <summary>True while a registered house's old positional key exactly matches the saved key.</summary>
        public static bool IsLegacyKeyLive(string legacyKey) => _core.IsLegacyKeyLive(legacyKey);

        /// <summary>Rebinds a pending home and its door records from an old key to a matched durable key.</summary>
        public static bool MigratePlayerHome(string oldKey, string newKey) =>
            _core.MigratePlayerHome(oldKey, newKey);

        /// <summary>Drops one saved door/barricade record whose index no longer exists on the matched house.</summary>
        public static void DropDoorRecord(string houseKey, int doorIndex) =>
            _core.DropDoorRecord(houseKey, doorIndex);

        /// <summary>Applies a loaded home now when its house is live, otherwise when that house registers.</summary>
        public static void SetPendingPlayerHome(string key) => _core.SetPendingPlayerHome(key);

        /// <summary>Registers an occupant (id = <see cref="UnityEngine.Object.GetInstanceID"/>) for the next tick.</summary>
        public static void RegisterOccupant(Transform occupant, HouseOccupantKind kind)
        {
            if (occupant == null) return;
            var id = occupant.GetInstanceID();
            _occupants[id] = occupant;
            _core.RegisterOccupant(id, kind);
        }

        public static void UnregisterOccupant(Transform occupant)
        {
            if (occupant == null) return;
            var id = occupant.GetInstanceID();
            _occupants.Remove(id);
            _core.UnregisterOccupant(id);
        }

        public static bool TryGetOccupiedHouse(Transform occupant, out HouseHandle house)
        {
            if (occupant != null && _core.TryGetOccupiedHouse(occupant.GetInstanceID(), out house)) return true;
            house = default;
            return false;
        }

        public static bool TryOpenDoor(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            _core.TryOpenDoor(houseId, doorIndex);

        public static bool TryCloseDoor(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            _core.TryCloseDoor(houseId, doorIndex);

        public static bool IsDoorOpen(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            _core.IsDoorOpen(houseId, doorIndex);

        /// <summary>v1 lock source: a bound leaf's serialized flag, else false (no door prefab sets one yet).</summary>
        public static bool IsDoorLocked(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            _core.IsDoorLocked(houseId, doorIndex);

        public static void SetDoorLocked(int houseId, int doorIndex, bool locked) =>
            _core.SetDoorLocked(houseId, doorIndex, locked);

        /// <summary>Barricades one door by STABLE house key; closes it now and refuses any later open.</summary>
        public static bool SetDoorBarricaded(string houseKey, int doorIndex, bool barricaded) =>
            _core.SetDoorBarricaded(houseKey, doorIndex, barricaded);

        public static bool SetDoorBarricaded(int houseId, int doorIndex, bool barricaded) =>
            _core.SetDoorBarricaded(houseId, doorIndex, barricaded);

        public static bool IsDoorBarricaded(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            _core.IsDoorBarricaded(houseId, doorIndex);

        /// <summary>Queues one saved barricade; it applies when the house registers or its chunk binds.</summary>
        public static void SetPendingDoorBarricade(string houseKey, int doorIndex, bool barricaded) =>
            _core.SetPendingDoorBarricade(houseKey, doorIndex, barricaded);

        /// <summary>Appends every barricaded door as (stable key, index) for the save; caller clears the lists.</summary>
        public static int CopyBarricadedDoors(System.Collections.Generic.List<string> houseKeys,
            System.Collections.Generic.List<int> doorIndices) => _core.CopyBarricadedDoors(houseKeys, doorIndices);

        public static bool TryGetDoorCount(int houseId, out int count) => _core.TryGetDoorCount(houseId, out count);

        /// <summary>Window count from the baked plan edges; false when the house is unknown or has no windows.</summary>
        public static bool TryGetWindowCount(int houseId, out int count) => _core.TryGetWindowCount(houseId, out count);

        /// <summary>World centre/outward of one stably indexed window; false for an unknown house or bad index.</summary>
        public static bool TryGetWindowWorld(int houseId, int index, out Vector3 centre, out Vector3 outward) =>
            _core.TryGetWindowWorld(houseId, index, out centre, out outward);

        /// <summary>Exterior solid wall count from the baked plan edges; false when unknown or none.</summary>
        public static bool TryGetWallSegmentCount(int houseId, out int count) =>
            _core.TryGetWallSegmentCount(houseId, out count);

        /// <summary>World centre/outward/width of one exterior solid wall segment; false for unknown house or index.</summary>
        public static bool TryGetWallSegmentWorld(int houseId, int index, out Vector3 centre, out Vector3 outward,
            out float width) => _core.TryGetWallSegmentWorld(houseId, index, out centre, out outward, out width);

        /// <summary>Copies one house's open flags by plan index; returns how many doors are open.</summary>
        public static int CopyDoorOpenStates(int houseId, bool[] dest) => _core.CopyDoorOpenStates(houseId, dest);

        /// <summary>Queues one saved door; it applies when the house registers or its chunk binds.</summary>
        public static void SetPendingDoorState(string houseKey, int doorIndex, bool open) =>
            _core.SetPendingDoorState(houseKey, doorIndex, open);

        /// <summary>Appends every open door as (stable key, index) for the save; caller clears the lists.</summary>
        public static int CopyOpenDoors(System.Collections.Generic.List<string> houseKeys,
            System.Collections.Generic.List<int> doorIndices) => _core.CopyOpenDoors(houseKeys, doorIndices);

        /// <summary>
        ///     Advances every registered occupant's containment from its transform. Destroyed occupants are dropped
        ///     from both the transform map and the tracker. Call this from the 0.25 s host tick, never per frame.
        /// </summary>
        public static void TickOccupants()
        {
            _deadOccupants.Clear();
            foreach (var pair in _occupants)
            {
                var occupant = pair.Value;
                if (occupant == null)
                {
                    _deadOccupants.Add(pair.Key);
                    continue;
                }

                _core.UpdateOccupant(pair.Key, occupant.position);
            }

            for (var i = 0; i < _deadOccupants.Count; i++)
            {
                var id = _deadOccupants[i];
                _occupants.Remove(id);
                _core.UnregisterOccupant(id);
            }
        }

        /// <summary>Drops every house, occupant and door state for a new world session.</summary>
        public static void ResetForNewSession()
        {
            _occupants.Clear();
            _deadOccupants.Clear();
            HouseRegistered = null;
            HouseUnregistered = null;
            OccupantEntered = null;
            OccupantExited = null;
            DoorChanged = null;
            ResetCore();
        }

        private static void ResetCore()
        {
            _core = new HouseRegistryCore();
            _core.HouseRegistered += RaiseHouseRegistered;
            _core.HouseUnregistered += RaiseHouseUnregistered;
            _core.OccupantEntered += RaiseEntered;
            _core.OccupantExited += RaiseExited;
            _core.OwnerChanged += RaiseOwnerChanged;
            _core.DoorChanged += RaiseDoorChanged;
        }

        private static void RaiseHouseRegistered(int houseId) => HouseRegistered?.Invoke(houseId);

        private static void RaiseHouseUnregistered(int houseId) => HouseUnregistered?.Invoke(houseId);

        private static void RaiseEntered(HouseOccupancyEvent e) => OccupantEntered?.Invoke(e);

        private static void RaiseExited(HouseOccupancyEvent e) => OccupantExited?.Invoke(e);

        private static void RaiseOwnerChanged(int houseId, HouseOwner owner) => OwnerChanged?.Invoke(houseId, owner);

        private static void RaiseDoorChanged(int houseId, int doorIndex, bool open) =>
            DoorChanged?.Invoke(houseId, doorIndex, open);
    }
}
