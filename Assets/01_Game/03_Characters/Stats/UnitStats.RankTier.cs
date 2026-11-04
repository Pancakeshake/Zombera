// Scope: applies a rank stat band (PLAN §11d) after the person roll, replacing only the in-band keys.
using Zombera.Factions;

namespace Zombera.Characters
{
    public sealed partial class UnitStats
    {
        /// <summary>
        ///     Rolls and applies the (tier, <paramref name="baseRank" />) band at 0 XP. False when the cell is not
        ///     Banded or the person id is negative, which leaves this unit unchanged. There is no cap at 50: a
        ///     band may reach 100.
        /// </summary>
        /// <remarks>
        ///     Call it AFTER <see cref="ApplyPersonBlock" />: the band overwrites only the in-band keys and the
        ///     §9 roll keeps the rest. It goes through <see cref="SetStatProgress" />, the load path, so it never
        ///     raises <see cref="SkillLeveled" />.
        /// </remarks>
        public bool ApplyRankTier(int personId, int worldSeed, string tierId, FactionRank baseRank)
        {
            var block = RankTierRoll.Roll(personId, worldSeed, tierId, baseRank);
            if (block.IsEmpty) return false;

            for (var i = 0; i < RankTierRoll.InBandKeyCount; i++)
            {
                var keyValue = RankTierRoll.InBandKey(i);
                var key = (UnitStatKey)keyValue;
                if (!UnitStatCatalog.IsTrainable(key)) continue;

                SetStatProgress(key, block[keyValue], 0f);
            }

            return true;
        }
    }
}
