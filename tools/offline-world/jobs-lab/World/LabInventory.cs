// LabInventory.cs — builds the real Inventory core for a scenario: a catalog, weighted stores,
// registered containers, one bag per worker, and the two handler adapters (haul + scavenge).
using System;
using System.Collections.Generic;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.JobsLab.World
{
    internal sealed class LabInventory
    {
        private readonly List<ItemDef> _defs = new();
        private readonly Dictionary<string, ItemContainer> _named = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ContainerRecord> _records = new(StringComparer.Ordinal);
        private readonly Dictionary<string, JobVec2> _positions = new(StringComparer.Ordinal);
        private readonly Dictionary<long, ItemContainer> _bags = new();
        private readonly Dictionary<long, float> _carryKg = new();

        private LabInventory()
        {
        }

        public ItemCatalog Catalog { get; private set; }

        public ItemInstanceIdAllocator Ids { get; private set; }

        public ContainerRegistry Registry { get; private set; }

        public IReadOnlyList<ItemDef> Defs => _defs;

        public static LabInventory Build(ScenarioModel scenario, IReadOnlyList<LabWorker> workers)
        {
            var inventory = new LabInventory();
            inventory.BuildItems(scenario.Inventory);
            inventory.BuildContainers(scenario.Inventory);
            inventory.BuildBags(scenario, workers);
            return inventory;
        }

        public ItemContainer Store(string id) => _named.TryGetValue(id ?? string.Empty, out var store) ? store : null;

        public void RegisterContainer(string id)
        {
            if (_records.TryGetValue(id ?? string.Empty, out var record) && !Registry.TryGet(record.ContainerId, out _))
            {
                Registry.Register(record);
            }
        }

        public void DestroyContainer(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                Registry.Destroy(id, false);
            }
        }

        public bool TryGetStore(string id, out IItemStore store)
        {
            if (_named.TryGetValue(id ?? string.Empty, out var found))
            {
                store = found;
                return true;
            }

            store = null;
            return false;
        }

        public bool TryGetStorePosition(string id, out JobVec2 position) =>
            _positions.TryGetValue(id ?? string.Empty, out position);

        public bool TryGetWorkerBag(long workerId, out IItemStore bag)
        {
            bag = null;
            return _bags.TryGetValue(workerId, out var found) && (bag = found) != null;
        }

        public float FreeKg(long workerId)
        {
            if (!_bags.TryGetValue(workerId, out var bag) || !_carryKg.TryGetValue(workerId, out var carry))
            {
                return 0f;
            }

            var free = carry - bag.UsedWeightKg;
            return free > 0f ? free : 0f;
        }

        public float UnitWeightKg(string defId)
        {
            for (var i = 0; i < _defs.Count; i++)
            {
                if (string.Equals(_defs[i].Id, defId, StringComparison.Ordinal))
                {
                    return _defs[i].WeightKg;
                }
            }

            return 0f;
        }

        public bool TryFindNearestAccepting(
            JobVec2 from,
            string filterTag,
            string defId,
            IItemStore exclude,
            out string storeKey,
            out JobVec2 position)
        {
            storeKey = null;
            position = default;
            var best = float.MaxValue;
            foreach (var pair in _named)
            {
                if (!_positions.TryGetValue(pair.Key, out var candidate) ||
                    ReferenceEquals(pair.Value, exclude) ||
                    !pair.Value.CanAdd(defId, 1))
                {
                    continue;
                }

                var distance = from.DistanceSq(candidate);
                if (distance >= best)
                {
                    continue;
                }

                best = distance;
                storeKey = pair.Key;
                position = candidate;
            }

            return storeKey != null;
        }

        public void CaptureStoreCounts(LabRun run)
        {
            foreach (var pair in _named)
            {
                CaptureStore(run, pair.Key, pair.Value);
            }

            foreach (var pair in _bags)
            {
                CaptureStore(run, "bag:" + pair.Key, pair.Value);
            }

            for (var i = 0; i < _defs.Count; i++)
            {
                var defId = _defs[i].Id;
                var total = 0;
                foreach (var pair in _bags)
                {
                    total += pair.Value.Count(defId);
                }

                run.NoteBagTotal(defId, total);
            }
        }

        private void CaptureStore(LabRun run, string prefix, ItemContainer store)
        {
            for (var i = 0; i < _defs.Count; i++)
            {
                var def = _defs[i];
                run.NoteStore(prefix + ":" + def.Id, store.Count(def.Id));
            }
        }

        private void BuildItems(InventorySpec spec)
        {
            var items = spec != null ? spec.Items : new List<ItemSpec>();
            var defs = new List<ItemDef>(items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                var tags = new[] { string.IsNullOrEmpty(item.Tag) ? "Materials" : item.Tag };
                var def = new ItemDef(
                    item.Id,
                    item.Id,
                    ItemCategory.Material,
                    tags,
                    item.WeightKg,
                    1f,
                    item.Stackable,
                    item.MaxStack,
                    0,
                    0,
                    1,
                    string.Empty,
                    string.Empty,
                    0f,
                    EquipSlotHint.None);
                defs.Add(def);
                _defs.Add(def);
            }

            Catalog = new ItemCatalog(defs);
            Ids = new ItemInstanceIdAllocator();
            Registry = new ContainerRegistry();
        }

        private void BuildContainers(InventorySpec spec)
        {
            if (spec == null)
            {
                return;
            }

            for (var i = 0; i < spec.Stores.Count; i++)
            {
                var storeSpec = spec.Stores[i];
                var store = NewContainer(storeSpec.Id, storeSpec.CapacityKg, storeSpec.Items);
                _named[storeSpec.Id] = store;
                _positions[storeSpec.Id] = new JobVec2(storeSpec.X, storeSpec.Z);
            }

            for (var i = 0; i < spec.Containers.Count; i++)
            {
                var containerSpec = spec.Containers[i];
                var store = NewContainer(containerSpec.Id, containerSpec.CapacityKg, containerSpec.Items);
                _named[containerSpec.Id] = store;
                _positions[containerSpec.Id] = new JobVec2(containerSpec.X, containerSpec.Z);
                var kind = Enum.TryParse<ContainerKind>(containerSpec.Kind, true, out var parsed)
                    ? parsed
                    : ContainerKind.Crate;
                var record = new ContainerRecord(
                    containerSpec.Id,
                    kind,
                    ItemOwner.Player,
                    new WorldPoint(containerSpec.X, 0f, containerSpec.Z),
                    0,
                    store,
                    string.Empty,
                    string.Empty,
                    string.Empty,
                    1u);
                _records[containerSpec.Id] = record;
                if (containerSpec.Registered)
                {
                    Registry.Register(record);
                }
            }
        }

        private void BuildBags(ScenarioModel scenario, IReadOnlyList<LabWorker> workers)
        {
            for (var i = 0; i < workers.Count; i++)
            {
                var worker = workers[i];
                var carry = MathF.Max(1f, CarryKgOf(scenario, worker.Name));
                _bags[worker.WorkerId] = new ItemContainer(
                    "bag:" + worker.Name,
                    ItemOwner.Player,
                    new WeightCapacity(() => carry),
                    Ids,
                    Catalog);
                _carryKg[worker.WorkerId] = carry;
            }
        }

        private static float CarryKgOf(ScenarioModel scenario, string workerName)
        {
            for (var i = 0; i < scenario.Workers.Count; i++)
            {
                if (string.Equals(scenario.Workers[i].Name, workerName, StringComparison.Ordinal))
                {
                    return scenario.Workers[i].CarryKg;
                }
            }

            return 45f;
        }

        private ItemContainer NewContainer(string id, float capacityKg, List<StackSpec> items)
        {
            var store = new ItemContainer(
                id,
                ItemOwner.Player,
                new WeightCapacity(() => capacityKg),
                Ids,
                Catalog);
            if (items == null)
            {
                return store;
            }

            for (var i = 0; i < items.Count; i++)
            {
                var stack = items[i];
                if (stack != null && stack.Quantity > 0 && store.TryAdd(stack.DefId, stack.Quantity))
                {
                    continue;
                }

                throw new InvalidOperationException("lab inventory could not add " + stack?.DefId + " to " + id);
            }

            return store;
        }
    }

    internal sealed class LabHaulStoreResolver : IHaulStoreResolver
    {
        private readonly LabInventory _inventory;

        public LabHaulStoreResolver(LabInventory inventory)
        {
            _inventory = inventory;
        }

        public bool TryGetStore(string storeKey, out IItemStore store) => _inventory.TryGetStore(storeKey, out store);

        public bool TryGetStorePosition(string storeKey, out JobVec2 position) =>
            _inventory.TryGetStorePosition(storeKey, out position);

        public bool TryGetWorkerBag(long workerId, out IItemStore bag) => _inventory.TryGetWorkerBag(workerId, out bag);

        public float FreeKg(long workerId) => _inventory.FreeKg(workerId);

        public float UnitWeightKg(string defId) => _inventory.UnitWeightKg(defId);

        public bool TryFindNearestAccepting(
            JobVec2 from,
            string filterTag,
            string defId,
            IItemStore excludeStore,
            out string storeKey,
            out JobVec2 position) =>
            _inventory.TryFindNearestAccepting(from, filterTag, defId, excludeStore, out storeKey, out position);
    }

    internal sealed class LabScavengeSource : IScavengeSearchSource
    {
        private readonly LabInventory _inventory;
        private readonly ContainerKindCatalog _kinds = ContainerKindCatalog.CreateDefault();
        private readonly ItemFactory _factory;

        public LabScavengeSource(LabInventory inventory)
        {
            _inventory = inventory;
            _factory = new ItemFactory(inventory.Catalog, inventory.Ids);
        }

        public ContainerSearch CreateSearch() =>
            new ContainerSearch(_inventory.Registry, _kinds, null, _factory, null, null, null);

        public float BaseSearchSeconds(string containerId)
        {
            return _inventory.Registry.TryGet(containerId, out var record) &&
                   _kinds.TryGet(record.Kind, out var kind)
                ? kind.BaseSearchSeconds
                : 0f;
        }

        public int UnitIdOf(long workerId) => (int)workerId;

        public bool TryGetStore(string containerId, out IItemStore store) =>
            _inventory.TryGetStore(containerId, out store);

        public bool TryGetWorkerBag(long workerId, out IItemStore bag) =>
            _inventory.TryGetWorkerBag(workerId, out bag);
    }
}
