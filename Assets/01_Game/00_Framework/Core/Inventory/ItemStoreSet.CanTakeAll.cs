using System.Collections.Generic;

namespace Zombera.Inventory
{
    public sealed partial class ItemStoreSet
    {
        /// <summary>
        /// Overlap-aware dry run. It uses the same journaled planner as <see cref="TryTakeAll"/>
        /// and rewinds it before returning, so counters, versions and reservations are unchanged.
        /// </summary>
        public bool CanTakeAll(IReadOnlyList<ItemRequest> requests)
        {
            if (requests == null || requests.Count == 0)
            {
                return true;
            }

            var journal = new ItemTransactionJournal();
            var taken = new List<ItemInstance>();
            var canTake = TryPlan(requests, taken, journal);
            journal.Rewind();
            return canTake;
        }
    }
}
