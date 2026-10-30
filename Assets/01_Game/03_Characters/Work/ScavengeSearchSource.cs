// Gameplay adapter for the scavenge handler: builds Inventory ContainerSearch instances over the live
// registry/catalog/factory and resolves the worker's bag. ContainerSearch owns the timer, noise and
// lazy loot roll; this adapter only supplies Inventory's dependencies from the running tree.
using System;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;
using Zombera.Jobs.Handlers;

namespace Zombera.Characters.Work
{
    public sealed class ScavengeSearchSource : IScavengeSearchSource
    {
        private readonly WorkManager _host;
        private readonly ContainerKindCatalog _kinds = ContainerKindCatalog.CreateDefault();

        public ScavengeSearchSource(WorkManager host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
        }

        // No loot tables are wired in this tree, so ContainerLootGenerator falls back to an empty table
        // and containers keep whatever contents Inventory's own generator gave them.
        public ContainerSearch CreateSearch()
        {
            return new ContainerSearch(
                InventoryRuntime.Registry,
                _kinds,
                null,
                InventoryRuntime.Factory,
                null,
                null,
                null);
        }

        public float BaseSearchSeconds(string containerId)
        {
            if (string.IsNullOrEmpty(containerId) ||
                !InventoryRuntime.Registry.TryGet(containerId, out var record) ||
                !_kinds.TryGet(record.Kind, out var kind))
            {
                return 0f;
            }

            return kind.BaseSearchSeconds;
        }

        public int UnitIdOf(long workerId)
        {
            if (_host.TryGetWorkerUnit(workerId, out var unit) && unit != null)
            {
                return unit.GetInstanceID();
            }

            return unchecked((int)workerId);
        }

        public bool TryGetStore(string containerId, out IItemStore store)
        {
            store = null;
            return !string.IsNullOrEmpty(containerId) &&
                   InventoryRuntime.Registry.TryGet(containerId, out var record) &&
                   (store = record.Store) != null;
        }

        public bool TryGetWorkerBag(long workerId, out IItemStore bag)
        {
            bag = null;
            return _host.TryGetWorkerUnit(workerId, out var unit) && UnitItemStores.TryGet(unit, out bag);
        }
    }
}
