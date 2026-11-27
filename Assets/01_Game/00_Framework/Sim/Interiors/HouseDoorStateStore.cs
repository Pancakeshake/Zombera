// Door open/locked state keyed by (STABLE house key, door index), never by the registration-order house id, so a
// streamed-out house keeps its doors like it keeps its owner. Default is closed; only real changes notify.
// Pure C#: the offline host exercises every rule without a scene.

using System;
using System.Collections.Generic;

namespace Zombera.Interiors
{
    public sealed class HouseDoorStateStore
    {
        private readonly struct DoorKey : IEquatable<DoorKey>
        {
            public readonly string HouseKey;
            public readonly int DoorIndex;

            public DoorKey(string houseKey, int doorIndex)
            {
                HouseKey = houseKey;
                DoorIndex = doorIndex;
            }

            public bool Equals(DoorKey other) =>
                DoorIndex == other.DoorIndex && string.Equals(HouseKey, other.HouseKey, StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is DoorKey other && Equals(other);

            public override int GetHashCode()
            {
                unchecked { return ((HouseKey != null ? HouseKey.GetHashCode() : 0) * 397) ^ DoorIndex; }
            }
        }

        private readonly HashSet<DoorKey> _open = new();
        private readonly HashSet<DoorKey> _locked = new();
        private readonly HashSet<DoorKey> _barricaded = new();
        private readonly Dictionary<int, string> _keysByHouseId = new(64);

        public event Action<int, int, bool> Changed;

        /// <summary>Binds a live id to its stable key. Door state is stored under the key only.</summary>
        public void OnHouseRegistered(int houseId, string key)
        {
            if (houseId == 0 || string.IsNullOrEmpty(key)) return;
            _keysByHouseId[houseId] = key;
        }

        /// <summary>Drops the id binding but keeps every door state by stable key, so it returns with the house.</summary>
        public void OnHouseUnregistered(int houseId) => _keysByHouseId.Remove(houseId);

        /// <summary>
        /// Moves every record from an exact old positional key onto the house's durable key. Called when a house
        /// registers and its legacy key matches a loaded save; also used by the migration host. Idempotent.
        /// </summary>
        public void Rebind(string oldKey, string newKey)
        {
            if (string.IsNullOrEmpty(oldKey) || string.IsNullOrEmpty(newKey) || oldKey == newKey) return;
            RebindSet(_open, oldKey, newKey);
            RebindSet(_locked, oldKey, newKey);
            RebindSet(_barricaded, oldKey, newKey);
        }

        private static void RebindSet(HashSet<DoorKey> set, string oldKey, string newKey)
        {
            if (set.Count == 0) return;
            var moved = new List<DoorKey>();
            foreach (var key in set)
            {
                if (string.Equals(key.HouseKey, oldKey, StringComparison.Ordinal)) moved.Add(key);
            }

            for (var i = 0; i < moved.Count; i++)
            {
                set.Remove(moved[i]);
                set.Add(new DoorKey(newKey, moved[i].DoorIndex));
            }
        }

        /// <summary>Returns true only when the stored state actually changed. A barricaded door never opens.</summary>
        public bool SetOpen(int houseId, int doorIndex, bool open)
        {
            if (!TryResolveKey(houseId, out var houseKey)) return false;

            var key = new DoorKey(houseKey, doorIndex);
            if (open && _barricaded.Contains(key)) return false;

            var exists = _open.Contains(key);
            if (exists == open) return false;

            if (open) _open.Add(key);
            else _open.Remove(key);
            Changed?.Invoke(houseId, doorIndex, open);
            return true;
        }

        public bool IsOpen(int houseId, int doorIndex) =>
            TryResolveKey(houseId, out var houseKey) && _open.Contains(new DoorKey(houseKey, doorIndex));

        /// <summary>v1 has no runtime lock source; a bound <c>DoorController</c> flag is pushed here.</summary>
        public bool IsLocked(int houseId, int doorIndex) =>
            TryResolveKey(houseId, out var houseKey) && _locked.Contains(new DoorKey(houseKey, doorIndex));

        public bool SetLocked(int houseId, int doorIndex, bool locked)
        {
            if (!TryResolveKey(houseId, out var houseKey)) return false;

            var key = new DoorKey(houseKey, doorIndex);
            return locked ? _locked.Add(key) : _locked.Remove(key);
        }

        /// <summary>Barricaded is a separate flag from locked; either one refuses an open and neither clears the other.</summary>
        public bool IsBarricaded(int houseId, int doorIndex) =>
            TryResolveKey(houseId, out var houseKey) && _barricaded.Contains(new DoorKey(houseKey, doorIndex));

        /// <summary>
        /// Barricading closes the door and keeps it closed; only a real close raises <see cref="Changed"/>.
        /// Clearing the barricade leaves the door closed.
        /// </summary>
        public bool SetBarricaded(int houseId, int doorIndex, bool barricaded)
        {
            if (!TryResolveKey(houseId, out var houseKey)) return false;

            var key = new DoorKey(houseKey, doorIndex);
            if (!barricaded) return _barricaded.Remove(key);

            var added = _barricaded.Add(key);
            if (_open.Remove(key)) Changed?.Invoke(houseId, doorIndex, false);
            return added;
        }

        /// <summary>
        /// Explicit forget of one house's state. <see cref="HouseRegistryCore.Unregister"/> no longer calls this:
        /// the whole point of the stable key is that a streamed-out house keeps its doors.
        /// </summary>
        public void Clear(int houseId)
        {
            if (!TryResolveKey(houseId, out var houseKey)) return;

            _open.RemoveWhere(key => string.Equals(key.HouseKey, houseKey, StringComparison.Ordinal));
            _locked.RemoveWhere(key => string.Equals(key.HouseKey, houseKey, StringComparison.Ordinal));
            _barricaded.RemoveWhere(key => string.Equals(key.HouseKey, houseKey, StringComparison.Ordinal));
        }

        /// <summary>Restores one saved door before its house streams in; an empty key is a no-op.</summary>
        public void SetPendingOpen(string houseKey, int doorIndex, bool open)
        {
            if (string.IsNullOrEmpty(houseKey) || doorIndex < 0) return;

            var key = new DoorKey(houseKey, doorIndex);
            if (!open)
            {
                _open.Remove(key);
                return;
            }

            // A barricade restored earlier is authoritative: a door cannot be open behind boards.
            if (_barricaded.Contains(key)) return;
            _open.Add(key);
        }

        /// <summary>Restores one saved barricade before its house streams in; a barricade always clears pending open.</summary>
        public void SetPendingBarricaded(string houseKey, int doorIndex, bool barricaded)
        {
            if (string.IsNullOrEmpty(houseKey) || doorIndex < 0) return;

            var key = new DoorKey(houseKey, doorIndex);
            if (!barricaded)
            {
                _barricaded.Remove(key);
                return;
            }

            _barricaded.Add(key);
            _open.Remove(key);
        }

        /// <summary>Appends every barricaded door as (stable key, index) for the save. The caller clears the lists.</summary>
        public int CopyBarricadedDoors(List<string> houseKeys, List<int> doorIndices)
        {
            if (houseKeys == null || doorIndices == null) return 0;

            var count = 0;
            foreach (var key in _barricaded)
            {
                houseKeys.Add(key.HouseKey);
                doorIndices.Add(key.DoorIndex);
                count++;
            }

            return count;
        }

        /// <summary>Appends every open door as (stable key, index) for the save. The caller clears the lists.</summary>
        public int CopyOpenDoors(List<string> houseKeys, List<int> doorIndices)
        {
            if (houseKeys == null || doorIndices == null) return 0;

            var count = 0;
            foreach (var key in _open)
            {
                houseKeys.Add(key.HouseKey);
                doorIndices.Add(key.DoorIndex);
                count++;
            }

            return count;
        }

        /// <summary>Writes open flags by door index into <paramref name="dest"/>; returns how many were written.</summary>
        public int CopyOpenStates(int houseId, bool[] dest)
        {
            if (dest == null) return 0;
            for (var i = 0; i < dest.Length; i++) dest[i] = false;
            if (!TryResolveKey(houseId, out var houseKey)) return 0;

            var count = 0;
            foreach (var key in _open)
            {
                if (key.DoorIndex < 0 || key.DoorIndex >= dest.Length) continue;
                if (!string.Equals(key.HouseKey, houseKey, StringComparison.Ordinal)) continue;
                dest[key.DoorIndex] = true;
                count++;
            }

            return count;
        }

        /// <summary>Removes one record that no longer fits the matched house (out-of-range index).</summary>
        public void Drop(string houseKey, int doorIndex)
        {
            if (string.IsNullOrEmpty(houseKey)) return;
            var key = new DoorKey(houseKey, doorIndex);
            _open.Remove(key);
            _locked.Remove(key);
            _barricaded.Remove(key);
        }

        private bool TryResolveKey(int houseId, out string houseKey) =>
            _keysByHouseId.TryGetValue(houseId, out houseKey);
    }
}
