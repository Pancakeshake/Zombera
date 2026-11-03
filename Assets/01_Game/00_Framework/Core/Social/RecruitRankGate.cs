// Scope: refuses recruiting a faction member whose world-start sub-group and rank outrank the recruitable level.
using Zombera.Factions;

namespace Zombera.Social
{
    /// <summary>
    ///     Recruit gate for faction rank: a profile without a faction has nothing to outrank, so it is never
    ///     refused; a profile whose world-start tier (<see cref="NpcProfile.BaseTierId" />) and world-start rank
    ///     (<see cref="NpcProfile.BaseRank" />) are above the recruitable level is refused. It reads the base
    ///     values, never the current <see cref="NpcProfile.Rank" />, so a promotion cannot change the answer.
    /// </summary>
    public static class RecruitRankGate
    {
        /// <summary>UI-ready refusal reason, in the same style as the other <see cref="RecruitService" /> reasons.</summary>
        public const string RefusalReason = "Won't take orders from you";

        /// <summary>
        ///     True when the profile has a faction and its base tier and base rank are not recruitable; false
        ///     for a null profile or one without a faction.
        /// </summary>
        public static bool Refuses(NpcProfile profile)
        {
            if (profile == null) return false;
            if (!profile.HasFaction) return false;

            return !RankTierBands.IsRecruitable(profile.BaseTierId, profile.BaseRank);
        }
    }
}
