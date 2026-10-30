// Retry policy for a reserve the unit's bag refused.
//
// InventoryAmmoSource.SettleReserve is all-or-nothing: a full bag leaves the debt in the ledger, so
// ReserveRounds (which reads the bag) stays 0 and the gun runs dry after one magazine. The firearm
// runtime therefore re-offers the debt on the two events where a reload could start - the empty
// magazine branch and the top of TryReload - instead of on every reserve read, which a HUD polls.
//
// A settled entry costs one dictionary read and nothing else. A still-full bag costs one failed TryAdd
// per reload event; there is no partial grant because the ledger only has Clear.
//
// Unity-free on purpose: the offline NUnitLite suite links this file directly.
using System;
using System.Collections.Generic;

namespace Zombera.Combat.Firearms
{
    public static class AmmoReserveRetry
    {
        /// <summary>
        ///     Offers the active gun's outstanding reserve to <paramref name="settle" /> again, but only
        ///     while the ledger entry is above zero. Returns true when an attempt was made (the settle
        ///     callback is void, so "paid" is the caller's ledger check afterwards). An absent or settled
        ///     entry returns false after one dictionary read, so a full bag costs no per-frame work here
        ///     and a HUD's ReserveRounds never reaches this path at all.
        /// </summary>
        public static bool RetryIfOwed(IDictionary<string, int> reserves, string weaponId, Action settle)
        {
            if (settle == null)
            {
                return false;
            }

            if (AmmoReserveLedger.Read(reserves, weaponId) <= 0)
            {
                return false;
            }

            settle();
            return true;
        }
    }
}
