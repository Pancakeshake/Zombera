using Zombera.Perception;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// Maps the core's stolen-owner key to Stealth's 64-bit witness key space.
    /// </summary>
    /// <remarks>
    /// <see cref="ItemOwner.Person" /> packs exactly like <c>PerceptionKeys.Person</c> (kind 1 in the
    /// high 32 bits), so a person key passes through <c>PerceptionKeys.Person</c> unchanged. Household
    /// and faction keys are FNV-1a hashes with no perception packing, so they have no person victim
    /// and map to 0, matching the PLAN's "PerceptionKeys.Person(ownerPersonId) or 0" rule.
    /// </remarks>
    public static class InventorySeamKeys
    {
        private const ulong PersonKind = 1UL;

        public static long ToPerceptionVictimKey(long ownerStolenKey)
        {
            if (ownerStolenKey == 0L)
            {
                return 0L;
            }

            return ((ulong)ownerStolenKey >> 32) == PersonKind
                ? PerceptionKeys.Person((int)(uint)ownerStolenKey)
                : 0L;
        }
    }
}
