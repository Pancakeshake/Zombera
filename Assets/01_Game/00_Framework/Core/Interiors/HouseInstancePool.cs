// Pure accounting for the inactive real chunk pool: at most capTotal chunk instances overall and
// capPerArchetype per chunk prefab. Keys are the host-supplied chunk archetype key (e.g. "<archetype>#S3").
// The host rents before instantiate and returns on swap-out.

using System.Collections.Generic;

namespace Zombera.Interiors
{
    public sealed class HouseInstancePool
    {
        private readonly int _capTotal;
        private readonly int _capPerArchetype;
        private readonly Dictionary<string, int> _counts = new();
        private int _total;

        public HouseInstancePool(int capTotal = 6, int capPerArchetype = 1)
        {
            _capTotal = capTotal < 0 ? 0 : capTotal;
            _capPerArchetype = capPerArchetype < 0 ? 0 : capPerArchetype;
        }

        public int CountTotal => _total;

        public int Count(string chunkKey) =>
            _counts.TryGetValue(chunkKey ?? string.Empty, out var count) ? count : 0;

        /// <summary>True when a pooled chunk instance was handed out (and removed from the pool).</summary>
        public bool TryRent(string chunkKey)
        {
            var key = chunkKey ?? string.Empty;
            if (!_counts.TryGetValue(key, out var count) || count <= 0) return false;

            if (count == 1) _counts.Remove(key);
            else _counts[key] = count - 1;
            _total--;
            return true;
        }

        /// <summary>True when the chunk can stay pooled; false means the caller destroys it.</summary>
        public bool TryReturn(string chunkKey)
        {
            if (_total >= _capTotal) return false;

            var key = chunkKey ?? string.Empty;
            _counts.TryGetValue(key, out var count);
            if (count >= _capPerArchetype) return false;

            _counts[key] = count + 1;
            _total++;
            return true;
        }
    }
}
