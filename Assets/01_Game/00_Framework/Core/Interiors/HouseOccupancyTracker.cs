// Per-occupant house hysteresis: enter at the enter margin, leave only beyond the exit margin, and report a
// storey change separately so a unit on a staircase does not look like it left the house.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public sealed class HouseOccupancyTracker
    {
        private struct Entry
        {
            public HouseOccupantKind Kind;
            public int HouseId;
            public int Storey;
        }

        private readonly HouseSpatialIndex _index;
        private readonly float _enterMargin;
        private readonly float _exitMargin;
        private readonly Dictionary<int, Entry> _entries = new(64);
        private readonly List<int> _scratch = new(16);

        public event Action<HouseOccupancyEvent> Changed;

        /// <summary>Raised instead of <see cref="Changed"/> when an occupant moves between storeys of one house.</summary>
        public event Action<int, int, int> StoreyChanged;

        public HouseOccupancyTracker(HouseSpatialIndex index, float enterMargin = -0.2f, float exitMargin = 0.5f)
        {
            _index = index;
            _enterMargin = enterMargin;
            _exitMargin = exitMargin;
        }

        public void Register(int occupantId, HouseOccupantKind kind)
        {
            if (_entries.TryGetValue(occupantId, out var entry))
            {
                entry.Kind = kind;
                _entries[occupantId] = entry;
                return;
            }

            _entries[occupantId] = new Entry { Kind = kind, HouseId = 0, Storey = 0 };
        }

        /// <summary>Removes the occupant; fires an exit when it was inside.</summary>
        public void Unregister(int occupantId)
        {
            if (!_entries.TryGetValue(occupantId, out var entry)) return;
            _entries.Remove(occupantId);
            if (entry.HouseId != 0) RaiseExit(occupantId, entry);
        }

        public void UpdateOccupant(int occupantId, Vector3 worldPos)
        {
            if (!_entries.TryGetValue(occupantId, out var entry)) return;
            if (entry.HouseId == 0)
            {
                TryEnter(occupantId, entry, worldPos);
                return;
            }

            if (!_index.TryGet(entry.HouseId, out var house) || !house.ContainsWorld(worldPos, _exitMargin, out var storey))
            {
                Leave(occupantId, entry);
                return;
            }

            if (storey == entry.Storey) return;

            entry.Storey = storey;
            _entries[occupantId] = entry;
            StoreyChanged?.Invoke(occupantId, entry.HouseId, storey);
        }

        /// <summary>Exits everyone inside the removed house; they stay registered (outside) and can enter another house.</summary>
        public void OnHouseRemoved(int houseId)
        {
            _scratch.Clear();
            foreach (var pair in _entries)
            {
                if (pair.Value.HouseId == houseId) _scratch.Add(pair.Key);
            }

            for (var i = 0; i < _scratch.Count; i++)
            {
                var occupantId = _scratch[i];
                if (!_entries.TryGetValue(occupantId, out var entry) || entry.HouseId != houseId) continue;
                Leave(occupantId, entry);
            }
        }

        public bool TryGetHouse(int occupantId, out int houseId, out int storey)
        {
            houseId = 0;
            storey = 0;
            if (!_entries.TryGetValue(occupantId, out var entry) || entry.HouseId == 0) return false;
            houseId = entry.HouseId;
            storey = entry.Storey;
            return true;
        }

        public int CountOccupants(int houseId, HouseOccupantKind kind)
        {
            var count = 0;
            foreach (var entry in _entries.Values)
            {
                if (entry.HouseId == houseId && entry.Kind == kind) count++;
            }

            return count;
        }

        private void TryEnter(int occupantId, Entry entry, Vector3 worldPos)
        {
            if (!_index.TryFindContaining(worldPos, _enterMargin, out var house, out var storey)) return;

            entry.HouseId = house.Id;
            entry.Storey = storey;
            _entries[occupantId] = entry;
            Changed?.Invoke(new HouseOccupancyEvent(occupantId, entry.Kind, entry.HouseId, storey, true));
        }

        private void ClearHouse(int occupantId, Entry entry)
        {
            entry.HouseId = 0;
            entry.Storey = 0;
            _entries[occupantId] = entry;
        }

        private void Leave(int occupantId, Entry entry)
        {
            var houseId = entry.HouseId;
            var storey = entry.Storey;
            ClearHouse(occupantId, entry);
            Changed?.Invoke(new HouseOccupancyEvent(occupantId, entry.Kind, houseId, storey, false));
        }

        private void RaiseExit(int occupantId, Entry entry) =>
            Changed?.Invoke(new HouseOccupancyEvent(occupantId, entry.Kind, entry.HouseId, entry.Storey, false));
    }
}
