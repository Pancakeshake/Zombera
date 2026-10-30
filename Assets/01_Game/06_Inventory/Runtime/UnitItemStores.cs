using System;
using Zombera.Characters;

namespace Zombera.Inventory.Runtime
{
    /// <summary>
    /// Resolves a unit's core bag from the Unity object graph. Partners (Squad Jobs, Money, Crafting)
    /// use this instead of reaching into <c>UnitInventory</c> internals.
    /// </summary>
    public static class UnitItemStores
    {
        /// <summary>
        /// Returns the unit's bag. Throws when the unit has no <see cref="UnitInventory" /> because
        /// silently handing back a detached store would lose every transfer.
        /// </summary>
        public static IItemStore For(Unit unit)
        {
            if (unit == null)
            {
                throw new ArgumentNullException(nameof(unit));
            }

            var inventory = unit.Inventory;
            if (inventory == null)
            {
                throw new InvalidOperationException(
                    "Unit '" + unit.name + "' has no UnitInventory; add one before asking for its item store.");
            }

            return inventory.Bag;
        }

        public static bool TryGet(Unit unit, out IItemStore bag)
        {
            bag = null;
            if (unit == null)
            {
                return false;
            }

            var inventory = unit.Inventory;
            if (inventory == null)
            {
                return false;
            }

            bag = inventory.Bag;
            return true;
        }
    }
}
