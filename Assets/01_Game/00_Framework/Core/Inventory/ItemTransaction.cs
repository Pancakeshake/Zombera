using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed class ItemTransaction
    {
        private readonly List<ItemTransactionLine> _lines = new List<ItemTransactionLine>();
        private readonly IReadOnlyList<ItemTransactionLine> _readOnlyLines;

        public ItemTransaction()
        {
            _readOnlyLines = _lines.AsReadOnly();
        }

        public IReadOnlyList<ItemTransactionLine> Lines { get { return _readOnlyLines; } }

        /// <summary>Empties the line list so one instance can be reused across frames.</summary>
        public void Clear()
        {
            _lines.Clear();
        }

        public ItemTransaction Add(
            IItemStore from,
            IItemStore to,
            in ItemStackKey key,
            int quantity,
            long markStolenFrom = 0L)
        {
            _lines.Add(new ItemTransactionLine(
                from,
                to,
                key,
                0L,
                quantity,
                markStolenFrom,
                false));
            return this;
        }

        public ItemTransaction Add(
            IItemStore from,
            IItemStore to,
            string defId,
            int quantity,
            long markStolenFrom = 0L)
        {
            var key = new ItemStackKey(defId, (byte)ItemQuality.Common, 0L);
            _lines.Add(new ItemTransactionLine(
                from,
                to,
                key,
                0L,
                quantity,
                markStolenFrom,
                true));
            return this;
        }

        public ItemTransaction AddInstance(
            IItemStore from,
            IItemStore to,
            long instanceId,
            int quantity,
            long markStolenFrom = 0L)
        {
            var key = default(ItemStackKey);
            if (from != null && TryFind(from, instanceId, out var item))
            {
                key = new ItemStackKey(item.DefId, (byte)item.Quality, item.StolenFromOwnerKey);
            }

            _lines.Add(new ItemTransactionLine(
                from,
                to,
                key,
                instanceId,
                quantity,
                markStolenFrom,
                false));
            return this;
        }

        private static bool TryFind(IItemStore store, long instanceId, out ItemInstance item)
        {
            var contents = store.Contents;
            if (contents != null)
            {
                for (var i = 0; i < contents.Count; i++)
                {
                    if (contents[i].InstanceId == instanceId)
                    {
                        item = contents[i];
                        return true;
                    }
                }
            }

            item = null;
            return false;
        }
    }
}
