using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    internal class DelegatingStore : IItemStore
    {
        protected readonly ItemContainer Inner;

        public DelegatingStore(ItemContainer inner)
        {
            Inner = inner;
        }

        public string StoreId { get { return Inner.StoreId; } }
        public ItemOwner Owner { get { return Inner.Owner; } }
        public int Version { get { return Inner.Version; } }

        public long ReservationViewOwnerKey
        {
            get { return Inner.ReservationViewOwnerKey; }
            set { Inner.ReservationViewOwnerKey = value; }
        }

        public int Count(string defId) { return Inner.Count(defId); }
        public int Count(in ItemStackKey key) { return Inner.Count(key); }
        public int CountTag(string tag) { return Inner.CountTag(tag); }
        public int CountStolen(string defId) { return Inner.CountStolen(defId); }

        public virtual bool CanAdd(in ItemStackKey key, int qty)
        {
            return Inner.CanAdd(key, qty);
        }

        public virtual bool TryAdd(in ItemStackKey key, int qty)
        {
            return Inner.TryAdd(key, qty);
        }

        public virtual bool CanAdd(string defId, int quantity)
        {
            return Inner.CanAdd(defId, quantity);
        }

        public virtual bool CanAdd(ItemInstance instance, int quantity)
        {
            return Inner.CanAdd(instance, quantity);
        }

        public virtual bool TryAdd(ItemInstance instance, out ItemInstance stored)
        {
            return Inner.TryAdd(instance, out stored);
        }

        public virtual bool TryAdd(
            string defId,
            int quantity,
            ItemQuality quality = ItemQuality.Common,
            long stolenFromOwnerKey = 0L)
        {
            return Inner.TryAdd(defId, quantity, quality, stolenFromOwnerKey);
        }

        public bool TryRemove(in ItemStackKey key, int qty, List<ItemInstance> taken)
        {
            return Inner.TryRemove(key, qty, taken);
        }

        public bool TryRemove(string defId, int quantity, List<ItemInstance> taken)
        {
            return Inner.TryRemove(defId, quantity, taken);
        }

        public bool TryRemoveTag(string tag, int quantity, List<ItemInstance> taken)
        {
            return Inner.TryRemoveTag(tag, quantity, taken);
        }

        public bool TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken)
        {
            return Inner.TryRemoveInstance(instanceId, quantity, taken);
        }

        public bool TryReserve(
            in ItemStackKey key,
            long instanceId,
            int qty,
            long ownerKey,
            out long reservationId)
        {
            return Inner.TryReserve(key, instanceId, qty, ownerKey, out reservationId);
        }

        public bool TryReserve(string defId, int qty, long ownerKey, out long reservationId)
        {
            return Inner.TryReserve(defId, qty, ownerKey, out reservationId);
        }

        public void Release(long reservationId) { Inner.Release(reservationId); }

        public int RemoveAll(List<ItemInstance> taken) { return Inner.RemoveAll(taken); }

        public IReadOnlyList<ItemInstance> Contents { get { return Inner.Contents; } }

        public void CopyInstances(List<ItemInstance> buffer) { Inner.CopyInstances(buffer); }

        public int CopyInstances(ItemInstance[] buffer, int offset)
        {
            return Inner.CopyInstances(buffer, offset);
        }
    }

    internal sealed class FailingStore : DelegatingStore
    {
        private int _failuresLeft;

        public FailingStore(ItemContainer inner, int failures = 1)
            : base(inner)
        {
            _failuresLeft = failures;
        }

        public override bool TryAdd(ItemInstance instance, out ItemInstance stored)
        {
            if (_failuresLeft > 0)
            {
                _failuresLeft--;
                stored = null;
                return false;
            }

            return base.TryAdd(instance, out stored);
        }

        public override bool TryAdd(in ItemStackKey key, int qty)
        {
            if (_failuresLeft > 0)
            {
                _failuresLeft--;
                return false;
            }

            return base.TryAdd(key, qty);
        }
    }

    internal sealed class LossyStore : DelegatingStore
    {
        public LossyStore(ItemContainer inner)
            : base(inner)
        {
        }

        public override bool TryAdd(ItemInstance instance, out ItemInstance stored)
        {
            stored = instance;
            return true;
        }

        public override bool TryAdd(in ItemStackKey key, int qty)
        {
            return true;
        }
    }
}
