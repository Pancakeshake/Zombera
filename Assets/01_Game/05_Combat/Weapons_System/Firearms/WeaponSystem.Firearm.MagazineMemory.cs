// Per-weapon magazine memory wiring. The rule itself lives in Firearms\Core\MagazineMemory.cs (Unity-free,
// unit tested); this partial only owns the dictionary and the two moments the firearm runtime touches it:
// when a gun leaves the hand, and when one is equipped.
//
// It is a partial of its own so WeaponSystem.Firearm.cs stays under the 500-line limit.
using System.Collections.Generic;
using Zombera.Combat.Firearms;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        private readonly Dictionary<string, int> _loadedRoundsByWeapon = new();

        /// <summary>Called before the old firearm runtime is discarded, so its rounds are not lost.</summary>
        private void RememberLoadedRounds(FirearmRuntime firearm)
        {
            if (firearm == null)
            {
                return;
            }

            MagazineMemory.Remember(_loadedRoundsByWeapon, firearm.WeaponId, firearm.Magazine.Rounds);
        }

        private int ResolveLoadedOnEquip(string weaponId, int capacity)
        {
            return MagazineMemory.RoundsOnEquip(_loadedRoundsByWeapon, weaponId, capacity);
        }

        /// <summary>
        ///     The magazine a stowed weapon would come back with. Reads the live magazine for the gun in
        ///     hand and the put-away record for any other, so a caller deciding whether a gun is worth
        ///     re-equipping never mistakes the melee weapon's CurrentAmmo for gun rounds.
        /// </summary>
        public int GetRememberedLoadedRounds(string weaponId)
        {
            if (string.IsNullOrEmpty(weaponId))
            {
                return 0;
            }

            if (_firearm != null && _firearm.WeaponId == weaponId)
            {
                return _firearm.Magazine.Rounds;
            }

            return MagazineMemory.Read(_loadedRoundsByWeapon, weaponId);
        }
    }
}
