// Pure reserve-ledger rules the firearm runtime applies to its per-weapon dictionary.
//
// The dictionary entry is the single record of rounds still owed to the unit's bag: a non-zero value
// is paid out once by InventoryAmmoSource.SettleReserve, and Clear leaves the key AT ZERO so a
// re-equip (or a save round-trip) never re-grants StartingReserveRounds.
//
// Unity-free on purpose: the offline NUnitLite suite links this file directly.
using System.Collections.Generic;

namespace Zombera.Combat.Firearms
{
    public static class AmmoReserveLedger
    {
        /// <summary>
        ///     The rounds still owed for <paramref name="weaponId" />. Returns the existing entry when the
        ///     key is present - 0 included, because that means "already granted" - and otherwise stores
        ///     and returns <paramref name="startingRounds" />.
        /// </summary>
        public static int GrantIfAbsent(IDictionary<string, int> reserves, string weaponId, int startingRounds)
        {
            if (reserves == null || string.IsNullOrEmpty(weaponId))
            {
                return 0;
            }

            if (reserves.TryGetValue(weaponId, out var owed))
            {
                return owed > 0 ? owed : 0;
            }

            var grant = startingRounds > 0 ? startingRounds : 0;
            reserves[weaponId] = grant;
            return grant;
        }

        /// <summary>Zeroes the entry but KEEPS the key, so GrantIfAbsent can never grant again.</summary>
        public static void Clear(IDictionary<string, int> reserves, string weaponId)
        {
            if (reserves == null || string.IsNullOrEmpty(weaponId))
            {
                return;
            }

            reserves[weaponId] = 0;
        }

        public static int Read(IDictionary<string, int> reserves, string weaponId)
        {
            if (reserves == null || string.IsNullOrEmpty(weaponId))
            {
                return 0;
            }

            return reserves.TryGetValue(weaponId, out var owed) && owed > 0 ? owed : 0;
        }

        public static void Set(IDictionary<string, int> reserves, string weaponId, int rounds)
        {
            if (reserves == null || string.IsNullOrEmpty(weaponId))
            {
                return;
            }

            reserves[weaponId] = rounds > 0 ? rounds : 0;
        }

        /// <summary>
        ///     Rounds a HUD may read every frame. An external source owns the ammo, so its live count is
        ///     the reserve (the magazine's own value is the outstanding ledger entry, not usable ammo);
        ///     with the default source the magazine's reserve is unchanged behaviour.
        /// </summary>
        public static int VisibleReserve(bool externalSource, int magazineReserve, int externalCount)
        {
            return externalSource ? (externalCount > 0 ? externalCount : 0) : magazineReserve;
        }
    }
}
