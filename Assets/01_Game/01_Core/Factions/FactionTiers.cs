// Scope: tier -> faction map (PLAN §11d); Police is a sub-group of Government (FactionIds.LawPolice still exists for the police units' own id).
using System;
using System.Collections.Generic;

namespace Zombera.Factions
{
    /// <summary>Maps each tier to the faction it belongs to and lists the tiers of a faction.</summary>
    public static class FactionTiers
    {
        /// <summary>The faction owning <paramref name="tierId"/>; null for null or unknown ids.</summary>
        public static string FactionOf(string tierId)
        {
            switch (tierId)
            {
                case FactionTierIds.BanditAmateur:
                case FactionTierIds.BanditThug:
                case FactionTierIds.BanditRaider:
                case FactionTierIds.BanditWarband:
                    return FactionIds.BanditRaiders;
                case FactionTierIds.PoliceOfficer:
                case FactionTierIds.GovernmentArmy:
                case FactionTierIds.GovernmentSpecOps:
                    return FactionIds.Government;
                case FactionTierIds.SurvivorDeserter:
                case FactionTierIds.SurvivorGroup:
                    return FactionIds.SurvivorNeutral;
                case FactionTierIds.IronhavenResident:
                case FactionTierIds.IronhavenGuard:
                    return FactionIds.SettlementIronhaven;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Clears <paramref name="into"/>, appends every tier owned by <paramref name="factionId"/>
        /// in FactionTierIds order, and returns how many were appended.
        /// </summary>
        public static int TiersOf(string factionId, List<string> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            if (string.IsNullOrEmpty(factionId))
            {
                return 0;
            }

            int count = 0;
            for (int i = 0; i < FactionTierIds.Count; i++)
            {
                string tierId = FactionTierIds.At(i);
                if (string.Equals(FactionOf(tierId), factionId, StringComparison.Ordinal))
                {
                    into.Add(tierId);
                    count++;
                }
            }

            return count;
        }
    }
}
