using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed partial class ItemContainer
    {
        private enum MatchMode : byte
        {
            Key = 0,
            Def = 1,
            Tag = 2,
            Instance = 3
        }

        public bool TryRemove(in ItemStackKey key, int qty, List<ItemInstance> takenOrNull)
        {
            if (qty <= 0 || Count(key) < qty)
            {
                return false;
            }

            var remaining = RemoveMatching(MatchMode.Key, key, null, 0L, qty, takenOrNull);
            if (remaining > 0)
            {
                return false;
            }

            AfterMutation();
            return true;
        }

        public bool TryRemove(string defId, int quantity, List<ItemInstance> taken)
        {
            if (quantity <= 0 || string.IsNullOrEmpty(defId) || Count(defId) < quantity)
            {
                return false;
            }

            var remaining = RemoveMatching(MatchMode.Def, default, defId, 0L, quantity, taken);
            if (remaining > 0)
            {
                return false;
            }

            AfterMutation();
            return true;
        }

        public bool TryRemoveTag(string tag, int quantity, List<ItemInstance> taken)
        {
            if (quantity <= 0 || string.IsNullOrEmpty(tag) || CountTag(tag) < quantity)
            {
                return false;
            }

            var remaining = RemoveMatching(MatchMode.Tag, default, tag, 0L, quantity, taken);
            if (remaining > 0)
            {
                return false;
            }

            AfterMutation();
            return true;
        }

        public bool TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken)
        {
            if (quantity <= 0 || !TryGetItem(instanceId, out var item))
            {
                return false;
            }

            if (VisibleQuantity(item) < quantity)
            {
                return false;
            }

            var remaining = RemoveMatching(
                MatchMode.Instance,
                default,
                null,
                instanceId,
                quantity,
                taken);
            if (remaining > 0)
            {
                return false;
            }

            AfterMutation();
            return true;
        }

        public int RemoveAll(List<ItemInstance> taken)
        {
            var count = _items.Count;
            if (count == 0 && _reservations.Count == 0)
            {
                return 0;
            }

            if (taken != null)
            {
                for (var i = 0; i < _items.Count; i++)
                {
                    taken.Add(_items[i]);
                }
            }

            _items.Clear();
            _reservations.Clear();
            AfterMutation();
            return count;
        }

        private int RemoveMatching(
            MatchMode mode,
            in ItemStackKey key,
            string text,
            long instanceId,
            int qty,
            List<ItemInstance> taken)
        {
            var remaining = qty;
            var index = 0;
            while (index < _items.Count && remaining > 0)
            {
                var item = _items[index];
                if (!MatchesMode(mode, item, key, text, instanceId))
                {
                    index++;
                    continue;
                }

                var visible = VisibleQuantity(item);
                if (visible <= 0)
                {
                    index++;
                    continue;
                }

                var take = Math.Min(visible, remaining);
                var removedStack = RemoveFromStack(index, take, taken);
                if (!removedStack)
                {
                    index++;
                }

                remaining -= take;
            }

            return remaining;
        }

        private bool MatchesMode(
            MatchMode mode,
            ItemInstance item,
            in ItemStackKey key,
            string text,
            long instanceId)
        {
            switch (mode)
            {
                case MatchMode.Key:
                    return Matches(item, key);
                case MatchMode.Def:
                    return string.Equals(item.DefId, text, StringComparison.Ordinal);
                case MatchMode.Tag:
                    return _catalog.TryGet(item.DefId, out var def) && def.HasTag(text);
                case MatchMode.Instance:
                    return item.InstanceId == instanceId;
                default:
                    return false;
            }
        }

        private bool RemoveFromStack(int index, int take, List<ItemInstance> taken)
        {
            var item = _items[index];
            ConsumeReservations(item.InstanceId, take, _reservationViewOwnerKey);
            if (take >= item.Quantity)
            {
                _items.RemoveAt(index);
                if (taken != null)
                {
                    taken.Add(item);
                }

                return true;
            }

            item.Quantity -= take;
            if (taken != null)
            {
                taken.Add(CreateSplit(item, take));
            }

            return false;
        }

        private ItemInstance CreateSplit(ItemInstance item, int quantity)
        {
            return new ItemInstance(
                _ids.Allocate(),
                item.DefId,
                quantity,
                item.Quality,
                item.Condition,
                item.MaxCondition)
            {
                LoadedRounds = item.LoadedRounds,
                StolenFromOwnerKey = item.StolenFromOwnerKey,
                Flags = item.Flags
            };
        }
    }
}
