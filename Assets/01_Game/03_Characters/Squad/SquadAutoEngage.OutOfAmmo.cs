// SquadAutoEngage — out-of-ammo response. The main partial owns scanning, targeting, claims and the
// ordinary standoff; this partial owns only what an empty gun does: reload, swap to a real melee weapon
// through EquipmentSystem, or retreat. The decision itself is the Unity-free OutOfAmmoResponse type.
//
// COST. Everything here runs on the main component's scan tick (0.5 s by default), never per frame. The
// bag is scanned only when the inventory has raised OnInventoryChanged, so no per-frame bag walk exists
// and a stationary empty gun costs one cached lookup per scan.
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Combat.Firearms;
using Zombera.Data;
using Zombera.Inventory;

namespace Zombera.Systems
{
    public sealed partial class SquadAutoEngage
    {
        [Header("Out Of Ammo")]
        [Tooltip("How far from the threat a member with no ammo and no melee weapon backs away. The retreat " +
                 "ends (and the member stops) once the threat is at least this far away, or gone.")]
        [SerializeField]
        [Min(1f)]
        private float retreatDistanceMeters = 10f;

        private OutOfAmmoState _outOfAmmoState;
        private EquipmentSystem _equipmentSystem;
        private UnitInventory _inventory;
        private ItemDefinition _meleeWeaponItem;
        private ItemDefinition _gunItem;
        private string _gunWeaponId;
        private string _gunAmmoId;

        // Set by UnitInventory.OnInventoryChanged. A bag scan is only allowed while this is true, so an
        // empty gun standing still never walks the bag every scan.
        private bool _inventoryDirty = true;

        private void BindOutOfAmmoInventory()
        {
            ResolveInventory();
        }

        private void UnbindOutOfAmmoInventory()
        {
            if (_inventory == null) return;
            _inventory.OnInventoryChanged -= MarkInventoryDirty;
            _inventory = null;
        }

        private void MarkInventoryDirty()
        {
            _inventoryDirty = true;
        }

        private UnitInventory ResolveInventory()
        {
            if (_inventory != null) return _inventory;

            _inventory = GetComponent<UnitInventory>();
            if (_inventory != null) _inventory.OnInventoryChanged += MarkInventoryDirty;
            return _inventory;
        }

        private EquipmentSystem ResolveEquipmentSystem()
        {
            if (_equipmentSystem == null) _equipmentSystem = GetComponent<EquipmentSystem>();
            return _equipmentSystem;
        }

        /// <summary>
        ///     Runs before target selection. True means this scan was consumed by a retreat (or by a retreat
        ///     that has just ended with no threat in range); false lets the ordinary engage loop run, which
        ///     is also what a melee swap wants.
        /// </summary>
        /// <remarks>
        ///     THE HOLD IS RENEWED HERE, AFTER Update's CanEngage/ReleaseTarget branch and before any path
        ///     that can return false. A retreating job-holder therefore renews its 2 s lease every scan even
        ///     when this same scan released a target or found none; a no-target scan later in Update cannot
        ///     drop it because a retreat returns true and Update returns before that code. One renew per
        ///     scan interval (0.5 s) keeps the 2 s lease alive with three renewals of margin, and allocates
        ///     nothing. Exits release explicitly in EndOutOfAmmoBranch (and at standoff, see TickRetreat).
        /// </remarks>
        private bool TickOutOfAmmoResponse()
        {
            var branch = _outOfAmmoState;
            if (!OutOfAmmoResponse.IsBranch(branch)) return false;

            // The melee branch is an active fight too: renew before TryReturnToGun can release it.
            SetCombatHold(true);

            if (branch == OutOfAmmoState.SwapToMelee) return TryReturnToGun();
            return TickRetreat();
        }

