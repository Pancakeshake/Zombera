// FactionStandingMath.cs
// Scope: pure math that turns a tuning row and an event into a standing delta. No Unity, no allocation.

using System;

namespace Zombera.Factions
{
    /// <summary>Pure standing arithmetic; the only place the tuning weights are applied.</summary>
    public static class FactionStandingMath
    {
        /// <summary>Tier multiplier: police officer, army, spec ops; everything else (including null) is other.</summary>
        public static float TierFactor(FactionStandingTuning t, string tierId)
        {
            if (t == null)
            {
                return 1f;
            }

            switch (tierId)
            {
                case FactionTierIds.PoliceOfficer:
                    return t.TierFactorPolice;
                case FactionTierIds.GovernmentArmy:
                    return t.TierFactorArmy;
                case FactionTierIds.GovernmentSpecOps:
                    return t.TierFactorSpecOps;
                default:
                    return t.TierFactorOther;
            }
        }

        /// <summary>Rank multiplier for the victim.</summary>
        public static int RankFactor(FactionStandingTuning t, FactionRank rank)
        {
            if (t == null)
            {
                return 1;
            }

            switch (rank)
            {
                case FactionRank.Lieutenant:
                    return t.RankFactorLieutenant;
                case FactionRank.Vice:
                    return t.RankFactorVice;
                case FactionRank.Leader:
                    return t.RankFactorLeader;
                default:
                    return t.RankFactorRankAndFile;
            }
        }

        /// <summary>Delta for a non-quest, non-zombie kind; quest and zombie kinds return 0 here.</summary>
        public static int Delta(
            FactionStandingTuning t,
            StandingEventKind kind,
            string tierId,
            FactionRank rank)
        {
            if (t == null)
            {
                return 0;
            }

            float tier = TierFactor(t, tierId);
            int rankFactor = RankFactor(t, rank);

            switch (kind)
            {
                case StandingEventKind.Attacked:
                    return RoundToInt(t.AttackedBase * tier * rankFactor);
                case StandingEventKind.Killed:
                    return RoundToInt(t.KilledBase * tier * rankFactor);
                case StandingEventKind.AssassinationFailed:
                    return RoundToInt(t.AssassinationFailedBase * rankFactor);
                case StandingEventKind.MemberHealed:
                    return t.HealPoints;
                case StandingEventKind.BountyPaid:
                    return t.BountyPaid;
                case StandingEventKind.Intimidated:
                    return t.Intimidated;
                case StandingEventKind.TheftFromMember:
                    return t.TheftFromMember;
                case StandingEventKind.SiteTheftOrTrespass:
                    return t.SiteTheftOrTrespass;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Quest delta: clamped magnitude, positive when completed and negative when failed.
        /// </summary>
        public static int QuestDelta(FactionStandingTuning t, bool completed, int amount)
        {
            if (t == null)
            {
                return 0;
            }

            long magnitude = amount < 0 ? -(long)amount : amount;
            int cap = t.QuestMaxMagnitude < 0 ? 0 : t.QuestMaxMagnitude;
            if (magnitude > cap)
            {
                magnitude = cap;
            }

            int value = (int)magnitude;
            return completed ? value : -value;
        }

        private static int RoundToInt(float value)
        {
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }
    }
}
