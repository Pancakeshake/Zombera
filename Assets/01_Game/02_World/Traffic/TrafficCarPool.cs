using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Per-prefab, per-variant pool of car instances, shaped like <c>ZombieSpawner</c>'s pool (one
    ///     queue per key, instance-to-source bookkeeping, a membership guard against double returns).
    ///     Handing out an instance from another key's queue would swap the car model or its tint, so the
    ///     prefab plus the vehicle-variant index is the pool key: a released directed car can never leak
    ///     its navy tint onto an ambient Sedan.
    /// </summary>
    internal sealed class TrafficCarPool
    {
        private readonly struct PoolKey
        {
            public PoolKey(GameObject prefab, int variant)
            {
                Prefab = prefab;
                Variant = variant;
            }

            public GameObject Prefab { get; }
            public int Variant { get; }

            public bool Equals(PoolKey other) => Prefab == other.Prefab && Variant == other.Variant;
            public override bool Equals(object obj) => obj is PoolKey other && Equals(other);
            public override int GetHashCode() => ((Prefab != null ? Prefab.GetHashCode() : 0) * 397) ^ Variant;
        }

        private readonly Dictionary<PoolKey, Queue<GameObject>> _poolsByKey = new();
        private readonly Dictionary<GameObject, GameObject> _sourcePrefabByInstance = new();
        private readonly Dictionary<GameObject, int> _variantByInstance = new();
        private readonly HashSet<GameObject> _pooledInstances = new();
        private readonly Transform _parent;

        public TrafficCarPool(Transform parent)
        {
            _parent = parent;
        }

        /// <summary>Instances currently parked in a pool.</summary>
        public int PooledCount => _pooledInstances.Count;

        /// <summary>Reuses a pooled instance of <paramref name="prefab" /> / <paramref name="variant" /> or instantiates one.</summary>
        public GameObject Take(GameObject prefab, int variant = 0)
        {
            if (prefab == null) return null;

            var key = new PoolKey(prefab, variant);
            if (_poolsByKey.TryGetValue(key, out var queue) && queue.Count > 0)
            {
                var pooled = queue.Dequeue();
                _pooledInstances.Remove(pooled);
                pooled.SetActive(true);
                return pooled;
            }

            var instance = UnityEngine.Object.Instantiate(prefab, _parent);
            instance.name = prefab.name + "_Traffic";
            _sourcePrefabByInstance[instance] = prefab;
            _variantByInstance[instance] = variant;
            return instance;
        }

        /// <summary>Returns an instance to its own prefab+variant queue; a second return is ignored.</summary>
        public void Return(GameObject instance)
        {
            if (instance == null) return;
            if (!_sourcePrefabByInstance.TryGetValue(instance, out var prefab) || prefab == null)
            {
                UnityEngine.Object.Destroy(instance);
                return;
            }

            if (!_pooledInstances.Add(instance)) return;

            instance.SetActive(false);
            instance.transform.SetParent(_parent, false);
            var variant = _variantByInstance.TryGetValue(instance, out var value) ? value : 0;
            var key = new PoolKey(prefab, variant);
            if (!_poolsByKey.TryGetValue(key, out var queue))
            {
                queue = new Queue<GameObject>(4);
                _poolsByKey[key] = queue;
            }

            queue.Enqueue(instance);
        }

        /// <summary>Destroys every pooled and checked-out instance; used when the component is destroyed.</summary>
        public void DestroyAll()
        {
            foreach (var queue in _poolsByKey.Values)
            {
                while (queue.Count > 0)
                {
                    var instance = queue.Dequeue();
                    if (instance != null) UnityEngine.Object.Destroy(instance);
                }
            }

            foreach (var instance in _sourcePrefabByInstance.Keys)
            {
                if (instance == null) continue;
                if (_pooledInstances.Contains(instance)) continue;
                UnityEngine.Object.Destroy(instance);
            }

            _poolsByKey.Clear();
            _sourcePrefabByInstance.Clear();
            _variantByInstance.Clear();
            _pooledInstances.Clear();
        }
    }
}