        /// <summary>
        ///     The empty-magazine scan. Reload is attempted first through the real WeaponSystem path (which
        ///     also retries an unpaid ledger debt), then the Unity-free decision picks the branch.
        /// </summary>
        private void RespondToEmptyMagazine(WeaponSystem weapon)
        {
            var reloadStarted = weapon != null && weapon.TryReload();

            var meleeItem = FindMeleeWeapon();
            var state = OutOfAmmoResponse.Decide(
                weapon != null && weapon.HasFirearmEquipped,
                weapon != null ? weapon.LoadedRounds : 0,
                weapon != null && weapon.IsReloading,
                reloadStarted,
                weapon != null ? weapon.ReserveRounds : 0,
                meleeItem != null);

            if (state == OutOfAmmoState.Reload || state == OutOfAmmoState.Fight) return;

            if (state == OutOfAmmoState.SwapToMelee &&
                OutOfAmmoResponse.ResolveSwap(TrySwapToMelee(weapon, meleeItem)) == OutOfAmmoState.SwapToMelee)
            {
                return;
            }

            BeginRetreat();
        }

        /// <summary>
        ///     Equips a real melee weapon through EquipmentSystem, so the gun goes back to the bag through
        ///     its normal ownership path. A weight refusal or missing instance returns false and the caller
        ///     retreats instead.
        /// </summary>
        private bool TrySwapToMelee(WeaponSystem weapon, ItemDefinition meleeItem)
        {
            var equipment = ResolveEquipmentSystem();
            if (weapon == null || meleeItem == null || equipment == null) return false;

            var gunData = weapon.EquippedWeapon;
            _gunItem = FindEquippedGunItem(equipment, gunData);
            _gunWeaponId = gunData != null ? gunData.weaponId : null;
            _gunAmmoId = gunData != null ? gunData.ammoId : null;

            // A gun we cannot name is a one-way swap: the way back looks the gun up by this item, so a
            // missing instance (the firearm was equipped without an EquipmentSystem binding) retreats
            // instead of leaving the member in melee forever.
            if (_gunItem == null || string.IsNullOrEmpty(_gunWeaponId))
            {
                _gunItem = null;
                return false;
            }

            if (!equipment.Equip(EquipmentSlot.RightHand, meleeItem))
            {
                _gunItem = null;
                return false;
            }

            _outOfAmmoState = OutOfAmmoState.SwapToMelee;
            _nextRepathAt = 0f;
            _inventoryDirty = true;
            return true;
        }

        private static ItemDefinition FindEquippedGunItem(EquipmentSystem equipment, WeaponData gunData)
        {
            if (equipment == null || gunData == null) return null;

            var equipped = equipment.EquippedItems;
            for (var i = 0; i < equipped.Count; i++)
            {
                var item = equipped[i].item;
                if (item != null && item.equippedWeaponData == gunData) return item;
            }

            return null;
        }

        /// <summary>
        ///     The melee lookup the melee and equipment code already use: EquipmentSystem moves definitions
        ///     whose <c>equippedWeaponData</c> carries a real <see cref="MeleeWeaponData" />, which is the
        ///     same field CombatEncounterManager.Melee reads from the equipped WeaponData. Bare fists have no
        ///     definition, so they never count. Several candidates: an already-equipped melee item wins
        ///     (hand first, then any slot); otherwise the first melee item in bag order.
        /// </summary>
        private ItemDefinition FindMeleeWeapon()
        {
            if (!_inventoryDirty && _meleeWeaponItem != null) return _meleeWeaponItem;
            if (!_inventoryDirty) return null;

            _meleeWeaponItem = ScanForMeleeWeapon();
            _inventoryDirty = false;
            return _meleeWeaponItem;
        }

        private ItemDefinition ScanForMeleeWeapon()
        {
            var equipment = ResolveEquipmentSystem();
            if (equipment != null)
            {
                var equipped = equipment.EquippedItems;
                for (var i = 0; i < equipped.Count; i++)
                {
                    if (IsMeleeDefinition(equipped[i].item)) return equipped[i].item;
                }
            }

            var inventory = ResolveInventory();
            if (inventory == null || inventory.Bag == null) return null;

            var contents = inventory.Bag.Contents;
            if (contents == null) return null;

            for (var i = 0; i < contents.Count; i++)
            {
                if (InventoryRuntime.TryGetDefinition(contents[i].DefId, out var definition) &&
                    IsMeleeDefinition(definition))
                {
                    return definition;
                }
            }

            return null;
        }

