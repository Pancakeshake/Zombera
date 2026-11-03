// ResolveHit: split, spill, cripple, knockout, crit and downed rules.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class ResolveHitTests
    {
        [TearDown]
        public void ResetBleedSkillBonus()
        {
            HealthTuning.BleedSkillBonus = 0.25f;
        }

        [Test]
        public void AttackerSkillScalesBleedForConsciousOutAndExplosiveHits()
        {
            HealthTuning.BleedSkillBonus = 0.5f;
            uint rng = 1u;

            WoundProfile blade = WoundProfiles.Get(WoundKind.Blade);
            VitalsState conscious = TestHelp.Vitals();
            HitOutcome consciousOutcome = HealthRules.ResolveHit(conscious,
                TestHelp.Hit(10f, WoundKind.Blade, BodyPart.Torso, skill01: 1f), ref rng);
            float consciousWound = 10f * (1f - blade.StunShare);
            float consciousBleed = consciousWound * blade.BleedPerWound * 1.5f;
            Assert.AreEqual(consciousBleed, consciousOutcome.BleedAdded, TestHelp.Tol);
            Assert.AreEqual(consciousBleed, conscious.BleedRate, TestHelp.Tol);

            WoundProfile blunt = WoundProfiles.Get(WoundKind.Blunt);
            VitalsState downed = TestHelp.Vitals();
            downed.IsOut = true;
            downed.OutMinSeconds = 1000f;
            HitOutcome downedOutcome = HealthRules.ResolveHit(downed,
                TestHelp.Hit(10f, WoundKind.Blunt, BodyPart.Torso, skill01: 1f), ref rng);
            float downedWound = (10f * (1f - blunt.StunShare) + 10f * blunt.StunShare
                * HealthTuning.DownedStunAsWound) * blunt.DownedMultiplier;
            float downedBleed = downedWound * blunt.BleedPerWound * 1.5f;
            Assert.AreEqual(downedBleed, downedOutcome.BleedAdded, TestHelp.Tol);

            WoundProfile explosive = WoundProfiles.Get(WoundKind.Explosive);
            VitalsState blast = TestHelp.Vitals();
            HitOutcome blastOutcome = HealthRules.ResolveHit(blast,
                TestHelp.Hit(50f, WoundKind.Explosive, BodyPart.None, skill01: 1f), ref rng);
            float blastWound = 50f * (1f - explosive.StunShare);
            float blastBleed = blastWound * explosive.BleedPerWound * 1.5f;
            Assert.AreEqual(blastBleed, blastOutcome.BleedAdded, 1e-3f);
            Assert.AreEqual(blastBleed, blast.BleedRate, 1e-3f);
        }

        [Test]
        public void ZeroDamageIsIgnoredAndChangesNothing()
        {
            VitalsState s = TestHelp.Vitals(0.5f);
            s.BloodLost = 10f;
            s.BleedRate = 0.5f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s, TestHelp.Hit(0f, WoundKind.Blade, BodyPart.Torso), ref rng);
            Assert.IsTrue(outcome.Ignored);
            Assert.AreEqual(10f, s.BloodLost, TestHelp.Tol);
            Assert.AreEqual(0.5f, s.BleedRate, TestHelp.Tol);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.IsFalse(outcome.KnockedOut);
            Assert.IsFalse(outcome.Died);
        }

        [Test]
        public void DeadTargetIsIgnored()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsDead = true;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s, TestHelp.Hit(100f, WoundKind.Blade, BodyPart.Head), ref rng);
            Assert.IsTrue(outcome.Ignored);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
        }

        [Test]
        public void BluntTorsoSplitsIntoWoundAndStun()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s, TestHelp.Hit(10f, WoundKind.Blunt, BodyPart.Torso), ref rng);
            Assert.AreEqual(4f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(6f, s.Stun[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(4f, outcome.WoundDealt, TestHelp.Tol);
            Assert.AreEqual(6f, outcome.StunDealt, TestHelp.Tol);
            Assert.AreEqual(0.007f, outcome.BleedAdded, TestHelp.Tol);
            Assert.AreEqual(0.007f, s.BleedRate, TestHelp.Tol);
            Assert.IsFalse(outcome.KnockedOut);
        }

        [Test]
        public void HeadBluntAndUnarmedAddStunShare()
        {
            VitalsState blunt = TestHelp.Vitals();
            uint rng = 1u;
            HealthRules.ResolveHit(blunt, TestHelp.Hit(10f, WoundKind.Blunt, BodyPart.Head), ref rng);
            Assert.AreEqual(2f, blunt.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(8f, blunt.Stun[(int)BodyPart.Head], TestHelp.Tol);

            VitalsState unarmed = TestHelp.Vitals();
            HealthRules.ResolveHit(unarmed, TestHelp.Hit(10f, WoundKind.Unarmed, BodyPart.Head), ref rng);
            Assert.AreEqual(0f, unarmed.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(10f, unarmed.Stun[(int)BodyPart.Head], TestHelp.Tol);
        }

        [Test]
        public void LimbHitSplitsStunBetweenLimbAndTorso()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s, TestHelp.Hit(10f, WoundKind.Blade, BodyPart.LeftArm), ref rng);
            Assert.AreEqual(9f, s.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(0.5f, s.Stun[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(0.5f, s.Stun[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(0.054f, outcome.BleedAdded, TestHelp.Tol);
            Assert.IsFalse(outcome.KnockedOut);
        }

        [Test]
        public void ElectricPutsAllStunOnTheTorso()
        {
            VitalsState head = TestHelp.Vitals();
            uint rng = 1u;
            HealthRules.ResolveHit(head, TestHelp.Hit(20f, WoundKind.Electric, BodyPart.Head), ref rng);
            Assert.AreEqual(0f, head.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(0f, head.Stun[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(20f, head.Stun[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(0f, head.BleedRate, TestHelp.Tol);

            VitalsState limb = TestHelp.Vitals();
            HealthRules.ResolveHit(limb, TestHelp.Hit(20f, WoundKind.Electric, BodyPart.LeftArm), ref rng);
            Assert.AreEqual(0f, limb.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(0f, limb.Stun[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(20f, limb.Stun[(int)BodyPart.Torso], TestHelp.Tol);
        }

        [Test]
        public void BleedMultiplierAtOrBelowZeroIsTreatedAsOne()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = 1u;
            HealthRules.ResolveHit(s, TestHelp.Hit(10f, WoundKind.Blade, BodyPart.Torso, bleedMultiplier: 0f), ref rng);
            Assert.AreEqual(0.054f, s.BleedRate, TestHelp.Tol);

            VitalsState doubled = TestHelp.Vitals();
            HealthRules.ResolveHit(doubled, TestHelp.Hit(10f, WoundKind.Blade, BodyPart.Torso, bleedMultiplier: 2f), ref rng);
            Assert.AreEqual(0.108f, doubled.BleedRate, TestHelp.Tol);
        }

        [Test]
        public void LimbWoundSpillsHalfOfTheExcessIntoTheTorso()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s, TestHelp.Hit(200f, WoundKind.Blade, BodyPart.LeftArm), ref rng);
            Assert.AreEqual(70f, s.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(55f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(10f, s.Stun[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(10f, s.Stun[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(180f, outcome.WoundDealt, TestHelp.Tol);
            Assert.AreEqual(1.08f, outcome.BleedAdded, TestHelp.Tol);
            Assert.IsTrue((s.CrippledMask & (1 << (int)BodyPart.LeftArm)) != 0);
            Assert.IsTrue((outcome.NewlyCrippledMask & (1 << (int)BodyPart.LeftArm)) != 0);
            Assert.IsTrue(outcome.KnockedOut);
            Assert.IsFalse(outcome.CritRolled);
        }

        [Test]
        public void AlreadyCrippledLimbIsNotReportedNewAgain()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = 1 << (int)BodyPart.LeftArm;
            s.Wound[(int)BodyPart.LeftArm] = 70f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s, TestHelp.Hit(10f, WoundKind.Blade, BodyPart.LeftArm), ref rng);
            Assert.IsTrue(outcome.NewlyCrippledMask == 0);
            Assert.IsTrue((s.CrippledMask & (1 << (int)BodyPart.LeftArm)) != 0);
            Assert.AreEqual(70f, s.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(4.5f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
        }

        [Test]
        public void DowningHitClampsVitalWoundToFloorMinusOne()
        {
            VitalsState low = TestHelp.Vitals(0f);
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(low,
                TestHelp.Hit(200f, WoundKind.Blunt, BodyPart.Torso, CombatIntent.Subdue), ref rng);
            Assert.IsTrue(outcome.KnockedOut);
            Assert.IsFalse(outcome.Died);
            Assert.IsTrue(outcome.CritRolled);
            Assert.IsFalse(outcome.WasCrit);
            Assert.IsTrue(low.IsOut);
            Assert.IsTrue(low.OutCause == KnockoutCause.Trauma);
            Assert.AreEqual(60f, low.OutMinSeconds, TestHelp.Tol);
            Assert.AreEqual(66.5f, low.Wound[(int)BodyPart.Torso], TestHelp.Tol);

            VitalsState tough = TestHelp.Vitals(1f);
            HealthRules.ResolveHit(tough, TestHelp.Hit(300f, WoundKind.Blunt, BodyPart.Torso,
                CombatIntent.Subdue), ref rng);
            Assert.AreEqual(89f, tough.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(30f, tough.OutMinSeconds, TestHelp.Tol);
        }

        [Test]
        public void ForcedCritKillsOnTheDowningHit()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(200f, WoundKind.Bullet, BodyPart.Head, forceCrit: true), ref rng);
            Assert.IsTrue(outcome.CritRolled);
            Assert.IsTrue(outcome.WasCrit);
            Assert.IsTrue(outcome.Died);
            Assert.IsTrue(outcome.DeathCause == DeathCause.Critical);
            Assert.IsTrue(s.IsDead);
            Assert.IsTrue(s.DeathCause == DeathCause.Critical);
            Assert.IsFalse(outcome.KnockedOut);
        }

        [Test]
        public void FailedCritKnocksOutAndClamps()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = TestHelp.SeedWithFirstRollAbove(0.5f);
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(200f, WoundKind.Bullet, BodyPart.Head), ref rng);
            Assert.IsTrue(outcome.CritRolled);
            Assert.IsFalse(outcome.WasCrit);
            Assert.IsFalse(outcome.Died);
            Assert.IsTrue(outcome.KnockedOut);
            Assert.AreEqual(51.5f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
        }

        [Test]
        public void LowBloodKnocksOutWithBloodLossCauseAndNoCritRoll()
        {
            VitalsState s = TestHelp.Vitals();
            s.BloodLost = 61f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(1f, WoundKind.Blade, BodyPart.Torso), ref rng);
            Assert.IsTrue(outcome.KnockedOut);
            Assert.IsTrue(outcome.KnockoutCause == KnockoutCause.BloodLoss);
            Assert.IsTrue(s.OutCause == KnockoutCause.BloodLoss);
            Assert.IsFalse(outcome.CritRolled);
            Assert.AreEqual(60f, s.OutMinSeconds, TestHelp.Tol);
        }

        [Test]
        public void RecentWakeUsesShorterKnockoutMinimum()
        {
            CheckMinimum(0f, HealthTuning.InitialSecondsSinceWake, 60f);
            CheckMinimum(0f, 10f, 45f);
            CheckMinimum(1f, HealthTuning.InitialSecondsSinceWake, 30f);
            CheckMinimum(1f, 10f, 20f);
        }

        private static void CheckMinimum(float con, float secondsSinceWake, float expected)
        {
            VitalsState s = TestHelp.Vitals(con);
            s.SecondsSinceWake = secondsSinceWake;
            uint rng = 1u;
            HealthRules.ResolveHit(s, TestHelp.Hit(200f, WoundKind.Blunt, BodyPart.Torso,
                CombatIntent.Subdue), ref rng);
            Assert.IsTrue(s.IsOut);
            Assert.AreEqual(expected, s.OutMinSeconds, TestHelp.Tol);
        }

        [Test]
        public void DownedTargetUsesDownedMultiplierAndAddsNoStun()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(10f, WoundKind.Blunt, BodyPart.Torso), ref rng);
            Assert.AreEqual(4.125f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(0f, s.Stun[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(4.125f, outcome.WoundDealt, TestHelp.Tol);
            Assert.AreEqual(0f, outcome.StunDealt, TestHelp.Tol);
            Assert.AreEqual(0.00721875f, outcome.BleedAdded, TestHelp.Tol);
            Assert.IsFalse(outcome.KnockedOut);
            Assert.IsFalse(outcome.Died);
        }

        [Test]
        public void DamageWhileOutPastTheFloorKills()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            s.Wound[(int)BodyPart.Torso] = 66f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(10f, WoundKind.Blunt, BodyPart.Torso), ref rng);
            Assert.IsTrue(outcome.Died);
            Assert.IsTrue(outcome.DeathCause == DeathCause.DamageWhileOut);
            Assert.IsTrue(s.IsDead);
            Assert.IsTrue(s.DeathCause == DeathCause.DamageWhileOut);
        }

        [Test]
        public void ElectricCannotKillADownedTarget()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(1000f, WoundKind.Electric, BodyPart.Head), ref rng);
            Assert.AreEqual(0f, outcome.WoundDealt, TestHelp.Tol);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.IsFalse(outcome.Died);
            Assert.IsFalse(s.IsDead);
        }

        [Test]
        public void ExplosiveWithNoPartSplitsAcrossSixParts()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(50f, WoundKind.Explosive, BodyPart.None), ref rng);
            Assert.IsTrue(outcome.Part == BodyPart.Torso);
            Assert.AreEqual(14f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(4.2f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(4.2f, s.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(4.2f, s.Wound[(int)BodyPart.RightLeg], TestHelp.Tol);
            Assert.AreEqual(9.6f, s.Stun[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(1.8f, s.Stun[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(0.9f, s.Stun[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(35f, outcome.WoundDealt, TestHelp.Tol);
            Assert.AreEqual(15f, outcome.StunDealt, TestHelp.Tol);
            Assert.AreEqual(0.28f, outcome.BleedAdded, TestHelp.Tol);
            Assert.IsFalse(outcome.KnockedOut);
        }

        [Test]
        public void ExplosiveForceCritKillsWhenAVitalGoesDown()
        {
            VitalsState s = TestHelp.Vitals();
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(100f, WoundKind.Explosive, BodyPart.None, forceCrit: true), ref rng);
            Assert.IsTrue(outcome.CritRolled);
            Assert.IsTrue(outcome.WasCrit);
            Assert.IsTrue(outcome.Died);
            Assert.IsTrue(outcome.DeathCause == DeathCause.Critical);
        }

        [Test]
        public void LimbHitNeverRollsACritEvenWhenBloodKnocksOut()
        {
            VitalsState s = TestHelp.Vitals();
            s.BloodLost = 61f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(1f, WoundKind.Blade, BodyPart.LeftArm), ref rng);
            Assert.IsTrue(outcome.KnockedOut);
            Assert.IsFalse(outcome.CritRolled);
            Assert.IsTrue(outcome.KnockoutCause == KnockoutCause.BloodLoss);
        }

        [Test]
        public void NonePartResolvesFromStyle()
        {
            VitalsState s = TestHelp.Vitals();
            HitInput hit = TestHelp.Hit(5f, WoundKind.Blunt, BodyPart.None);
            hit.Style = HitStyle.LowSweep;
            uint rng = 123u;
            HitOutcome outcome = HealthRules.ResolveHit(s, hit, ref rng);
            Assert.IsTrue(outcome.Part == BodyPart.Torso || BodyPartTable.IsLimb(outcome.Part));
            float total = 0f;
            for (int i = 0; i < BodyPartTable.Count; i++) total += s.Wound[i];
            Assert.IsTrue(total > 0f);
        }

        [Test]
        public void LimbHitWhileOutCripplesAndReportsNewlyCrippled()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(30f, WoundKind.Blade, BodyPart.LeftArm), ref rng);
            int bit = 1 << (int)BodyPart.LeftArm;
            Assert.IsTrue((s.CrippledMask & bit) != 0);
            Assert.IsTrue((outcome.NewlyCrippledMask & bit) != 0);
            Assert.IsFalse(outcome.Died);
        }

        [Test]
        public void ExplosiveWhileOutCripplesEveryDownedLimb()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            uint rng = 1u;
            HitOutcome outcome = HealthRules.ResolveHit(s,
                TestHelp.Hit(300f, WoundKind.Explosive, BodyPart.None), ref rng);
            int limbs = (1 << (int)BodyPart.LeftArm) | (1 << (int)BodyPart.RightArm)
                | (1 << (int)BodyPart.LeftLeg) | (1 << (int)BodyPart.RightLeg);
            Assert.IsTrue((s.CrippledMask & limbs) == limbs);
            Assert.IsTrue((outcome.NewlyCrippledMask & limbs) == limbs);
            Assert.IsTrue(outcome.Died);
        }
    }
}
