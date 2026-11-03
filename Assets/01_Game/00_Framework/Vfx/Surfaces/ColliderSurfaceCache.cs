using System.Collections.Generic;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Collider instance id to resolved surface. Capped at 4096; cleared on overflow and on session end.</summary>
    public sealed class ColliderSurfaceCache
    {
        private readonly int _capacity;
        private readonly Dictionary<int, SurfaceKind> _cache;

        public ColliderSurfaceCache(int capacity = 4096)
        {
            _capacity = capacity < 1 ? 1 : capacity;
            _cache = new Dictionary<int, SurfaceKind>(_capacity);
        }

        public int Count => _cache.Count;

        public bool TryGet(int instanceId, out SurfaceKind kind)
        {
            return _cache.TryGetValue(instanceId, out kind);
        }

        public void Set(int instanceId, SurfaceKind kind)
        {
            _cache[instanceId] = kind;
            if (_cache.Count >= _capacity) _cache.Clear();
        }

        public void Clear()
        {
            _cache.Clear();
        }
    }
}
