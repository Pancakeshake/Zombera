using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class ContainerRegistry : IContainerRegistry
    {
        private readonly Dictionary<string, ContainerRecord> _byId =
            new Dictionary<string, ContainerRecord>(StringComparer.Ordinal);
        private readonly Dictionary<long, List<string>> _buckets =
            new Dictionary<long, List<string>>();
        private readonly Dictionary<int, List<string>> _byBase =
            new Dictionary<int, List<string>>();
        private readonly Dictionary<int, WorldPoint> _baseCenters = new Dictionary<int, WorldPoint>();
        private readonly float _cellSize;

        public ContainerRegistry()
            : this(16f)
        {
        }

        public ContainerRegistry(float cellSize)
        {
            _cellSize = cellSize > 0f ? cellSize : 16f;
        }

        public event Action<ContainerRegistryChange> Changed;

        public int Count { get { return _byId.Count; } }

        /// <summary>
        /// Read-only view used by the save adapter to capture every registered container. Kept on
        /// the concrete class so <see cref="IContainerRegistry" /> implementers are not broken.
        /// </summary>
        public IEnumerable<ContainerRecord> All { get { return _byId.Values; } }

        public void RegisterBase(int baseId, in WorldPoint center)
        {
            _baseCenters[baseId] = center;
        }

        public bool TryGetBaseCenter(int baseId, out WorldPoint center)
        {
            return _baseCenters.TryGetValue(baseId, out center);
        }

        public bool TryGet(string containerId, out ContainerRecord record)
        {
            if (string.IsNullOrEmpty(containerId))
            {
                record = default;
                return false;
            }

            return _byId.TryGetValue(containerId, out record);
        }

        public void Register(ContainerRecord record)
        {
            if (string.IsNullOrEmpty(record.ContainerId))
            {
                throw new ArgumentException("A container record needs an id.", nameof(record));
            }

            if (record.Store == null)
            {
                throw new ArgumentException("A container record needs a store.", nameof(record));
            }

            if (_byId.ContainsKey(record.ContainerId))
            {
                throw new InvalidOperationException("Duplicate container id: " + record.ContainerId);
            }

            _byId.Add(record.ContainerId, record);
            Bucket(record).Add(record.ContainerId);
            if (record.BaseId > 0)
            {
                BaseBucket(record.BaseId).Add(record.ContainerId);
            }

            RaiseChanged(ContainerRegistryChangeKind.Registered, record.ContainerId);
        }

        public void Unregister(string containerId)
        {
            if (RemoveCore(containerId))
            {
                RaiseChanged(ContainerRegistryChangeKind.Unregistered, containerId);
            }
        }

        public bool Destroy(string containerId, bool dropContents)
        {
            return Destroy(containerId, dropContents, null);
        }

        public bool Destroy(string containerId, bool dropContents, List<ItemInstance> drops)
        {
            if (!TryGet(containerId, out var record))
            {
                return false;
            }

            if (record.Store is ItemContainer container && dropContents && record.Touched)
            {
                container.RemoveAll(drops);
            }

            RemoveCore(containerId);
            RaiseChanged(ContainerRegistryChangeKind.Destroyed, containerId);
            return true;
        }

        private bool RemoveCore(string containerId)
        {
            if (!_byId.TryGetValue(containerId, out var record))
            {
                return false;
            }

            _byId.Remove(containerId);
            RemoveFromBucket(record);
            if (record.BaseId > 0)
            {
                RemoveFromBase(record);
            }

            return true;
        }

        private void RaiseChanged(ContainerRegistryChangeKind kind, string containerId)
        {
            var handler = Changed;
            if (handler == null)
            {
                return;
            }

            var change = new ContainerRegistryChange(kind, containerId);
            var listeners = handler.GetInvocationList();
            for (var i = 0; i < listeners.Length; i++)
            {
                try
                {
                    ((Action<ContainerRegistryChange>)listeners[i])(change);
                }
                catch
                {
                    // A subscriber must never leave the registry half-mutated or stop other listeners.
                }
            }
        }

        public void CopyNear(in WorldPoint p, float radiusM, List<ContainerRecord> results)
        {
            if (results == null)
            {
                return;
            }

            results.Clear();
            var radius = radiusM < 0f ? 0f : radiusM;
            var minX = Cell(p.X - radius);
            var maxX = Cell(p.X + radius);
            var minZ = Cell(p.Z - radius);
            var maxZ = Cell(p.Z + radius);
            for (var x = minX; x <= maxX; x++)
            {
                for (var z = minZ; z <= maxZ; z++)
                {
                    CollectBucket(x, z, in p, radius, results);
                }
            }

            SortByDistance(results, in p);
        }

        public void CopyForBase(int baseId, float radiusM, List<ContainerRecord> results)
        {
            if (results == null)
            {
                return;
            }

            results.Clear();
            if (!_byBase.TryGetValue(baseId, out var ids))
            {
                return;
            }

            var hasCenter = _baseCenters.TryGetValue(baseId, out var center);
            var radius = radiusM < 0f ? 0f : radiusM;
            for (var i = 0; i < ids.Count; i++)
            {
                if (!_byId.TryGetValue(ids[i], out var record))
                {
                    continue;
                }

                if (!hasCenter || record.Position.DistanceTo(center) <= radius)
                {
                    results.Add(record);
                }
            }

            if (hasCenter)
            {
                SortByDistance(results, in center);
                return;
            }

            SortById(results);
        }

        private void CollectBucket(
            int cellX,
            int cellZ,
            in WorldPoint p,
            float radius,
            List<ContainerRecord> results)
        {
            if (!_buckets.TryGetValue(Key(cellX, cellZ), out var ids))
            {
                return;
            }

            for (var i = 0; i < ids.Count; i++)
            {
                if (_byId.TryGetValue(ids[i], out var record) &&
                    record.Position.DistanceTo(p) <= radius)
                {
                    results.Add(record);
                }
            }
        }

        private List<string> Bucket(in ContainerRecord record)
        {
            var key = Key(Cell(record.Position.X), Cell(record.Position.Z));
            if (!_buckets.TryGetValue(key, out var list))
            {
                list = new List<string>();
                _buckets.Add(key, list);
            }

            return list;
        }

        private List<string> BaseBucket(int baseId)
        {
            if (!_byBase.TryGetValue(baseId, out var list))
            {
                list = new List<string>();
                _byBase.Add(baseId, list);
            }

            return list;
        }

        private void RemoveFromBucket(in ContainerRecord record)
        {
            var key = Key(Cell(record.Position.X), Cell(record.Position.Z));
            if (!_buckets.TryGetValue(key, out var ids))
            {
                return;
            }

            ids.Remove(record.ContainerId);
            if (ids.Count == 0)
            {
                _buckets.Remove(key);
            }
        }

        private void RemoveFromBase(in ContainerRecord record)
        {
            if (!_byBase.TryGetValue(record.BaseId, out var ids))
            {
                return;
            }

            ids.Remove(record.ContainerId);
            if (ids.Count == 0)
            {
                _byBase.Remove(record.BaseId);
            }
        }

        private int Cell(float coordinate)
        {
            return (int)Math.Floor(coordinate / _cellSize);
        }

        private static long Key(int x, int z)
        {
            unchecked
            {
                return ((long)x << 32) ^ (uint)z;
            }
        }

        private static void SortByDistance(List<ContainerRecord> records, in WorldPoint p)
        {
            for (var i = 1; i < records.Count; i++)
            {
                var item = records[i];
                var j = i - 1;
                while (j >= 0 && CompareDistance(records[j], item, p) > 0)
                {
                    records[j + 1] = records[j];
                    j--;
                }

                records[j + 1] = item;
            }
        }

        private static int CompareDistance(
            in ContainerRecord left,
            in ContainerRecord right,
            in WorldPoint p)
        {
            var distance = left.Position.DistanceTo(p).CompareTo(right.Position.DistanceTo(p));
            return distance != 0
                ? distance
                : string.CompareOrdinal(left.ContainerId, right.ContainerId);
        }

        private static void SortById(List<ContainerRecord> records)
        {
            for (var i = 1; i < records.Count; i++)
            {
                var item = records[i];
                var j = i - 1;
                while (j >= 0 && string.CompareOrdinal(records[j].ContainerId, item.ContainerId) > 0)
                {
                    records[j + 1] = records[j];
                    j--;
                }

                records[j + 1] = item;
            }
        }
    }
}
