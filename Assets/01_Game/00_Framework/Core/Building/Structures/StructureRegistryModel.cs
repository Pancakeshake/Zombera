// Pure registry of live player structures (PLAN §10.2): non-alloc proximity + footprint overlap.
using System;
using System.Collections.Generic;

namespace Zombera.Building
{
    /// <summary>One live structure in the registry.</summary>
    public readonly struct StructureEntry
    {
        public readonly StructureId Id;
        public readonly Vec3 Position;
        public readonly Footprint2D Footprint;

        public StructureEntry(StructureId id, Vec3 position, Footprint2D footprint)
        {
            Id = id;
            Position = position;
            Footprint = footprint;
        }
    }

    /// <summary>
    /// Registry of live player structures. <see cref="FindNear"/> clears and fills a caller buffer
    /// without allocating; <see cref="Overlaps"/> backs Landscaping's <c>IStructureFootprints</c>.
    /// </summary>
    public sealed class StructureRegistryModel : IStructureFootprints
    {
        private readonly List<StructureEntry> _entries = new List<StructureEntry>();
        private readonly Dictionary<StructureId, int> _indexById = new Dictionary<StructureId, int>();

        public int Count => _entries.Count;

        public IReadOnlyList<StructureEntry> Entries => _entries;

        public void Add(StructureId id, Vec3 position, Footprint2D footprint)
        {
            if (id.IsNone)
            {
                throw new ArgumentException("Registry entries need a structure id.", nameof(id));
            }

            if (_indexById.ContainsKey(id))
            {
                throw new InvalidOperationException("Structure " + id + " is already registered.");
            }

            _indexById.Add(id, _entries.Count);
            _entries.Add(new StructureEntry(id, position, footprint));
        }

        public bool TryAdd(StructureId id, Vec3 position, Footprint2D footprint)
        {
            if (id.IsNone || _indexById.ContainsKey(id))
            {
                return false;
            }

            _indexById.Add(id, _entries.Count);
            _entries.Add(new StructureEntry(id, position, footprint));
            return true;
        }

        public bool Remove(StructureId id)
        {
            if (!_indexById.TryGetValue(id, out var index))
            {
                return false;
            }

            var lastIndex = _entries.Count - 1;
            _entries[index] = _entries[lastIndex];
            _entries.RemoveAt(lastIndex);
            _indexById.Remove(id);
            if (index != lastIndex)
            {
                _indexById[_entries[index].Id] = index;
            }

            return true;
        }

        public bool TryGet(StructureId id, out StructureEntry entry)
        {
            if (_indexById.TryGetValue(id, out var index))
            {
                entry = _entries[index];
                return true;
            }

            entry = default;
            return false;
        }

        public void Clear()
        {
            _entries.Clear();
            _indexById.Clear();
        }

        /// <summary>
        /// Clears <paramref name="buffer"/> and fills it with every structure within
        /// <paramref name="radius"/> metres on the XZ plane (boundary included). No allocation.
        /// </summary>
        public void FindNear(Vec3 origin, float radius, List<StructureId> buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (float.IsNaN(radius) || radius < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(radius), radius, "Radius must be non-negative.");
            }

            buffer.Clear();
            var radiusSquared = radius * radius;
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                var dx = entry.Position.X - origin.X;
                var dz = entry.Position.Z - origin.Z;
                if ((dx * dx) + (dz * dz) <= radiusSquared)
                {
                    buffer.Add(entry.Id);
                }
            }
        }

        /// <summary>
        /// True when <paramref name="footprint"/> overlaps any registered footprint other than
        /// <paramref name="excludeId"/> (PLAN §5.3 overlap check).
        /// </summary>
        public bool Overlaps(Footprint2D footprint, StructureId excludeId)
        {
            for (var i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (!excludeId.IsNone && entry.Id == excludeId)
                {
                    continue;
                }

                if (entry.Footprint.Overlaps(footprint))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
