using System;

namespace Zombera.Factions
{
    public static class FactionIds
    {
        public const string PlayerColony = "player.colony";
        public const string ZombieHorde = "zombie.horde";
        public const string BanditRaiders = "bandit.raiders";
        public const string SurvivorNeutral = "survivor.neutral";
        public const string SettlementIronhaven = "settlement.ironhaven";

        /// <summary>Obsolete alias of <see cref="Government"/>; police units keep it as their member id.</summary>
        public const string LawPolice = "law.police";

        public const string Government = "government";

        /// <summary>
        /// Resolves the obsolete police id to <see cref="Government"/> (ordinal); every other id,
        /// including null, is returned unchanged.
        /// </summary>
        public static string Canonical(string factionId)
        {
            if (string.Equals(factionId, LawPolice, StringComparison.Ordinal))
            {
                return Government;
            }

            return factionId;
        }
    }
}
