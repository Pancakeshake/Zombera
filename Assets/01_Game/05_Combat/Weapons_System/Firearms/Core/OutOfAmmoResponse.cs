// Out-of-ammo policy for a squad member holding an empty gun.
//
// A gun whose magazine is empty, that is not reloading, and for which no reload can start used to make
// SquadAutoEngage call TryReload and return forever: target and claim held, unit standing still. This
// type is the whole decision that replaces that dead end: fight on, wait for the reload, swap to a real
// melee weapon, or retreat. It is deliberately Unity-free (no UnityEngine types, no allocation) so the
// offline NUnitLite suite links and tests it directly, as it does EmptyMagazineResponse.
//
// "No reload can start" is not re-derived here. The caller runs the REAL WeaponSystem.TryReload first
// (which also re-offers any unpaid ledger debt) and passes reloadStarted plus the post-attempt
// ReserveRounds; a payable debt therefore arrives as reloadStarted=true and a bag-round reload as
// reserveRounds>0. Only an unpayable debt with an empty bag reaches Retreat.
namespace Zombera.Combat.Firearms
{
    public enum OutOfAmmoState
    {
        /// <summary>Nothing to answer: the gun can fire, or no gun is equipped.</summary>
        Fight,

        /// <summary>A reload is running or has just been started (this includes a paid ledger debt).</summary>
        Reload,

        /// <summary>Out of ammo, a real melee weapon was equipped through EquipmentSystem.</summary>
        SwapToMelee,

        /// <summary>Out of ammo and no melee weapon could be equipped: back away from the threat.</summary>
        Retreat
    }

    public static class OutOfAmmoResponse
    {
        /// <summary>
        ///     True only when a gun is equipped, its magazine is empty, no reload is running, none could
        ///     be started, and the reserve (the bag, for an inventory-bound gun) has nothing to offer.
        /// </summary>
        public static bool IsOutOfAmmo(
            bool hasFirearm,
            int loadedRounds,
            bool isReloading,
            bool reloadStarted,
            int reserveRounds)
        {
            if (!hasFirearm) { return false; }
            if (loadedRounds > 0) { return false; }
            if (isReloading || reloadStarted) { return false; }
            return reserveRounds <= 0;
        }

        /// <summary>
        ///     The branch for this scan. <paramref name="meleeOwned" /> is a real
        ///     <c>MeleeWeaponData</c> item in hand or in the bag, not "bare fists".
        /// </summary>
        public static OutOfAmmoState Decide(
            bool hasFirearm,
            int loadedRounds,
            bool isReloading,
            bool reloadStarted,
            int reserveRounds,
            bool meleeOwned)
        {
            if (!hasFirearm) { return OutOfAmmoState.Fight; }
            if (loadedRounds > 0) { return OutOfAmmoState.Fight; }
            if (isReloading || reloadStarted) { return OutOfAmmoState.Reload; }
            if (reserveRounds > 0) { return OutOfAmmoState.Reload; }
            return meleeOwned ? OutOfAmmoState.SwapToMelee : OutOfAmmoState.Retreat;
        }

        /// <summary>
        ///     True only for the two states that own the combat lease: a melee swap and a retreat. Fight
        ///     and Reload are not branches, so the scan that calls this for a unit with ammo changes
        ///     nothing (no hold call at all). The caller renews the hold once per scan for a true branch.
        /// </summary>
        public static bool IsBranch(OutOfAmmoState state)
        {
            return state == OutOfAmmoState.SwapToMelee || state == OutOfAmmoState.Retreat;
        }

        /// <summary>
        ///     A swap that EquipmentSystem refused (weight cap, missing instance, failed rollback) is the
        ///     same as having no melee weapon: retreat.
        /// </summary>
        public static OutOfAmmoState ResolveSwap(bool swapSucceeded)
        {
            return swapSucceeded ? OutOfAmmoState.SwapToMelee : OutOfAmmoState.Retreat;
        }

        /// <summary>
        ///     The way back. Only a retreat or a melee swap is a branch; a fight or a reload must never
        ///     "resume". The caller passes the real gun-ammo fact (loaded magazine, reserve, or the bag's
        ///     ammoId count), so an unchanged fact repeated across scans returns false every time and
        ///     cannot flicker.
        /// </summary>
        public static bool ShouldResumeGun(OutOfAmmoState branch, bool gunHasAmmo)
        {
            if (branch != OutOfAmmoState.SwapToMelee && branch != OutOfAmmoState.Retreat) { return false; }
            return gunHasAmmo;
        }
    }
}
