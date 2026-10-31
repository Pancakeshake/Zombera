// What may bring an out-of-ammo squad member back to its gun.
//
// THE TWO FALSE POSITIVES THIS TYPE EXISTS TO STOP. While the melee weapon is in hand, WeaponSystem's
// CurrentAmmo is the MELEE weapon's magazineSize (every melee WeaponData authors 1), so reading it
// looked like one loaded gun round and swapped back every scan. And GetReserveRounds(weaponId) returns
// the ledger DEBT (rounds the bag still owes) - a full bag that refused the debt read like reserve
// ammo and flickered the same way.
//
// The snapshot carries raw facts only. MeleeMagazineRounds is deliberately recorded and NOT read: it
// is what CurrentAmmo says while the wrong weapon is in hand, and the offline suite asserts a snapshot
// with 1 there never resumes. Unity-free so the suite links this file directly.
namespace Zombera.Combat.Firearms
{
    public readonly struct GunAmmoSnapshot
    {
        /// <summary>WeaponSystem.CurrentAmmo while the melee weapon is in hand. Never gun ammo.</summary>
        public readonly int MeleeMagazineRounds;

        /// <summary>Rounds the stowed gun had when it was put away (the magazine memory).</summary>
        public readonly int RememberedGunRounds;

        /// <summary>Live count of the gun's ammoId in the unit's bag.</summary>
        public readonly int BagRounds;

        /// <summary>Rounds the ammo ledger still owes the bag - not usable ammo on its own.</summary>
        public readonly int OwedRounds;

        /// <summary>True when the bag can accept the whole owed grant right now (a non-mutating CanAdd).</summary>
        public readonly bool BagCanAcceptOwed;

        public GunAmmoSnapshot(
            int meleeMagazineRounds,
            int rememberedGunRounds,
            int bagRounds,
            int owedRounds,
            bool bagCanAcceptOwed)
        {
            MeleeMagazineRounds = meleeMagazineRounds;
            RememberedGunRounds = rememberedGunRounds;
            BagRounds = bagRounds;
            OwedRounds = owedRounds;
            BagCanAcceptOwed = bagCanAcceptOwed;
        }

        /// <summary>
        ///     Real rounds only: the stowed gun's own magazine, the bag's count of its ammoId, or a debt
        ///     the bag can actually accept (which a reload will settle). A debt the bag refuses is not
        ///     ammo, and the melee weapon's CurrentAmmo is never consulted.
        /// </summary>
        public bool CanResume =>
            RememberedGunRounds > 0 ||
            BagRounds > 0 ||
            (OwedRounds > 0 && BagCanAcceptOwed);
    }
}
