using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class BaseStorageNetwork
    {
        private readonly IContainerRegistry _registry;
        private readonly List<ContainerRecord> _scratch = new List<ContainerRecord>(16);

        public BaseStorageNetwork(IContainerRegistry registry)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public int StoresNear(int baseId, float radiusM, List<ContainerCandidate> results)
        {
            if (results == null)
            {
                return 0;
            }

            results.Clear();
            _registry.CopyForBase(baseId, radiusM, _scratch);
            if (!_registry.TryGetBaseCenter(baseId, out var center))
            {
                center = default;
            }

            for (var i = 0; i < _scratch.Count; i++)
            {
                var record = _scratch[i];
                results.Add(new ContainerCandidate(
                    record.Store,
                    record.ContainerId,
                    record.Kind,
                    record.Owner,
                    record.Position.DistanceTo(center)));
            }

            return results.Count;
        }

        public ItemStoreSet SetFor(
            int baseId,
            IItemStore unitBag,
            float radiusM,
            List<IItemStore> buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            buffer.Clear();
            if (unitBag != null)
            {
                buffer.Add(unitBag);
            }

            _registry.CopyForBase(baseId, radiusM, _scratch);
            for (var i = 0; i < _scratch.Count; i++)
            {
                var store = _scratch[i].Store;
                if (store != null && !ReferenceEquals(store, unitBag))
                {
                    buffer.Add(store);
                }
            }

            return new ItemStoreSet(buffer);
        }
    }
}
