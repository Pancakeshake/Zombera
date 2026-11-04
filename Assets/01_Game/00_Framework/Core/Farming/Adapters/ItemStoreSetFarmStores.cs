// IFarmStores over the real ItemStoreSet; the Unity host builds one per job set and passes it to the handlers.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Farming
{
    public sealed class ItemStoreSetFarmStores : IFarmStores
    {
        private readonly ItemStoreSet _stores;
        private readonly Func<string, bool> _isKnownItem;
        private readonly List<ItemInstance> _taken = new List<ItemInstance>();

        /// <param name="isKnownItem">
        ///     Resolves an id against the host item registry. Zombera.Core cannot see InventoryRuntime,
        ///     so the world-side bridge injects that lookup and this adapter stays engine-free.
        /// </param>
        public ItemStoreSetFarmStores(ItemStoreSet stores, Func<string, bool> isKnownItem = null)
        {
            _stores = stores ?? throw new ArgumentNullException(nameof(stores));
            _isKnownItem = isKnownItem;
        }

        public bool TryTake(string itemId, int qty)
        {
            if (qty <= 0 || string.IsNullOrEmpty(itemId))
            {
                return false;
            }

            if (!_stores.CanTake(itemId, qty))
            {
                return false;
            }

            _taken.Clear();
            return _stores.TryTake(itemId, qty, _taken);
        }

        public bool CanTake(string itemId, int qty)
        {
            return _stores.CanTake(itemId, qty);
        }

        public bool TryAdd(string itemId, int qty)
        {
            return _stores.TryAdd(itemId, qty);
        }

        public int Count(string itemId)
        {
            return _stores.Count(itemId);
        }

        public bool IsKnownItem(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
            {
                return false;
            }

            if (_isKnownItem != null)
            {
                return _isKnownItem(itemId);
            }

            // No injected registry: ask the catalog each container already resolves ids against.
            var stores = _stores.Stores;
            for (var i = 0; i < stores.Count; i++)
            {
                if (stores[i] is ItemContainer container && container.Catalog.TryGet(itemId, out _))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