        private static bool IsMeleeDefinition(ItemDefinition item)
        {
            return item != null && item.equippedWeaponData != null && item.equippedWeaponData.meleeWeaponData != null;
        }

        /// <summary>
        ///     True when the gun this branch put away can shoot again. Only REAL rounds count: the
        ///     stowed gun's remembered magazine (the melee weapon's CurrentAmmo is 1 and is NOT gun
        ///     ammo), the bag's count of its ammoId, or an owed ledger grant the bag can accept. The
        ///     debt is checked with IItemStore.CanAdd, which asks without adding, so an unpayable debt
        ///     never flickers the swap. Bag reads happen on the 0.5 s scan tick, not per frame.
        /// </summary>
        private bool GunAmmoAvailable()
        {
            if (_gunItem == null) return false;

            var weapon = ResolveWeaponSystem();
            if (weapon == null) return false;

            var remembered = string.IsNullOrEmpty(_gunWeaponId)
                ? 0
                : weapon.GetRememberedLoadedRounds(_gunWeaponId);

            var inventory = ResolveInventory();
            var bag = inventory != null ? inventory.Bag : null;
            var bagRounds = bag != null && !string.IsNullOrEmpty(_gunAmmoId)
                ? bag.Count(_gunAmmoId)
                : 0;

            var owed = string.IsNullOrEmpty(_gunWeaponId) ? 0 : weapon.GetReserveRounds(_gunWeaponId);

            // No bag means the per-weapon reserve is the real store (the default IAmmoSource, not the
            // inventory ledger), so the owed entry is spendable. With a bag it is debt until CanAdd
            // says the whole grant fits.
            var canAccept = owed > 0 && (bag == null || (!string.IsNullOrEmpty(_gunAmmoId) && bag.CanAdd(_gunAmmoId, owed)));

            var meleeMagazine = weapon.CurrentAmmo; // recorded, deliberately never read by the rule
            return new GunAmmoSnapshot(meleeMagazine, remembered, bagRounds, owed, canAccept).CanResume;
        }

        /// <summary>
        ///     The way back from melee: when the gun can shoot again, equip it through EquipmentSystem and
        ///     drop the branch on the same scan. A refused swap keeps the melee weapon in hand (no flicker);
        ///     the fact is re-checked only on the next scan.
        /// </summary>
        private bool TryReturnToGun()
        {
            if (!OutOfAmmoResponse.ShouldResumeGun(_outOfAmmoState, GunAmmoAvailable())) return false;

            var equipment = ResolveEquipmentSystem();
            if (equipment == null || _gunItem == null) return false;

            // EquipmentSystem mints an orphan instance when the definition is not in the bag, which
            // would hand the unit a SECOND gun. Only re-equip a gun it still owns (bag or another slot).
            if (!GunStillOwned(equipment)) return false;
            if (!equipment.Equip(EquipmentSlot.RightHand, _gunItem)) return false;

            EndOutOfAmmoBranch();
            return true;
        }

        private bool GunStillOwned(EquipmentSystem equipment)
        {
            if (_gunItem == null) return false;

            var equipped = equipment.EquippedItems;
            for (var i = 0; i < equipped.Count; i++)
            {
                if (equipped[i].item == _gunItem) return true;
            }

            var inventory = ResolveInventory();
            return inventory != null && inventory.Bag != null && inventory.Bag.Count(_gunItem.itemId) > 0;
        }

        private void BeginRetreat()
        {
            _outOfAmmoState = OutOfAmmoState.Retreat;
            _currentTarget = null;
            _nextRepathAt = 0f;

            // No claim and no mark while backing off: another member may take the target, and the
            // retreat itself must not publish a swing. The threat is re-found each scan, so the
            // nearest one is used rather than a stale pick.
            SquadTargetClaims.Release(_unit);
            if (_combat != null) _combat.ClearMarkedTarget();
        }

