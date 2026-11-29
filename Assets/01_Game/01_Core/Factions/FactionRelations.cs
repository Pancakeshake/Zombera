// Scope: faction-to-faction relations, a seeded static table (v1, never saved); the player's own standing stays in FactionManager.
using System;

namespace Zombera.Factions
{
    /// <summary>
    /// Fixed faction-to-faction relations (v1, never saved). TierRows map a tier id in <see cref="Row.A"/>
    /// to a faction id in <see cref="Row.B"/>; the player's own standing stays in FactionManager.
    /// </summary>
    public static class FactionRelations
    {
        private readonly struct Row
        {
            public readonly string A;
            public readonly string B;
            public readonly FactionRelation Relation;

            public Row(string a, string b, FactionRelation relation)
            {
                A = a;
                B = b;
                Relation = relation;
            }
        }

        // Roaming groups design §4 (user-accepted 2026-11-03): who fights whom when groups meet.
        private static readonly Row[] FactionRows =
        {
            new Row(FactionIds.BanditRaiders, FactionIds.Government, FactionRelation.Hostile),
            new Row(FactionIds.BanditRaiders, FactionIds.SettlementIronhaven, FactionRelation.Hostile),
            new Row(FactionIds.ZombieHorde, FactionIds.BanditRaiders, FactionRelation.Hostile),
            new Row(FactionIds.ZombieHorde, FactionIds.SettlementIronhaven, FactionRelation.Hostile),
            new Row(FactionIds.ZombieHorde, FactionIds.Government, FactionRelation.Hostile),
        };

        private static readonly Row[] TierRows =
        {
            new Row(FactionTierIds.SurvivorDeserter, FactionIds.Government, FactionRelation.Hostile)
        };

        /// <summary>Relation between two factions; null or empty sides are neutral, and a faction is allied with itself.</summary>
        public static FactionRelation Get(string factionA, string factionB)
        {
            if (string.IsNullOrEmpty(factionA) || string.IsNullOrEmpty(factionB))
            {
                return FactionRelation.Neutral;
            }

            if (string.Equals(factionA, factionB, StringComparison.Ordinal))
            {
                return FactionRelation.Allied;
            }

            for (int i = 0; i < FactionRows.Length; i++)
            {
                Row row = FactionRows[i];
                if ((string.Equals(row.A, factionA, StringComparison.Ordinal)
                        && string.Equals(row.B, factionB, StringComparison.Ordinal))
                    || (string.Equals(row.A, factionB, StringComparison.Ordinal)
                        && string.Equals(row.B, factionA, StringComparison.Ordinal)))
                {
                    return row.Relation;
                }
            }

            return FactionRelation.Neutral;
        }

        /// <summary>Relation of a tier to a faction, falling back to the tier's owning faction.</summary>
        public static FactionRelation GetForTier(string tierId, string factionId)
        {
            if (string.IsNullOrEmpty(factionId))
            {
                return FactionRelation.Neutral;
            }

            for (int i = 0; i < TierRows.Length; i++)
            {
                Row row = TierRows[i];
                if (string.Equals(row.A, tierId, StringComparison.Ordinal)
                    && string.Equals(row.B, factionId, StringComparison.Ordinal))
                {
                    return row.Relation;
                }
            }

            return Get(FactionTiers.FactionOf(tierId), factionId);
        }

        /// <summary>
        /// Relation between two tiers: a tier-level row wins in either order, otherwise the relation of
        /// their owning factions. Two tiers of the same faction are allied.
        /// </summary>
        public static FactionRelation GetBetweenTiers(string tierA, string tierB)
        {
            string factionOfA = FactionTiers.FactionOf(tierA);
            string factionOfB = FactionTiers.FactionOf(tierB);

            for (int i = 0; i < TierRows.Length; i++)
            {
                Row row = TierRows[i];
                if ((string.Equals(row.A, tierA, StringComparison.Ordinal)
                        && string.Equals(row.B, factionOfB, StringComparison.Ordinal))
                    || (string.Equals(row.A, tierB, StringComparison.Ordinal)
                        && string.Equals(row.B, factionOfA, StringComparison.Ordinal)))
                {
                    return row.Relation;
                }
            }

            return Get(factionOfA, factionOfB);
        }
    }
}
