// Gameplay adapter for the haul handler: Inventory's container registry by key, UnitItemStores for
// the worker's bag, UnitInventory's CarryCapacity limit for free kg, and ContainerQuery for the
// nearest accepting store. Every query reuses its buffers, so a Tick does not allocate.
using System;
using System.Collections.Generic;
using Zombera.Inventory;
using Zombera.Inventory.Runtime;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed class HaulStoreResolver : IHaulStoreResolver
    {
        private const float NearestStoreRadiusM = 60f;

        private readonly WorkManager _host;
        private readonly ContainerKindCatalog _kinds = ContainerKindCatalog.CreateDefault();
        private readonly List<ContainerCandidate> _candidates = new(16);
        private readonly List<ContainerRecord> _scratch = new(16);
        private readonly Dictionary<long, EquipmentSystem> _equipment = new();
        private readonly Func<ContainerCandidate, bool> _acceptFilter;

        private string _filterTag;
        private string _defId;
        private IItemStore _exclude;

        public HaulStoreResolver(WorkManager host)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _acceptFilter = Accepts;
        }

        public bool TryGetStore(string storeKey, out IItemStore store)
        {
            store = null;
            return !string.IsNullOrEmpty(storeKey) &&
                   InventoryRuntime.Registry.TryGet(storeKey, out var record) &&
                   (store = record.Store) != null;
        }

        public bool TryGetStorePosition(string storeKey, out JobVec2 position)
        {
            position = default;
            if (!InventoryRuntime.Registry.TryGet(storeKey, out var record))
            {
                return false;
            }

            position = new JobVec2(record.Position.X, record.Position.Z);
            return true;
        }

        public bool TryGetWorkerBag(long workerId, out IItemStore bag)
        {
            bag = null;
            return _host.TryGetWorkerUnit(workerId, out var unit) && UnitItemStores.TryGet(unit, out bag);
        }

        public float FreeKg(long workerId)
        {
            if (!_host.TryGetWorkerUnit(workerId, out var unit) || unit.Inventory == null || unit.Stats == null)
            {
                return 0f;
            }

            var equipment = EquipmentOf(workerId, unit);
            var bonus = equipment != null ? equipment.CarryBonusKg : 0f;
            var context = new CarryContext(unit.Stats.Strength, bonus, unit.Inventory.CurrentWeight);
            return CarryCapacity.FreeKg(in context);
        }

        private EquipmentSystem EquipmentOf(long workerId, Unit unit)
        {
            if (_equipment.TryGetValue(workerId, out var cached) && cached != null)
            {
                return cached;
            }

            cached = unit.GetComponent<EquipmentSystem>();
            _equipment[workerId] = cached;
            return cached;
        }

        public float UnitWeightKg(string defId)
        {
            return !string.IsNullOrEmpty(defId) && InventoryRuntime.TryGetDef(defId, out var def) ? def.WeightKg : 0f;
        }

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
            _filterTag = filterTag;
            _defId = defId;
            _exclude = excludeStore;

            var found = ContainerQuery.StoresNear(
                InventoryRuntime.Registry,
                new WorldPoint(from.X, 0f, from.Z),
                NearestStoreRadiusM,
                _acceptFilter,
                _candidates,
                _scratch);
            if (found <= 0)
            {
                return false;
            }

            storeKey = _candidates[0].ContainerId;
            InventoryRuntime.Registry.TryGet(storeKey, out var record);
            position = new JobVec2(record.Position.X, record.Position.Z);
            return true;
        }

        private bool Accepts(ContainerCandidate candidate)
        {
            if (candidate.Store == null || ReferenceEquals(candidate.Store, _exclude))
            {
                return false;
            }

            if (string.IsNullOrEmpty(_defId) || !candidate.Store.CanAdd(_defId, 1))
            {
                return false;
            }

            return string.IsNullOrEmpty(_filterTag) || KindHasTag(candidate.Kind, _filterTag);
        }

        private bool KindHasTag(ContainerKind kind, string tag)
        {
            if (!_kinds.TryGet(kind, out var def))
            {
                return false;
            }

            for (var i = 0; i < def.FilterTags.Count; i++)
            {
                if (string.Equals(def.FilterTags[i], tag, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
