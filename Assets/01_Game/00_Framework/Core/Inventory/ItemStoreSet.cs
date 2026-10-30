using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed partial class ItemStoreSet
    {
        private readonly IReadOnlyList<IItemStore> _stores;

        public ItemStoreSet(IEnumerable<IItemStore> stores)
        {
            if (stores == null)
            {
                _stores = Array.Empty<IItemStore>();
                return;
            }

            var list = new List<IItemStore>();
            foreach (var store in stores)
            {
                if (store != null)
                {
                    list.Add(store);
                }
            }

            _stores = list;
        }

        public IReadOnlyList<IItemStore> Stores { get { return _stores; } }

        public int Count(string defId)
        {
            var total = 0;
            for (var i = 0; i < _stores.Count; i++)
            {
                total += _stores[i].Count(defId);
            }

            return total;
        }

        public int CountTag(string tag)
        {
            var total = 0;
            for (var i = 0; i < _stores.Count; i++)
            {
                total += _stores[i].CountTag(tag);
            }

            return total;
        }

        public bool CanTake(string defId, int quantity)
        {
            return quantity > 0 && !string.IsNullOrEmpty(defId) && Count(defId) >= quantity;
        }

        public bool CanTake(ItemRequest request)
        {
            if (!request.IsValid)
            {
                return false;
            }

            return request.IsTag
                ? CountTag(request.Tag) >= request.Quantity
                : Count(request.DefId) >= request.Quantity;
        }

        public bool TryTake(string defId, int quantity, List<ItemInstance> taken)
        {
            var requests = new ItemRequest[1];
            requests[0] = new ItemRequest(defId, quantity);
            return TryTakeAll(requests, taken);
        }

        public bool TryAdd(
            string defId,
            int quantity,
            ItemQuality quality = ItemQuality.Common,
            long stolenFromOwnerKey = 0L)
        {
            if (quantity <= 0 || string.IsNullOrEmpty(defId))
            {
                return false;
            }

            var key = new ItemStackKey(defId, (byte)quality, stolenFromOwnerKey);
            for (var i = 0; i < _stores.Count; i++)
            {
                if (_stores[i].TryAdd(key, quantity))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
