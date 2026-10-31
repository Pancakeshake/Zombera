// Loot theft decision for a downed/dead victim. Pure: no Unity types.
using Zombera.Inventory;
using Zombera.Social;

namespace Zombera.Economy
{
    /// <summary>
    ///     Maps the victim's existing identity to the one owner the loot transaction can carry.
    ///     Only population persons have an owner key today; s/a/c keys have no ItemOwner kind.
    ///     Dead or turned owners are never theft; a living downed person still is.
    /// </summary>
    public static class LootTheftRules
    {
        public static TheftDecision Decide(int victimPersonId, string walletKey, bool ownerDeadOrTurned)
        {
            if (ownerDeadOrTurned)
            {
                return TheftDecision.NotTheft;
            }

            if (victimPersonId >= 0)
            {
                return TheftRules.Decide(ItemOwner.Person(victimPersonId), false);
            }

            if (NpcKey.TryParse(walletKey, out var key) && key.Prefix == NpcKey.PersonPrefix)
            {
                var personId = key.NumericId(-1);
                if (personId >= 0) return TheftRules.Decide(ItemOwner.Person(personId), false);
            }

            return TheftDecision.NotTheft;
        }
    }
}
