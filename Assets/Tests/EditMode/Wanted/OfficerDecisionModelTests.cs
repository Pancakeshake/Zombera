// Pure tests for OfficerDecisionModel and OfficerWeaponTierModel.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class OfficerDecisionModelTests
    {
        private WantedTuning _tuning;

        [SetUp]
        public void SetUp()
        {
            _tuning = WantedTuning.CreateDefault();
        }

        private static OfficerSituation Situation(int stars, float distance, bool los)
        {
            return new OfficerSituation
            {
                Stars = stars,
                DistanceToTarget = distance,
                HasLineOfSight = los,
                OfficerHealth01 = 1f,
                SearchAnchorX = 10f,
                SearchAnchorZ = -4f,
                SearchRadius = 30f,
                SearchPointIndex = 0
            };
        }

        [Test]
        public void OneStarInsideStopRadius_StopsAndTalks()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(1, 4f, true), _tuning);

            Assert.AreEqual(OfficerAction.StopAndTalk, decision.Action);
            Assert.AreEqual(OfficerWeaponTier.Sidearm, decision.WeaponTier);
        }

        [Test]
        public void OneStarFarAway_Approaches()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(1, 30f, true), _tuning);

            Assert.AreEqual(OfficerAction.Approach, decision.Action);
        }

        [Test]
        public void TwoStarOutsideStopRadius_Approaches()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(2, 7f, true), _tuning);

            Assert.AreEqual(OfficerAction.Approach, decision.Action);
        }

        [Test]
        public void ThreeStarInsideArrestRadius_Arrests()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(3, 2.5f, true), _tuning);

            Assert.AreEqual(OfficerAction.Arrest, decision.Action);
            Assert.AreEqual(OfficerWeaponTier.Sidearm, decision.WeaponTier);
        }

        [Test]
        public void ThreeStarOutsideArrestRadius_Approaches()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(3, 8f, true), _tuning);

            Assert.AreEqual(OfficerAction.Approach, decision.Action);
        }

        [Test]
        public void ArrestBand_IsTheStarBelowTheShootOnSightTuning()
        {
            // Defaults: shoot on sight is 4, so the arrest band is 3 and the behaviour above is unchanged.
            Assert.AreEqual(3, _tuning.OfficerShootOnSightStars - 1);
            Assert.AreEqual(OfficerAction.Arrest, OfficerDecisionModel.Decide(Situation(3, 2.5f, true), _tuning).Action);
            Assert.AreEqual(OfficerAction.StopAndTalk,
                OfficerDecisionModel.Decide(Situation(2, 2.5f, true), _tuning).Action);

            // A tuned threshold moves the band with it instead of leaving a second hardcoded 3.
            _tuning.OfficerShootOnSightStars = 5;
            Assert.AreEqual(OfficerAction.Arrest, OfficerDecisionModel.Decide(Situation(4, 2.5f, true), _tuning).Action);
            Assert.AreEqual(OfficerAction.Approach,
                OfficerDecisionModel.Decide(Situation(3, 2.5f, true), _tuning).Action);
        }

        [Test]
        public void FourStarWithLineOfSight_EngagesWithRifle()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(4, 25f, true), _tuning);

            Assert.AreEqual(OfficerAction.Engage, decision.Action);
            Assert.AreEqual(OfficerWeaponTier.Rifle, decision.WeaponTier);
        }

        [Test]
        public void FiveStarWithLineOfSight_EngagesWithHeavyWeapon()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(5, 25f, true), _tuning);

            Assert.AreEqual(OfficerAction.Engage, decision.Action);
            Assert.AreEqual(OfficerWeaponTier.Heavy, decision.WeaponTier);
        }

        [Test]
        public void FourStarWithoutLineOfSight_Searches()
        {
            OfficerSituation situation = Situation(4, 25f, false);
            situation.SearchPointIndex = 1;
            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.Search, decision.Action);
            Assert.IsTrue(decision.SearchPointX != 10f || decision.SearchPointZ != -4f,
                "a search point must differ from the anchor");
        }

        [Test]
        public void TwoStarWithoutLineOfSight_SearchesFromTheSearchModel()
        {
            OfficerSituation situation = Situation(2, 25f, false);
            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.Search, decision.Action);
            SearchModel.PointAt(situation.SearchAnchorX, situation.SearchAnchorZ, 0, situation.SearchRadius,
                out float x, out float z);
            Assert.AreEqual(x, decision.SearchPointX, 0.0001f);
            Assert.AreEqual(z, decision.SearchPointZ, 0.0001f);
        }

        [Test]
        public void OneStarNearbyZombie_FightsTheZombieFirst()
        {
            OfficerSituation situation = Situation(1, 4f, true);
            situation.NearbyZombie = true;
            situation.ZombieDistance = 5f;

            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.FightZombie, decision.Action);
        }

        [Test]
        public void FourStarZombieFartherThanTarget_StillEngagesTheTarget()
        {
            OfficerSituation situation = Situation(4, 8f, true);
            situation.NearbyZombie = true;
            situation.ZombieDistance = 8.5f;

            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.Engage, decision.Action);
        }

        [Test]
        public void FourStarZombieCloserThanTarget_FightsTheZombie()
        {
            OfficerSituation situation = Situation(4, 20f, true);
            situation.NearbyZombie = true;
            situation.ZombieDistance = 3f;

            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.FightZombie, decision.Action);
        }

        [Test]
        public void ZeroStars_Despawns()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(0, 3f, true), _tuning);

            Assert.AreEqual(OfficerAction.Despawn, decision.Action);
            Assert.AreEqual(OfficerWeaponTier.None, decision.WeaponTier);
        }

        [Test]
        public void TargetBeyondDespawnRange_Despawns()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(
                Situation(2, _tuning.OfficerDespawnDistanceMeters + 1f, true), _tuning);

            Assert.AreEqual(OfficerAction.Despawn, decision.Action);
        }

        [Test]
        public void LowHealthWithNearbyZombie_Retreats()
        {
            OfficerSituation situation = Situation(1, 4f, true);
            situation.OfficerHealth01 = 0.1f;
            situation.NearbyZombie = true;
            situation.ZombieDistance = 4f;

            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.Retreat, decision.Action);
        }

        [Test]
        public void LowHealthAgainstCloseArmedTarget_Retreats()
        {
            OfficerSituation situation = Situation(2, 5f, true);
            situation.OfficerHealth01 = 0.1f;
            situation.TargetArmed = true;

            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.Retreat, decision.Action);
        }

        [Test]
        public void SurrenderedTargetInsideStopRadius_IsArrested()
        {
            OfficerSituation situation = Situation(1, 3f, true);
            situation.TargetSurrendered = true;

            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.Arrest, decision.Action);
        }

        [Test]
        public void FleeingTargetBelowShootThreshold_IsChasedNotStopped()
        {
            OfficerSituation situation = Situation(1, 2f, true);
            situation.TargetFleeing = true;

            OfficerDecision decision = OfficerDecisionModel.Decide(in situation, _tuning);

            Assert.AreEqual(OfficerAction.Approach, decision.Action);
        }

        [Test]
        public void ShootOnSightStartsAtFourStars()
        {
            Assert.IsFalse(OfficerWeaponTierModel.ShootsOnSight(3, _tuning));
            Assert.IsTrue(OfficerWeaponTierModel.ShootsOnSight(4, _tuning));
            Assert.IsTrue(OfficerWeaponTierModel.ShootsOnSight(5, _tuning));
        }

        [Test]
        public void NullTuning_DespawnsInsteadOfThrowing()
        {
            OfficerDecision decision = OfficerDecisionModel.Decide(Situation(4, 1f, true), null);

            Assert.AreEqual(OfficerAction.Despawn, decision.Action);
        }
    }
}
