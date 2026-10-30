// Ammo ledger: the reserve this firearm runtime still owes the unit's bag.
//
// EquipmentSystem binds InventoryAmmoSource as AmmoSource once this partial makes WeaponSystem an
// IAmmoReserveLedger. Inventory then settles the outstanding entry into the bag exactly once and asks
// ClearActiveReserve to mark it paid. The rules live in Core\AmmoReserveLedger.cs (Unity-free, unit
// tested); this file is only the Unity-side glue.
using System;
using Zombera.Combat.Firearms;
using Zombera.Inventory;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem : IAmmoReserveLedger
    {
        /// <summary>
        ///     The active gun's ammoId and the rounds still owed to the bag. False when no firearm is
        ///     active, including the moment between unequip and the next equip.
        /// </summary>
        public bool TryGetActiveReserve(out string ammoId, out int rounds)
        {
            if (_firearm == null)
            {
                ammoId = string.Empty;
                rounds = 0;
                return false;
            }

            ammoId = _firearm.Data.ammoId ?? string.Empty;
            rounds = AmmoReserveLedger.Read(_reserveRoundsByWeapon, _firearm.WeaponId);
            return true;
        }

        /// <summary>
        ///     Marks the active gun's reserve as settled: the dictionary entry and the magazine's reserve
        ///     go to zero and the key stays. No event, HUD push or reload change - a reload in progress
        ///     finishes on the bound source, and an external reload never reads Magazine.Reserve.
        /// </summary>
        public void ClearActiveReserve()
        {
            if (_firearm == null)
            {
                return;
            }

            AmmoReserveLedger.Clear(_reserveRoundsByWeapon, _firearm.WeaponId);
            _firearm.Magazine.Reserve = 0;
        }

        private Action _retrySettleAction;

        /// <summary>
        ///     Pays whatever the active gun still owes the bag. Called after every equip and after a late
        ///     AmmoSource bind, because a direct <see cref="EquipWeapon" /> call (police AI, grip slot
        ///     switch, quick swap) never reaches RefreshWeaponFromEquipment's own settle. Idempotent: a
        ///     settled ledger owes 0, and a unit with no EquipmentSystem keeps today's reserve behaviour.
        /// </summary>
        private void SettleActiveReserve()
        {
            // Explicit null check: EquipmentSystem is a Unity object, so the overloaded operator is
            // what makes a destroyed component count as absent.
            var equipment = ResolveEquipmentSystem();
            if (equipment == null)
            {
                return;
            }

            equipment.SettleAmmoReserve();
        }

        /// <summary>
        ///     Re-offers a debt the full bag refused, from the only two events where a reload could start:
        ///     the empty-magazine branch and the top of TryReload. Not from ReserveRounds, which a HUD
        ///     polls every frame. One dictionary read when nothing is owed; the cached delegate keeps the
        ///     call allocation-free. A successful settle clears the entry, so NotifyInventoryChanged can
        ///     re-enter here at most once and the next call is a no-op (UnitController's only listener
        ///     refreshes speed and does not re-equip).
        /// </summary>
        private void RetrySettleActiveReserve()
        {
            if (_firearm == null)
            {
                return;
            }

            _retrySettleAction ??= SettleActiveReserve;
            AmmoReserveRetry.RetryIfOwed(_reserveRoundsByWeapon, _firearm.WeaponId, _retrySettleAction);
        }

        /// <summary>
        ///     Where ReserveRounds reads. Allocation-free; with an external source it is one
        ///     <see cref="IAmmoSource.CountAvailable" /> call, which for the inventory adapter is
        ///     ItemContainer.Count: an O(items) ordinal defId scan (O(items x reservations) only while a
        ///     reservation view is active), no allocation, no LINQ.
        /// </summary>
        private int ReadReserveRounds()
        {
            if (_firearm == null)
            {
                return 0;
            }

            if (_ammoSource == null)
            {
                return _firearm.Magazine.Reserve;
            }

            return AmmoReserveLedger.VisibleReserve(
                true,
                _firearm.Magazine.Reserve,
                _ammoSource.CountAvailable(_firearm.Data.ammoId));
        }
    }
}
