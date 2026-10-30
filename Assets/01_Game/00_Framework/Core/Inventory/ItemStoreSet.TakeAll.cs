using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed partial class ItemStoreSet
    {
        public bool TryTakeAll(IReadOnlyList<ItemRequest> requests, List<ItemInstance> taken)
        {
            if (taken == null)
            {
                taken = new List<ItemInstance>();
            }

            if (requests == null || requests.Count == 0)
            {
                return true;
            }

            var journal = new ItemTransactionJournal();
            if (TryPlan(requests, taken, journal))
            {
                return true;
            }

            journal.Rewind();
            taken.Clear();
            return false;
        }

        /// <summary>
        /// Shared planner/executor for TryTakeAll and CanTakeAll. It applies the plan while
        /// journaling every touched store, so CanTakeAll can rewind it into a dry run and the
        /// two methods necessarily make the same overlap and reservation decisions.
        /// </summary>
        private bool TryPlan(
            IReadOnlyList<ItemRequest> requests,
            List<ItemInstance> taken,
            ItemTransactionJournal journal)
        {
            for (var r = 0; r < requests.Count; r++)
            {
                if (!requests[r].IsValid || !ExecuteRequest(requests[r], taken, journal))
                {
                    return false;
                }
            }

            return true;
        }

        private bool ExecuteRequest(
            ItemRequest request,
            List<ItemInstance> taken,
            ItemTransactionJournal journal)
        {
            var remaining = request.Quantity;
            for (var s = 0; s < _stores.Count && remaining > 0; s++)
            {
                if (!TryTakeFromStore(_stores[s], request, ref remaining, taken, journal))
                {
                    return false;
                }
            }

            return remaining == 0;
        }

        private static bool TryTakeFromStore(
            IItemStore store,
            ItemRequest request,
            ref int remaining,
            List<ItemInstance> taken,
            ItemTransactionJournal journal)
        {
            var available = Available(store, request);
            if (available <= 0)
            {
                return true;
            }

            var take = available < remaining ? available : remaining;
            journal.Snapshot(store);
            if (!Remove(store, request, take, taken))
            {
                return false;
            }

            remaining -= take;
            return true;
        }

        private static int Available(IItemStore store, ItemRequest request)
        {
            return request.IsTag
                ? store.CountTag(request.Tag)
                : store.Count(request.DefId);
        }

        private static bool Remove(
            IItemStore store,
            ItemRequest request,
            int quantity,
            List<ItemInstance> taken)
        {
            return request.IsTag
                ? store.TryRemoveTag(request.Tag, quantity, taken)
                : store.TryRemove(request.DefId, quantity, taken);
        }
    }
}
