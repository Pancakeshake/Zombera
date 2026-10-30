// OfficerDecisionModel: the pure brain for one responding officer. Given the situation flattened by the host it
// selects exactly one action, the weapon tier that action is performed with, and (for Search) a deterministic
// point from SearchModel. No Unity types, no allocation, no RNG.
namespace Zombera.Wanted
{
    public enum OfficerAction
    {
        Approach = 0,
        StopAndTalk = 1,
        Arrest = 2,
        Engage = 3,
        Search = 4,
        FightZombie = 5,
        Retreat = 6,
        Despawn = 7
    }

    /// <summary>Everything the decision needs; the host fills it once per officer tick.</summary>
    public struct OfficerSituation
    {
        public int Stars;
        public float DistanceToTarget;
        public bool HasLineOfSight;
        public bool TargetArmed;
        public bool TargetFleeing;
        public bool TargetSurrendered;
        public bool NearbyZombie;
        public float ZombieDistance;
        public float OfficerHealth01;
        public float SearchAnchorX;
        public float SearchAnchorZ;
        public float SearchRadius;
        public int SearchPointIndex;
    }

    public struct OfficerDecision
    {
        public OfficerAction Action;
        public OfficerWeaponTier WeaponTier;
        public float SearchPointX;
        public float SearchPointZ;
    }

    public static class OfficerDecisionModel
    {
        /// <summary>
        ///     Priority: despawn, retreat, zombie, then the star-driven package. Below the shoot-on-sight
        ///     threshold the officer closes and stops; at and above it the officer engages when it can see the
        ///     target and searches when it cannot.
        /// </summary>
        public static OfficerDecision Decide(in OfficerSituation situation, WantedTuning tuning)
        {
            var decision = new OfficerDecision
            {
                Action = OfficerAction.Despawn,
                WeaponTier = OfficerWeaponTierModel.TierForStars(situation.Stars, tuning)
            };
            if (tuning == null) return decision;

            if (ShouldDespawn(in situation, tuning)) return decision;
            decision.Action = NextAction(in situation, tuning, out bool needsSearchPoint);
            if (needsSearchPoint) FillSearchPoint(in situation, tuning, ref decision);
            return decision;
        }

        private static bool ShouldDespawn(in OfficerSituation situation, WantedTuning tuning)
        {
            if (situation.Stars <= 0) return true;
            return situation.DistanceToTarget > tuning.OfficerDespawnDistanceMeters;
        }

        private static OfficerAction NextAction(in OfficerSituation situation, WantedTuning tuning,
            out bool needsSearchPoint)
        {
            needsSearchPoint = false;
            if (ShouldRetreat(in situation, tuning)) return OfficerAction.Retreat;
            if (ZombieFirst(in situation, tuning)) return OfficerAction.FightZombie;

            if (OfficerWeaponTierModel.ShootsOnSight(situation.Stars, tuning))
                return ShootingAction(in situation, out needsSearchPoint);

            if (ShouldArrest(in situation, tuning)) return OfficerAction.Arrest;
            if (ShouldStop(in situation, tuning)) return OfficerAction.StopAndTalk;
            if (!situation.HasLineOfSight) return SearchAction(out needsSearchPoint);
            return OfficerAction.Approach;
        }

        private static bool ShouldRetreat(in OfficerSituation situation, WantedTuning tuning)
        {
            if (situation.OfficerHealth01 > tuning.OfficerRetreatHealth01) return false;
            if (situation.NearbyZombie && situation.ZombieDistance <= tuning.OfficerRetreatDistanceMeters)
                return true;
            return situation.TargetArmed && situation.DistanceToTarget <= tuning.OfficerRetreatDistanceMeters;
        }

        private static bool ZombieFirst(in OfficerSituation situation, WantedTuning tuning)
        {
            if (!situation.NearbyZombie) return false;
            if (situation.ZombieDistance > tuning.OfficerZombieRadiusMeters) return false;
            if (!OfficerWeaponTierModel.ShootsOnSight(situation.Stars, tuning)) return true;
            return situation.ZombieDistance <= situation.DistanceToTarget;
        }

        private static OfficerAction ShootingAction(in OfficerSituation situation, out bool needsSearchPoint)
        {
            if (situation.HasLineOfSight)
            {
                needsSearchPoint = false;
                return OfficerAction.Engage;
            }
            return SearchAction(out needsSearchPoint);
        }

        private static OfficerAction SearchAction(out bool needsSearchPoint)
        {
            needsSearchPoint = true;
            return OfficerAction.Search;
        }

        private static bool ShouldArrest(in OfficerSituation situation, WantedTuning tuning)
        {
            if (situation.TargetSurrendered && situation.DistanceToTarget <= tuning.OfficerStopRadiusMeters)
                return true;
            if (situation.Stars != tuning.OfficerShootOnSightStars - 1) return false;
            return situation.HasLineOfSight && situation.DistanceToTarget <= tuning.OfficerArrestRadiusMeters;
        }

        private static bool ShouldStop(in OfficerSituation situation, WantedTuning tuning)
        {
            if (situation.Stars > 2) return false;
            if (situation.TargetFleeing) return false;
            if (!situation.HasLineOfSight) return false;
            return situation.DistanceToTarget <= tuning.OfficerStopRadiusMeters;
        }

        private static void FillSearchPoint(in OfficerSituation situation, WantedTuning tuning,
            ref OfficerDecision decision)
        {
            float radius = situation.SearchRadius > 0f
                ? situation.SearchRadius
                : SearchModel.Radius(0f, tuning);
            SearchModel.PointAt(situation.SearchAnchorX, situation.SearchAnchorZ, situation.SearchPointIndex,
                radius, out float x, out float z);
            decision.SearchPointX = x;
            decision.SearchPointZ = z;
        }
    }
}
