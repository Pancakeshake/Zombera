// Door open/closed state keyed by (houseId, doorIndex). Independent of the renderer and the prefab instance, so
// the state can be re-applied after a proxy <-> real building swap. Default is closed; only real changes notify.

using System;
using System.Collections.Generic;

namespace Zombera.Interiors
{
    public sealed class HouseDoorStateStore
    {
        private readonly Dictionary<long, bool> _open = new(64);
        private readonly List<long> _scratch = new(8);

        public event Action<int, int, bool> Changed;

        /// <summary>Returns true only when the stored state actually changed.</summary>
        public bool SetOpen(int houseId, int doorIndex, bool open)
        {
            var key = Key(houseId, doorIndex);
            var exists = _open.ContainsKey(key);
            if (exists == open) return false;

            if (open) _open[key] = true;
            else _open.Remove(key);
            Changed?.Invoke(houseId, doorIndex, open);
            return true;
        }

        public bool IsOpen(int houseId, int doorIndex) => _open.ContainsKey(Key(houseId, doorIndex));

        /// <summary>Forgets every door of a house (used when the house unregisters). No change events.</summary>
        public void Clear(int houseId)
        {
            _scratch.Clear();
            foreach (var key in _open.Keys)
            {
                if ((int)(key >> 32) == houseId) _scratch.Add(key);
            }

            for (var i = 0; i < _scratch.Count; i++) _open.Remove(_scratch[i]);
        }

        /// <summary>Writes open flags by door index into <paramref name="dest"/>; returns how many were written.</summary>
        public int CopyOpenStates(int houseId, bool[] dest)
        {
            if (dest == null) return 0;
            for (var i = 0; i < dest.Length; i++) dest[i] = false;

            var count = 0;
            foreach (var pair in _open)
            {
                if ((int)(pair.Key >> 32) != houseId) continue;
                var doorIndex = (int)(uint)pair.Key;
                if (doorIndex < 0 || doorIndex >= dest.Length) continue;
                dest[doorIndex] = true;
                count++;
            }

            return count;
        }

        private static long Key(int houseId, int doorIndex) => ((long)houseId << 32) | (uint)doorIndex;
    }
}
