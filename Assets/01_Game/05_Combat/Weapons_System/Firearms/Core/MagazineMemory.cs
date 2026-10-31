// Per-weapon magazine memory: the rounds a gun still had when it was put away.
//
// WHY THIS EXISTS. WeaponSystem used to set CurrentAmmo to the full magazine in EquipWeapon and then
// let SyncFirearmState decide "same weapon? keep it : refill". Because EquipWeapon had ALREADY written
// the full value, both arms of that decision produced a full magazine: switching gun -> melee -> gun,
// or quick-swapping between two guns, handed out a free magazine. This type records the loaded rounds
// on put-away so a re-equip restores them. The FIRST equip of a weaponId has no record and is still a
// full magazine, exactly as before.
//
// Unity-free on purpose: the offline NUnitLite suite links this file directly, as it does the ammo
// ledger rules. The dictionary is the same one WeaponSystem.Firearm.cs owns.
using System.Collections.Generic;

namespace Zombera.Combat.Firearms
{
    public static class MagazineMemory
    {
        /// <summary>Rounds remembered for a weapon that is not in hand; 0 when it was never put away.</summary>
        public static int Read(IDictionary<string, int> loadedRoundsByWeapon, string weaponId)
        {
            if (loadedRoundsByWeapon == null || string.IsNullOrEmpty(weaponId))
            {
                return 0;
            }

            return loadedRoundsByWeapon.TryGetValue(weaponId, out var rounds) && rounds > 0 ? rounds : 0;
        }

        /// <summary>
        ///     Records what the gun had when it left the hand. A missing or null dictionary is a no-op, so
        ///     a unit that never fires still pays one dictionary write per weapon switch, not per frame.
        /// </summary>
        public static void Remember(
            IDictionary<string, int> loadedRoundsByWeapon,
            string weaponId,
            int loadedRounds)
        {
            if (loadedRoundsByWeapon == null || string.IsNullOrEmpty(weaponId))
            {
                return;
            }

            loadedRoundsByWeapon[weaponId] = loadedRounds > 0 ? loadedRounds : 0;
        }

        /// <summary>
        ///     The magazine a gun gets when it is equipped. No entry means "never seen before", which stays
        ///     a full magazine; an entry (0 included) is what the gun had when it was put away, clamped to
        ///     the weapon's authored capacity.
        /// </summary>
        public static int RoundsOnEquip(
            IDictionary<string, int> loadedRoundsByWeapon,
            string weaponId,
            int capacity)
        {
            var clampedCapacity = capacity > 0 ? capacity : 0;
            if (loadedRoundsByWeapon == null || string.IsNullOrEmpty(weaponId))
            {
                return clampedCapacity;
            }

            if (!loadedRoundsByWeapon.TryGetValue(weaponId, out var remembered))
            {
                return clampedCapacity;
            }

            if (remembered < 0)
            {
                remembered = 0;
            }

            return remembered > clampedCapacity ? clampedCapacity : remembered;
        }
    }
}
