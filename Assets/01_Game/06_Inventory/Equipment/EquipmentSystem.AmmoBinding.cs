#region

using Zombera.Combat;
using Zombera.Inventory.Runtime;

#endregion

namespace Zombera.Inventory
{
    /// <summary>
    ///     Ammo binding between <see cref="EquipmentSystem" /> and the weapon runtime. This stays
    ///     inert until <see cref="WeaponSystem" /> implements <see cref="IAmmoReserveLedger" />
    ///     (Weapons P3); the ledger, not this adapter, is the single record of rounds still owed to
    ///     the bag, so settling can be retried without ever granting the same rounds twice.
    /// </summary>
    public sealed partial class EquipmentSystem
    {
        private InventoryAmmoSource _ammoSource;

        private void BindAmmoSource()
        {
            if (weaponSystem == null || ResolveInventory() == null || _ammoSource != null) return;

            object candidate = weaponSystem;
            if (candidate is not IAmmoReserveLedger) return;

            _ammoSource = new InventoryAmmoSource(() =>
            {
                // Explicit null check: UnitInventory is a Unity object, so ?. would bypass its
                // overloaded null comparison after a destroyed-object lookup.
                var inventory = ResolveInventory();
                return inventory == null ? null : inventory.Bag;
            });
            weaponSystem.AmmoSource = _ammoSource;
        }

        public void SettleAmmoReserve()
        {
            if (_ammoSource == null) return;

            object candidate = weaponSystem;
            if (candidate is IAmmoReserveLedger ledger && _ammoSource.SettleReserve(ledger))
            {
                ResolveInventory().NotifyInventoryChanged();
            }
        }
    }
}
