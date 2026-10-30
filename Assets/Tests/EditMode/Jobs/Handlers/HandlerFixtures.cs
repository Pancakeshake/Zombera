// Shared fixtures for the haul/scavenge tests: a real Inventory catalog + weighted containers and the
// fake resolvers the pure handlers read through.
using System;
using System.Collections.Generic;
using Zombera.Inventory;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;
using JobOwnerKind = Zombera.Jobs.OwnerKind;

namespace Zombera.Tests.Jobs
{
    internal static class HandlerFixtures
    {
        public const string Scrap = "scrap_metal";
        public const string Parts = "machine_parts";
        public const string Bandage = "bandage";

        public static ItemCatalog Catalog()
        {
            return new ItemCatalog(new[]
            {
                Def(Scrap, ItemCategory.Material, "Materials", 1f, 999),
                Def(Parts, ItemCategory.Material, "Materials", 2.5f, 999),
                Def(Bandage, ItemCategory.Medical, "medical", 0.1f, 50)
            });
        }

        public static ItemContainer Store(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            string id,
            float capacityKg,
            string defId = null,
            int quantity = 0)
        {
            var store = new ItemContainer(
                id,
                ItemOwner.Player,
                new WeightCapacity(() => capacityKg),
                ids,
                catalog);
            if (!string.IsNullOrEmpty(defId) && quantity > 0)
            {
                Add(store, defId, quantity);
            }

            return store;
        }

        public static void Add(ItemContainer store, string defId, int quantity)
        {
            for (var i = 0; i < quantity; i++)
            {
                if (!store.TryAdd(defId, 1))
                {
                    throw new InvalidOperationException("fixture add failed: " + defId);
                }
            }
        }

        public static JobView View(JobSpec spec, long id = 1L)
        {
            return new JobView(
                new JobId(id),
                JobState.InProgress,
                0f,
                spec.Position,
                spec.Radius,
                spec.TypeId,
                spec.WorkAmount,
                (JobOwnerKind)spec.OwnerKind,
                spec.OwnerId,
                spec.StationId,
                spec.RequiredItems);
        }

        public static JobView HaulView(
            string defId,
            int quantity,
            string sourceKey,
            string destinationKey,
            string filterTag = "",
            long id = 1L)
        {
            var spec = HaulJobArgs.CreateJob(
                defId, quantity, JobVec2.Zero, 1.5f, sourceKey, destinationKey, filterTag, 1, 0);
            return View(spec, id);
        }

        private static ItemDef Def(string id, ItemCategory category, string tag, float weightKg, int maxStack)
        {
            return new ItemDef(
                id,
                id,
                category,
                new[] { tag },
                weightKg,
                1f,
                true,
                maxStack,
                0,
                0,
                1,
                string.Empty,
                string.Empty,
                0f,
                EquipSlotHint.None);
        }
    }

    internal sealed class FakeHaulResolver : IHaulStoreResolver
    {
        public readonly Dictionary<string, IItemStore> Stores = new(StringComparer.Ordinal);
        public readonly Dictionary<string, JobVec2> Positions = new(StringComparer.Ordinal);
        public readonly Dictionary<long, IItemStore> Bags = new();
        public readonly Dictionary<long, float> Free = new();
        public readonly Dictionary<string, float> Weights = new(StringComparer.Ordinal);

        public FakeHaulResolver AddStore(string key, IItemStore store, float x = 0f, float z = 0f)
        {
            Stores[key] = store;
            Positions[key] = new JobVec2(x, z);
            return this;
        }

        public FakeHaulResolver AddWorker(long workerId, IItemStore bag, float freeKg)
        {
            Bags[workerId] = bag;
            Free[workerId] = freeKg;
            return this;
        }

        public FakeHaulResolver AddWeight(string defId, float weightKg)
        {
            Weights[defId] = weightKg;
            return this;
        }

        public bool TryGetStore(string storeKey, out IItemStore store) =>
            Stores.TryGetValue(storeKey ?? string.Empty, out store);

        public bool TryGetStorePosition(string storeKey, out JobVec2 position) =>
            Positions.TryGetValue(storeKey ?? string.Empty, out position);

        public bool TryGetWorkerBag(long workerId, out IItemStore bag) => Bags.TryGetValue(workerId, out bag);

        public float FreeKg(long workerId) => Free.TryGetValue(workerId, out var free) ? free : 0f;

        public float UnitWeightKg(string defId) =>
            Weights.TryGetValue(defId ?? string.Empty, out var weight) ? weight : 0f;

        public bool TryFindNearestAccepting(
            JobVec2 from,
            string filterTag,
            string defId,
            IItemStore excludeStore,
            out string storeKey,
            out JobVec2 position)
        {
            storeKey = null;
            position = default;
            var best = float.MaxValue;
            foreach (var pair in Stores)
            {
                if (excludeStore != null && ReferenceEquals(pair.Value, excludeStore) ||
                    !pair.Value.CanAdd(defId, 1))
                {
                    continue;
                }

                var candidate = Positions[pair.Key];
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
    }

    internal sealed class TestScavengeSource : IScavengeSearchSource
    {
        private readonly ContainerRegistry _registry;
        private readonly ContainerKindCatalog _kinds = ContainerKindCatalog.CreateDefault();
        private readonly ItemCatalog _catalog;
        private readonly ItemInstanceIdAllocator _ids;
        private readonly Dictionary<long, IItemStore> _bags = new();

        public readonly List<ContainerSearch> Created = new();

        public TestScavengeSource(
            ContainerRegistry registry,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids)
        {
            _registry = registry;
            _catalog = catalog;
            _ids = ids;
        }

        public TestScavengeSource AddBag(long workerId, IItemStore bag)
        {
            _bags[workerId] = bag;
            return this;
        }

        public ContainerSearch CreateSearch()
        {
            var search = new ContainerSearch(_registry, _kinds, null, new ItemFactory(_catalog, _ids), null, null, null);
            Created.Add(search);
            return search;
        }

        public int UnitIdOf(long workerId) => (int)workerId;

        public float BaseSearchSeconds(string containerId)
        {
            return _registry.TryGet(containerId, out var record) &&
                   _kinds.TryGet(record.Kind, out var kind)
                ? kind.BaseSearchSeconds
                : 0f;
        }

        public bool TryGetStore(string containerId, out IItemStore store)
        {
            store = null;
            return _registry.TryGet(containerId, out var record) && (store = record.Store) != null;
        }

        public bool TryGetWorkerBag(long workerId, out IItemStore bag) => _bags.TryGetValue(workerId, out bag);
    }
}