        /// <summary>
        ///     Keeps the retreat alive while a threat is in engage range. Movement stops once the threat is
        ///     at the serialized distance; the branch itself ends only when the threat is gone or ammo
        ///     arrives, so a distant-but-visible threat does not restart a path every scan.
        /// </summary>
        private bool TickRetreat()
        {
            if (_unit == null || _controller == null)
            {
                EndOutOfAmmoBranch();
                return false;
            }

            var threat = FindTarget();
            if (threat == null)
            {
                EndOutOfAmmoBranch();
                return false;
            }

            if (CanShootAgain()) { EndOutOfAmmoBranch(); return false; }

            var away = transform.position - threat.transform.position;
            away.y = 0f;
            var distance = away.magnitude;
            var standoff = Mathf.Max(1f, retreatDistanceMeters);

            if (distance >= standoff)
            {
                if (_controller.IsMoving || _controller.HasMoveTarget) _controller.Stop();

                // REACHED DISTANCE IS AN EXIT FROM THE LEASE, not a silent renewal: the member is parked
                // clear of the threat, so the job may walk it again within the 2 s lapse. The branch stays
                // armed, and if the job brings the threat inside the standoff the next scan renews the
                // hold and retreats again - no path renews the hold forever at standoff.
                SetCombatHold(false);
                return true;
            }

            if (Time.time < _nextRepathAt && _controller.HasMoveTarget) return true;

            _nextRepathAt = Time.time + Mathf.Max(0.1f, repathIntervalSeconds);
            var direction = distance > 0.001f ? away / distance : -transform.forward;
            _controller.MoveTo(threat.transform.position + direction * standoff);
            return true;
        }

        /// <summary>
        ///     The real gun path for a retreating member (the gun stays equipped): any loaded round, a
        ///     running reload, a payable debt or bag ammo means the retreat is over.
        /// </summary>
        private bool CanShootAgain()
        {
            var weapon = ResolveWeaponSystem();
            if (weapon == null || !weapon.HasFirearmEquipped) return false;
            if (weapon.LoadedRounds > 0 || weapon.IsReloading || weapon.ReserveRounds > 0) return true;
            return weapon.TryReload();
        }

        private void EndOutOfAmmoBranch()
        {
            // A unit that never entered a branch keeps its path and caches untouched, so the scan that
            // calls this for every !CanEngage unit is a true no-op (no Stop, no _nextRepathAt reset,
            // no _inventoryDirty invalidation).
            if (_outOfAmmoState == OutOfAmmoState.Fight) return;

            // Every exit from a real branch drops the lease explicitly: ammo back, threat gone, CanEngage
            // false, disable/destroy. The guard above means a unit that never entered a branch is untouched.
            SetCombatHold(false);

            // Only a real branch owns the movement it started. A unit that never entered one (state Fight)
            // must keep whatever path it had, so behaviour with ammo stays byte-identical.
            if (_controller != null && (_controller.IsMoving || _controller.HasMoveTarget))
            {
                _controller.Stop();
            }

            _outOfAmmoState = OutOfAmmoState.Fight;
            _meleeWeaponItem = null;
            _gunItem = null;
            _gunWeaponId = null;
            _gunAmmoId = null;
            _inventoryDirty = true;
            _nextRepathAt = 0f;
        }

        /// <summary>
        ///     Leaving engagement while the melee weapon is in hand. Giving the gun back when it can
        ///     actually shoot makes the swap reversible instead of a one-way door; with no real rounds
        ///     the melee weapon stays (it is a valid weapon) and only the bookkeeping is dropped. A dead
        ///     member never gets an equipment change from this path.
        /// </summary>
        private void EndBranchOnLeavingEngagement()
        {
            if (_health != null && _health.IsDead)
            {
                EndOutOfAmmoBranch();
                return;
            }

            if (_outOfAmmoState == OutOfAmmoState.SwapToMelee && TryReturnToGun()) return;
            EndOutOfAmmoBranch();
        }
    }
}
