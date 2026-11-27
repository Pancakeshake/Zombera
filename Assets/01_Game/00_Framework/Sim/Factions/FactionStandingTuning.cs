// FactionStandingTuning.cs
// Scope: author-revisable weights for every standing event. Defaults (Wanted Police proposal, 2026-11-03);
// the user may revise. Callers must not mutate a shared instance: use CreateDefault.

namespace Zombera.Factions
{
    /// <summary>Weights used to turn standing events into per-faction standing deltas.</summary>
    public sealed class FactionStandingTuning
    {
        public int QuestMaxMagnitude = 15;
        public int ZombieKillsPerPoint = 10;
        public int ZombieDailyCap = 5;
        public int HealPoints = 2;
        public int HealDailyCap = 6;
        public int BountyPaid = 5;
        public int Intimidated = -5;
        public int AttackedBase = -2;
        public int KilledBase = -5;
        public int AssassinationFailedBase = -15;
        public int TheftFromMember = -3;
        public int SiteTheftOrTrespass = -5;
        public float TierFactorPolice = 1f;
        public float TierFactorArmy = 1.5f;
        public float TierFactorSpecOps = 2f;
        public float TierFactorOther = 1f;
        public int RankFactorRankAndFile = 1;
        public int RankFactorLieutenant = 2;
        public int RankFactorVice = 4;
        public int RankFactorLeader = 8;

        /// <summary>A fresh default tuning instance; every call returns a new, caller-owned object.</summary>
        public static FactionStandingTuning CreateDefault()
        {
            return new FactionStandingTuning();
        }
    }
}
