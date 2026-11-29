// C2a: Crafting consumes Inventory's ItemStoreSet through the ICraftStores seam (PLAN.md §3/§13).
// Inventory owns item state; this adapter only maps requests/tiers and keeps reusable buffers.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Crafting
{
    /// <summary>
    /// Bag-first adapter over a real <see cref="ItemStoreSet"/>. <see cref="TryTakeAll"/> is the set's
    /// atomic take (journal rollback on failure); <see cref="TryAdd"/> lands in the first store that
    /// accepts the whole quantity, so a failed call leaves every store unchanged.
    /// </summary>
    public sealed class InventoryCraftStores : ICraftStores, IItemInstances
    {
        private readonly List<ItemRequest> _requests = new List<ItemRequest>(8);
        private readonly List<ItemInstance> _taken = new List<ItemInstance>(8);
        private readonly List<ItemInstance> _instanceTaken = new List<ItemInstance>(2);
        private readonly IReadOnlyList<ItemInstance> _lastTaken;
        private ItemStoreSet _stores;

        public InventoryCraftStores(ItemStoreSet stores)
        {
            _stores = stores ?? throw new ArgumentNullException(nameof(stores));
            _lastTaken = _taken.AsReadOnly();
        }

        /// <summary>
        /// The actual instances removed by the most recent successful <see cref="TryTakeAll"/> (real
        /// references, so Condition/MaxCondition are readable). The core still only sees
        /// <see cref="TakenItem"/>; this exists for a later salvage/repair adapter.
        /// </summary>
        public IReadOnlyList<ItemInstance> LastTaken
        {
            get { return _lastTaken; }
        }

        /// <summary>Reuses this adapter against another set without allocating a new instance.</summary>
        public void Rebind(ItemStoreSet stores)
        {
            _stores = stores ?? throw new ArgumentNullException(nameof(stores));
            _requests.Clear();
            _taken.Clear();
            _instanceTaken.Clear();
        }

        /// <summary>Reads one instance by its durable id; used by repair and by the table's cap lookup.</summary>
        public bool TryGetInstance(long instanceId, out ItemInstanceState instance)
        {
            instance = default;
            var stores = _stores.Stores;
            for (var i = 0; i < stores.Count; i++)
            {
                var store = stores[i];
                if (store == null || store.Contents == null)
                {
                    continue;
                }

                for (var j = 0; j < store.Contents.Count; j++)
                {
                    var item = store.Contents[j];
                    if (item != null && item.InstanceId == instanceId)
                    {
                        instance = Describe(item, store);
                        return true;
                    }
                }
            }

            return false;
        }

        public bool TryFindInstance(string defId, out ItemInstanceState instance)
        {
            instance = default;
            if (string.IsNullOrEmpty(defId))
            {
                return false;
            }

            var stores = _stores.Stores;
            for (var i = 0; i < stores.Count; i++)
            {
                var store = stores[i];
                if (store == null || store.Contents == null)
                {
                    continue;
                }

                for (var j = 0; j < store.Contents.Count; j++)
                {
                    var item = store.Contents[j];
                    if (item != null && item.Quantity > 0 &&
                        string.Equals(item.DefId, defId, StringComparison.Ordinal))
                    {
                        instance = Describe(item, store);
                        return true;
                    }
                }
            }

            return false;
        }

        public bool TryFindInstanceWithTag(string tag, out ItemInstanceState instance)
        {
            instance = default;
            if (string.IsNullOrEmpty(tag))
            {
                return false;
            }

            var stores = _stores.Stores;
            for (var i = 0; i < stores.Count; i++)
            {
                var store = stores[i];
                var container = store as ItemContainer;
                if (container == null || container.Catalog == null || container.Contents == null)
                {
                    continue;
                }

                for (var j = 0; j < container.Contents.Count; j++)
                {
                    var item = container.Contents[j];
                    if (item == null || item.Quantity <= 0 ||
                        !container.Catalog.TryGet(item.DefId, out var def) || !def.HasTag(tag))
                    {
                        continue;
                    }

                    instance = Describe(item, store);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Removes exactly <paramref name="quantity"/> units; the returned state is the split instance.</summary>
        public bool TryTakeInstance(long instanceId, int quantity, out ItemInstanceState taken)
        {
            taken = default;
            if (instanceId <= 0L || quantity <= 0)
            {
                return false;
            }

            ItemInstanceState before;
            if (!TryGetInstance(instanceId, out before) || before.Quantity < quantity)
            {
                return false;
            }

            var stores = _stores.Stores;
            for (var i = 0; i < stores.Count; i++)
            {
                var store = stores[i];
                if (store == null)
                {
                    continue;
                }

                _instanceTaken.Clear();
                if (!store.TryRemoveInstance(instanceId, quantity, _instanceTaken))
                {
                    continue;
                }

                taken = _instanceTaken.Count > 0 ? Describe(_instanceTaken[0], store) : before;
                taken.Quantity = quantity;
                return true;
            }

            return false;
        }

        internal bool TrySalvageInstance(long instanceId, SalvageYield[] yields, int lineCount)
        {
            var journal = new ItemTransactionJournal();
            foreach (var store in _stores.Stores)
                journal.Snapshot(store);

            var committed = false;
            try
            {
                if (!TryTakeInstance(instanceId, 1, out _))
                    return false;

                for (var i = 0; i < lineCount; i++)
                    if (yields[i].Qty > 0 && !TryAdd(yields[i].DefId, yields[i].Qty, 1))
                        return false;

                committed = true;
                return true;
            }
            finally
            {
                if (!committed)
                    journal.Rewind();
            }
        }

        public bool TrySetCondition(long instanceId, float condition, float maxCondition)
        {
            if (instanceId <= 0L)
            {
                return false;
            }

            var stores = _stores.Stores;
            for (var i = 0; i < stores.Count; i++)
            {
                var store = stores[i];
                if (store == null || store.Contents == null)
                {
                    continue;
                }

                for (var j = 0; j < store.Contents.Count; j++)
                {
                    var item = store.Contents[j];
                    if (item == null || item.InstanceId != instanceId)
                    {
                        continue;
                    }

                    item.Condition = condition;
                    item.MaxCondition = maxCondition;
                    return true;
                }
            }

            return false;
        }

        private static ItemInstanceState Describe(ItemInstance item, IItemStore store)
        {
            return new ItemInstanceState
            {
                InstanceId = item.InstanceId,
                DefId = item.DefId,
                Tags = store is ItemContainer container && container.Catalog != null &&
                    container.Catalog.TryGet(item.DefId, out var def) ? def.Tags : null,
                Quantity = item.Quantity,
                Condition = item.Condition,
                MaxCondition = item.MaxCondition,
                QualityTier = QualityTier(item.Quality)
            };
        }

        /// <summary>
        /// Overlap-aware dry run through the set's own journaled planner, so it makes exactly the
        /// decisions the atomic <see cref="TryTakeAll"/> will make (overlapping tag+defId lines
        /// included). This reuses the same request buffer as TryTakeAll; the set rewinds its journal
        /// before returning, leaving counters, versions and reservations unchanged.
        /// </summary>
        public bool CanTakeAll(IReadOnlyList<IngredientLine> lines)
        {
            BuildRequests(lines);
            return _stores.CanTakeAll(_requests);
        }

        public bool TryTakeAll(IReadOnlyList<IngredientLine> lines, List<TakenItem> taken)
        {
            _taken.Clear();
            BuildRequests(lines);
            if (!_stores.TryTakeAll(_requests, _taken))
            {
                return false;
            }

            if (taken != null)
            {
                for (var i = 0; i < _taken.Count; i++)
                {
                    var instance = _taken[i];
                    taken.Add(TakenItem.Create(
                        instance.DefId,
                        instance.Quantity,
                        QualityTier(instance.Quality)));
                }
            }

            return true;
        }

        public bool TryAdd(string defId, int qty, int qualityTier)
        {
            if (qty <= 0 || string.IsNullOrEmpty(defId))
            {
                return false;
            }

            ItemQuality quality;
            if (!TryMapTier(qualityTier, out quality))
            {
                return false;
            }

            return _stores.TryAdd(defId, qty, quality);
        }

        public int Count(string defId)
        {
            return _stores.Count(defId);
        }

        public int CountTag(string tag)
        {
            return _stores.CountTag(tag);
        }

        private void BuildRequests(IReadOnlyList<IngredientLine> lines)
        {
            _requests.Clear();
            if (lines == null)
            {
                return;
            }

            for (var i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                _requests.Add(line.UsesTag
                    ? ItemRequest.ByTag(line.Tag, line.Qty)
                    : new ItemRequest(line.DefId, line.Qty));
            }
        }

        // ItemQuality is Poor=0, Common=1, Good=2, Excellent=3, Masterwork=4 — mapped explicitly
        // rather than cast, so a reordered or extended enum fails visibly here.
        private static int QualityTier(ItemQuality quality)
        {
            switch (quality)
            {
                case ItemQuality.Poor:
                    return 0;
                case ItemQuality.Common:
                    return 1;
                case ItemQuality.Good:
                    return 2;
                case ItemQuality.Excellent:
                    return 3;
                case ItemQuality.Masterwork:
                    return 4;
                default:
                    return 0;
            }
        }

        private static bool TryMapTier(int tier, out ItemQuality quality)
        {
            switch (tier)
            {
                case 0:
                    quality = ItemQuality.Poor;
                    return true;
                case 1:
                    quality = ItemQuality.Common;
                    return true;
                case 2:
                    quality = ItemQuality.Good;
                    return true;
                case 3:
                    quality = ItemQuality.Excellent;
                    return true;
                case 4:
                    quality = ItemQuality.Masterwork;
                    return true;
                default:
                    quality = ItemQuality.Common;
                    return false;
            }
        }
    }
}
