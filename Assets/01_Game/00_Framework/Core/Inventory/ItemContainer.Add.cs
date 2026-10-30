using System;

namespace Zombera.Inventory
{
    public sealed partial class ItemContainer
    {
        public bool TryAdd(in ItemStackKey key, int qty)
        {
            if (!CanAddCore(key, qty, out _))
            {
                return false;
            }

            var def = _catalog.Get(key.DefId);
            var stolen = NormalizeStolen(def, key.StolenFromOwnerKey);
            if (!def.Stackable)
            {
                _items.Add(NewInstance(def.Id, 1, (ItemQuality)key.Quality, stolen));
                AfterMutation();
                return true;
            }

            var effectiveKey = new ItemStackKey(def.Id, key.Quality, stolen);
            var remaining = qty;
            while (remaining > 0)
            {
                var index = FindStackIndexWithSpace(def, effectiveKey);
                if (index >= 0)
                {
                    var stack = _items[index];
                    var add = Math.Min(def.MaxStack - stack.Quantity, remaining);
                    stack.Quantity += add;
                    remaining -= add;
                    continue;
                }

                var chunk = Math.Min(remaining, def.MaxStack);
                _items.Add(NewInstance(def.Id, chunk, (ItemQuality)key.Quality, stolen));
                remaining -= chunk;
            }

            AfterMutation();
            return true;
        }

        public bool TryAdd(ItemInstance instance, out ItemInstance stored)
        {
            stored = null;
            if (instance == null || instance.Quantity <= 0)
            {
                return false;
            }

            if (!_catalog.TryGet(instance.DefId, out var def))
            {
                return false;
            }

            var stolen = NormalizeStolen(def, instance.StolenFromOwnerKey);
            if (!def.Stackable)
            {
                return TryAddSingle(instance, def, stolen, out stored);
            }

            var key = new ItemStackKey(def.Id, (byte)instance.Quality, stolen);
            if (!CanAddCore(key, instance.Quantity, out _))
            {
                return false;
            }

            var remaining = instance.Quantity;
            var merged = 0;
            while (remaining > 0)
            {
                var index = FindStackIndexWithSpace(def, key);
                if (index < 0)
                {
                    break;
                }

                var stack = _items[index];
                var add = Math.Min(def.MaxStack - stack.Quantity, remaining);
                stack.Quantity += add;
                remaining -= add;
                merged += add;
                if (stored == null)
                {
                    stored = stack;
                }
            }

            if (remaining > 0)
            {
                AddRemainder(instance, def, stolen, remaining, ref stored);
            }
            else if (merged > 0)
            {
                instance.Quantity = 0;
            }

            AfterMutation();
            return true;
        }

        public bool TryAdd(
            string defId,
            int quantity,
            ItemQuality quality = ItemQuality.Common,
            long stolenFromOwnerKey = 0L)
        {
            return TryAdd(new ItemStackKey(defId, (byte)quality, stolenFromOwnerKey), quantity);
        }

        private bool TryAddSingle(
            ItemInstance instance,
            ItemDef def,
            long stolen,
            out ItemInstance stored)
        {
            stored = null;
            if (instance.Quantity != 1)
            {
                return false;
            }

            var key = new ItemStackKey(def.Id, (byte)instance.Quality, stolen);
            if (!CanAddCore(key, 1, out _))
            {
                return false;
            }

            instance.StolenFromOwnerKey = stolen;
            _items.Add(instance);
            stored = instance;
            AfterMutation();
            return true;
        }

        private void AddRemainder(
            ItemInstance instance,
            ItemDef def,
            long stolen,
            int remaining,
            ref ItemInstance stored)
        {
            var chunk = Math.Min(remaining, def.MaxStack);
            instance.Quantity = chunk;
            instance.StolenFromOwnerKey = stolen;
            _items.Add(instance);
            if (stored == null)
            {
                stored = instance;
            }

            remaining -= chunk;
            while (remaining > 0)
            {
                var extraChunk = Math.Min(remaining, def.MaxStack);
                var extra = NewInstance(def.Id, extraChunk, instance.Quality, stolen);
                extra.LoadedRounds = instance.LoadedRounds;
                extra.Flags = instance.Flags;
                _items.Add(extra);
                remaining -= extraChunk;
            }
        }

        private int FindStackIndexWithSpace(ItemDef def, in ItemStackKey key)
        {
            for (var i = 0; i < _items.Count; i++)
            {
                var item = _items[i];
                if (item.Quantity >= def.MaxStack)
                {
                    continue;
                }

                if (Matches(item, key))
                {
                    return i;
                }
            }

            return -1;
        }

        private ItemInstance NewInstance(
            string defId,
            int quantity,
            ItemQuality quality,
            long stolen)
        {
            return new ItemInstance(_ids.Allocate(), defId, quantity, quality, 1f, 1f)
            {
                StolenFromOwnerKey = stolen
            };
        }

        private static long NormalizeStolen(ItemDef def, long stolen)
        {
            if (def != null && def.Category == ItemCategory.Currency)
            {
                return 0L;
            }

            return stolen;
        }
    }
}

