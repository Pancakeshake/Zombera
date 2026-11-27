// Scope: exact, deterministic JSON text for FactionRank (PLAN §11c); append only.
using System;

namespace Zombera.Factions
{
    /// <summary>Maps FactionRank to and from the stable lower-camel text stored in profile JSON.</summary>
    public static class FactionRankText
    {
        /// <summary>Returns "rankAndFile", "lieutenant", "vice" or "leader"; unknown values read as "rankAndFile".</summary>
        public static string Format(FactionRank rank)
        {
            switch (rank)
            {
                case FactionRank.Lieutenant:
                    return "lieutenant";
                case FactionRank.Vice:
                    return "vice";
                case FactionRank.Leader:
                    return "leader";
                default:
                    return "rankAndFile";
            }
        }

        /// <summary>Parses the exact lower-camel text (ordinal, case-sensitive); failure yields RankAndFile.</summary>
        public static bool TryParse(string text, out FactionRank rank)
        {
            rank = FactionRank.RankAndFile;
            if (text == null)
            {
                return false;
            }

            if (string.Equals(text, "rankAndFile", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(text, "lieutenant", StringComparison.Ordinal))
            {
                rank = FactionRank.Lieutenant;
                return true;
            }

            if (string.Equals(text, "vice", StringComparison.Ordinal))
            {
                rank = FactionRank.Vice;
                return true;
            }

            if (string.Equals(text, "leader", StringComparison.Ordinal))
            {
                rank = FactionRank.Leader;
                return true;
            }

            return false;
        }
    }
}
