using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public static class ItemStoreOps
    {
        private const string CashDefId = "currency_cash";

        public static int ConfiscateStolen(IItemStore from, IItemStore locker)
        {
            if (from == null || locker == null)
            {
                return 0;
            }

            var stacks = new List<StolenStack>();
            CollectStolen(from, stacks);
            if (stacks.Count == 0)
            {
                return 0;
            }

            var journal = new ItemTransactionJournal();
            journal.Snapshot(from);
            journal.Snapshot(locker);
            var taken = new List<ItemInstance>();
            var moved = 0;
            for (var i = 0; i < stacks.Count; i++)
            {
                taken.Clear();
                var stack = stacks[i];
                if (!from.TryRemoveInstance(stack.InstanceId, stack.Quantity, taken))
                {
                    journal.Rewind();
                    return 0;
                }

                if (!MoveTaken(taken, locker, ref moved))
                {
                    journal.Rewind();
                    return 0;
                }
            }

            return moved;
        }

        private static void CollectStolen(IItemStore from, List<StolenStack> stacks)
        {
            var contents = from.Contents;
            if (contents == null)
            {
                return;
            }

            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                if (item.StolenFromOwnerKey == 0L ||
                    string.Equals(item.DefId, CashDefId, StringComparison.Ordinal))
                {
                    continue;
                }

                var visible = VisibleOf(from, item);
                if (visible > 0)
                {
                    stacks.Add(new StolenStack
                    {
                        InstanceId = item.InstanceId,
                        Quantity = visible
                    });
                }
            }
        }

        private static bool MoveTaken(
            List<ItemInstance> taken,
            IItemStore locker,
            ref int moved)
        {
            for (var i = 0; i < taken.Count; i++)
            {
                var item = taken[i];
                item.Flags |= ItemFlags.Confiscated;
                if (!locker.TryAdd(item, out var stored))
                {
                    return false;
                }

                if (stored != null)
                {
                    stored.Flags |= ItemFlags.Confiscated;
                }

                moved++;
            }

            return true;
        }

        private static int VisibleOf(IItemStore store, ItemInstance item)
        {
            if (store is ItemContainer container)
            {
                return container.VisibleQuantity(item);
            }

            return item.Quantity;
        }

        private struct StolenStack
        {
            public long InstanceId;
            public int Quantity;
        }
    }
}
