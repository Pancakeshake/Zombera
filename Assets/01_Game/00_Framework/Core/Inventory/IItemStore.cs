using System.Collections.Generic;

namespace Zombera.Inventory
{
    public interface IItemStore
    {
        string StoreId { get; }
        ItemOwner Owner { get; }
        int Version { get; }
        long ReservationViewOwnerKey { get; set; }

        int Count(string defId);
        int Count(in ItemStackKey key);
        int CountTag(string tag);
        int CountStolen(string defId);

        bool CanAdd(in ItemStackKey key, int qty);
        bool TryAdd(in ItemStackKey key, int qty);
        bool CanAdd(string defId, int quantity);
        bool CanAdd(ItemInstance instance, int quantity);
        bool TryAdd(ItemInstance instance, out ItemInstance stored);
        bool TryAdd(
            string defId,
            int quantity,
            ItemQuality quality = ItemQuality.Common,
            long stolenFromOwnerKey = 0);

        bool TryRemove(in ItemStackKey key, int qty, List<ItemInstance> takenOrNull);
        bool TryRemove(string defId, int quantity, List<ItemInstance> taken);
        bool TryRemoveTag(string tag, int quantity, List<ItemInstance> taken);
        bool TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken);

        bool TryReserve(
            in ItemStackKey key,
            long instanceId,
            int qty,
            long ownerKey,
            out long reservationId);
        /// <summary>
        /// Reserves qty units of defId across every stack key, clean stacks first; all-or-nothing.
        /// Stores that cannot reserve by def id (data-only ledgers) keep this default and return false.
        /// </summary>
        bool TryReserve(string defId, int qty, long ownerKey, out long reservationId)
        {
            reservationId = 0L;
            return false;
        }

        void Release(long reservationId);

        int RemoveAll(List<ItemInstance> taken);
        IReadOnlyList<ItemInstance> Contents { get; }
        void CopyInstances(List<ItemInstance> buffer);
        int CopyInstances(ItemInstance[] buffer, int offset);
    }
}
