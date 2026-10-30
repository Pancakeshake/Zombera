// Reserve ledger the firearm runtime exposes so inventory can move the rounds still owed to the bag
// into the unit's core store. It is the single record of that outstanding reserve: settling reads one
// amount, adds it once, and clears it only after the add succeeded, so a failed add can retry later.
namespace Zombera.Combat
{
    public interface IAmmoReserveLedger
    {
        /// <summary>The active gun's ammoId and the rounds not yet moved into the unit's bag. False when no gun is active.</summary>
        bool TryGetActiveReserve(out string ammoId, out int rounds);

        /// <summary>Marks the active gun's reserve as moved (zero).</summary>
        void ClearActiveReserve();
    }
}
