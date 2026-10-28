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

        /// <summary>Raised after an occupant is found inside a house by a tick.</summary>
        public static event Action<HouseOccupancyEvent> OccupantEntered;

        /// <summary>Raised after an occupant leaves a house, is unregistered, or its house is removed.</summary>
        public static event Action<HouseOccupancyEvent> OccupantExited;

        /// <summary>Raised for every house whose owner changes, including a cleared previous home.</summary>
        public static event Action<int, HouseOwner> OwnerChanged;

        public static int HouseCount => _core.HouseCount;

        /// <summary>Registers a house (identity/components) and returns its id, assigning one when it is 0.</summary>
        public static int Register(HouseInstance house) => _core.Register(house);

        public static void Unregister(int houseId) => _core.Unregister(houseId);

        public static bool TryGetHouseAt(Vector3 worldPos, out HouseHandle house) =>
            _core.TryGetHouseAt(worldPos, out house);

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
            OccupantEntered = null;
            OccupantExited = null;
            OwnerChanged = null;
            ResetCore();
        }

        private static void ResetCore()
        {
            _core = new HouseRegistryCore();
            _core.OccupantEntered += RaiseEntered;
            _core.OccupantExited += RaiseExited;
            _core.OwnerChanged += RaiseOwnerChanged;
        }

        private static void RaiseEntered(HouseOccupancyEvent e) => OccupantEntered?.Invoke(e);

        private static void RaiseExited(HouseOccupancyEvent e) => OccupantExited?.Invoke(e);

        private static void RaiseOwnerChanged(int houseId, HouseOwner owner) => OwnerChanged?.Invoke(houseId, owner);
    }
}
