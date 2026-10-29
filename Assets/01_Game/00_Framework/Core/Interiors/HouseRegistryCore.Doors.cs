// Door half of the registry: resolves HouseHandle.FrontDoor to the plan's isFront record and validates the index
// before touching the shared door-state store, so an unknown house or a bad index is a clean false.
// Locked doors are refused here, which is the single gate every caller (auto-open, hover/E, save) goes through.

using System.Collections.Generic;

namespace Zombera.Interiors
{
    public sealed partial class HouseRegistryCore
    {
        public bool TryOpenDoor(int houseId, int doorIndex = HouseHandle.FrontDoor) => SetDoor(houseId, doorIndex, true);

        public bool TryCloseDoor(int houseId, int doorIndex = HouseHandle.FrontDoor) => SetDoor(houseId, doorIndex, false);

        public bool IsDoorOpen(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            TryResolveDoor(houseId, doorIndex, out var resolved) && _doors.IsOpen(houseId, resolved);

        /// <summary>
        /// True when the door is stored locked (or a bound leaf reported one). v1 has no runtime lock source:
        /// <c>DoorController</c> gained a serialized <c>startsLocked</c> flag, pushed on bind, so today this is
        /// false unless a prefab opts in.
        /// </summary>
        public bool IsDoorLocked(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            TryResolveDoor(houseId, doorIndex, out var resolved) && _doors.IsLocked(houseId, resolved);

        /// <summary>Records a leaf's lock flag; called when a chunk binds its <c>DoorController</c>.</summary>
        public bool SetDoorLocked(int houseId, int doorIndex, bool locked)
        {
            if (!TryResolveDoor(houseId, doorIndex, out var resolved)) return false;
            return _doors.SetLocked(houseId, resolved, locked);
        }

        /// <summary>
        /// Barricade one door of a live house addressed by its STABLE key. Separate from the lock: a lock push keeps
        /// the barricade and clearing the barricade keeps the lock. Barricading closes the door.
        /// </summary>
        public bool SetDoorBarricaded(string houseKey, int doorIndex, bool barricaded)
        {
            if (!TryFindLiveHouseId(houseKey, out var houseId)) return false;
            return SetDoorBarricaded(houseId, doorIndex, barricaded);
        }

        /// <summary>Barricade overload for a caller that already holds the live house id.</summary>
        public bool SetDoorBarricaded(int houseId, int doorIndex, bool barricaded)
        {
            if (!TryResolveDoor(houseId, doorIndex, out var resolved)) return false;
            return _doors.SetBarricaded(houseId, resolved, barricaded);
        }

        public bool IsDoorBarricaded(int houseId, int doorIndex = HouseHandle.FrontDoor) =>
            TryResolveDoor(houseId, doorIndex, out var resolved) && _doors.IsBarricaded(houseId, resolved);

        /// <summary>Queues one saved barricade; it applies when the house registers or its chunk binds.</summary>
        public void SetPendingDoorBarricade(string houseKey, int doorIndex, bool barricaded) =>
            _doors.SetPendingBarricaded(houseKey, doorIndex, barricaded);

        /// <summary>Appends every barricaded door as (stable key, index) for the save. Caller clears the lists.</summary>
        public int CopyBarricadedDoors(List<string> houseKeys, List<int> doorIndices) =>
            _doors.CopyBarricadedDoors(houseKeys, doorIndices);

        public bool TryGetDoorCount(int houseId, out int count)
        {
            count = 0;
            if (!_index.TryGet(houseId, out var instance)) return false;

            count = DoorCount(instance);
            return count > 0;
        }

        /// <summary>Copies the opened flags of one house into <paramref name="dest"/>; returns how many are open.</summary>
        public int CopyDoorOpenStates(int houseId, bool[] dest) => _doors.CopyOpenStates(houseId, dest);

        /// <summary>Queues one saved door; it shows on the house's next registration or chunk bind.</summary>
        public void SetPendingDoorState(string houseKey, int doorIndex, bool open) =>
            _doors.SetPendingOpen(houseKey, doorIndex, open);

        public int CopyOpenDoors(List<string> houseKeys, List<int> doorIndices) =>
            _doors.CopyOpenDoors(houseKeys, doorIndices);

        /// <summary>
        /// True when the house and door index are valid; the store still reports only real changes. A locked or
        /// barricaded door refuses, including a close, so no caller can open one behind the runtime's back.
        /// </summary>
        private bool SetDoor(int houseId, int doorIndex, bool open)
        {
            if (!TryResolveDoor(houseId, doorIndex, out var resolved)) return false;
            if (_doors.IsLocked(houseId, resolved)) return false;
            if (_doors.IsBarricaded(houseId, resolved)) return false;

            _doors.SetOpen(houseId, resolved, open);
            return true;
        }

        /// <summary>Live id for a stable key; a key whose house has streamed out is not addressable.</summary>
        private bool TryFindLiveHouseId(string houseKey, out int houseId)
        {
            houseId = 0;
            if (string.IsNullOrEmpty(houseKey)) return false;
            if (!_idByStableKey.TryGetValue(houseKey, out var id)) return false;
            if (!_index.TryGet(id, out _)) return false;

            houseId = id;
            return true;
        }

        private bool TryResolveDoor(int houseId, int doorIndex, out int resolved)
        {
            resolved = 0;
            if (!_index.TryGet(houseId, out var instance)) return false;

            var count = DoorCount(instance);
            if (count <= 0) return false;

            resolved = doorIndex == HouseHandle.FrontDoor ? FrontDoorIndex(instance) : doorIndex;
            return resolved >= 0 && resolved < count;
        }

        private static int DoorCount(HouseInstance instance)
        {
            var doors = instance.Plan != null ? instance.Plan.doors : null;
            return doors != null ? doors.Length : 1;
        }

        private static int FrontDoorIndex(HouseInstance instance)
        {
            var doors = instance.Plan != null ? instance.Plan.doors : null;
            if (doors == null) return 0;

            for (var i = 0; i < doors.Length; i++)
            {
                if (doors[i] != null && doors[i].isFront) return i;
            }

            return 0;
        }
    }
}
