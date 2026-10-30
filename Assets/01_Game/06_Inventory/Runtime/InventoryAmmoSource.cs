// IAmmoSource backed by the unit's core bag: reloads count and take from the same store every other
// inventory transfer uses. The bag is resolved on every call because a save restore can replace the
// unit's ItemContainer while this source stays assigned to the weapon runtime.
using System;
using Zombera.Combat;

namespace Zombera.Inventory.Runtime
{
    public sealed class InventoryAmmoSource : IAmmoSource
    {
        private readonly Func<IItemStore> _bagProvider;

        public InventoryAmmoSource(Func<IItemStore> bagProvider)
        {
            _bagProvider = bagProvider ?? throw new ArgumentNullException(nameof(bagProvider));
        }

        public int CountAvailable(string ammoId)
        {
            if (string.IsNullOrEmpty(ammoId)) return 0;

            var bag = ResolveBag();
            return bag == null ? 0 : bag.Count(ammoId);
        }

        public int Take(string ammoId, int count)
        {
            if (count <= 0 || string.IsNullOrEmpty(ammoId)) return 0;

            var bag = ResolveBag();
            if (bag == null) return 0;

            var available = bag.Count(ammoId);
            var take = available < count ? available : count;
            if (take <= 0) return 0;

            return bag.TryRemove(ammoId, take, null) ? take : 0;
        }

        /// <summary>
        /// Moves the active gun's outstanding reserve into the bag exactly once. A full bag leaves
        /// the ledger untouched so the next settle (after equipment or load finishes) retries.
        /// </summary>
        public bool SettleReserve(IAmmoReserveLedger ledger)
        {
            if (ledger == null) return false;

            var bag = ResolveBag();
            if (bag == null) return false;

            if (!ledger.TryGetActiveReserve(out var ammoId, out var rounds)) return false;
            if (rounds <= 0 || string.IsNullOrEmpty(ammoId)) return false;

            // TryAdd is all-or-nothing, so a rejected add puts nothing in the bag.
            if (!bag.TryAdd(ammoId, rounds)) return false;

            ledger.ClearActiveReserve();
            return true;
        }

        private IItemStore ResolveBag()
        {
            return _bagProvider();
        }
    }
}
