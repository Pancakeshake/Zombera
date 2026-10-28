using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Per-prefab pool of car instances, shaped like <c>ZombieSpawner</c>'s pool (one queue per prefab,
    ///     instance-to-source bookkeeping, a membership guard against double returns). Handing out an instance
    ///     from another prefab's queue would swap the car model, so the prefab is the pool key.
    /// </summary>
    internal sealed class TrafficCarPool
    {
        private readonly Dictionary<GameObject, Queue<GameObject>> _poolsByPrefab = new();
        private readonly Dictionary<GameObject, GameObject> _sourcePrefabByInstance = new();
        private readonly HashSet<GameObject> _pooledInstances = new();
        private readonly Transform _parent;

        public TrafficCarPool(Transform parent)
        {
            _parent = parent;
        }

        /// <summary>Instances currently parked in a pool.</summary>
        public int PooledCount => _pooledInstances.Count;

        /// <summary>Reuses a pooled instance of <paramref name="prefab" /> or instantiates a new one.</summary>
        public GameObject Take(GameObject prefab)
        {
            if (prefab == null) return null;

            if (_poolsByPrefab.TryGetValue(prefab, out var queue) && queue.Count > 0)
            {
                var pooled = queue.Dequeue();
                _pooledInstances.Remove(pooled);
                pooled.SetActive(true);
                return pooled;
            }

            var instance = UnityEngine.Object.Instantiate(prefab, _parent);
            instance.name = prefab.name + "_Traffic";
            _sourcePrefabByInstance[instance] = prefab;
            return instance;
        }

        /// <summary>Returns an instance to its own prefab's queue; a second return is ignored.</summary>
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
            if (!_poolsByPrefab.TryGetValue(prefab, out var queue))
            {
                queue = new Queue<GameObject>(4);
                _poolsByPrefab[prefab] = queue;
            }

            queue.Enqueue(instance);
        }

        /// <summary>Destroys every pooled and checked-out instance; used when the component is destroyed.</summary>
        public void DestroyAll()
        {
            foreach (var queue in _poolsByPrefab.Values)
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

            _poolsByPrefab.Clear();
            _sourcePrefabByInstance.Clear();
            _pooledInstances.Clear();
        }
    }
}
