// Tick: clotting, bleed-out, recovery, cripple restore, knockout and waking.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class TickTests
    {
        [Test]
        public void ClottingHalvesBleedRateEveryHalfLife()
        {
            VitalsState normal = TestHelp.Vitals(0f);
            normal.BleedRate = 0.1f;
            HealthRules.Tick(normal, 120f, 0f);
            Assert.AreEqual(0.05f, normal.BleedRate, 1e-5f);
            Assert.AreEqual(12f, normal.BloodLost, 1e-4f);

            VitalsState tough = TestHelp.Vitals(1f);
            tough.BleedRate = 0.1f;
            HealthRules.Tick(tough, 60f, 0f);
            Assert.AreEqual(0.05f, tough.BleedRate, 1e-5f);
            Assert.AreEqual(6f, tough.BloodLost, 1e-4f);
        }

        [Test]
        public void ClottingStopsBelowTheThreshold()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.BleedRate = 0.0101f;
            HealthRules.Tick(s, 10f, 0f);
            Assert.AreEqual(0f, s.BleedRate, 0f);
        }

        [Test]
        public void BleedOutLineScalesWithConstitution()
        {
            VitalsState frail = TestHelp.Vitals(0f);
            frail.BloodLost = 100f;
            TickOutcome frailOutcome = HealthRules.Tick(frail, 0.1f, 0f);
            Assert.IsTrue(frailOutcome.Died);
            Assert.IsTrue(frailOutcome.DeathCause == DeathCause.BleedOut);
            Assert.IsTrue(frail.IsDead);

            VitalsState tough = TestHelp.Vitals(1f);
            tough.BloodLost = 100f;
            TickOutcome toughOutcome = HealthRules.Tick(tough, 0.1f, 0f);
            Assert.IsFalse(toughOutcome.Died);
            Assert.IsFalse(tough.IsDead);
            Assert.IsTrue(tough.IsOut);
            Assert.IsTrue(tough.OutCause == KnockoutCause.BloodLoss);

            VitalsState toughDead = TestHelp.Vitals(1f);
            toughDead.BloodLost = 140f;
            TickOutcome deadOutcome = HealthRules.Tick(toughDead, 0.1f, 0f);
            Assert.IsTrue(deadOutcome.Died);
            Assert.IsTrue(deadOutcome.DeathCause == DeathCause.BleedOut);
        }

        [Test]
        public void StunRecoversPerSecondAndFloorsAtZero()
        {
            VitalsState normal = TestHelp.Vitals(0f);
            normal.Stun[(int)BodyPart.Head] = 10f;
            HealthRules.Tick(normal, 2f, 0f);
            Assert.AreEqual(8f, normal.Stun[(int)BodyPart.Head], TestHelp.Tol);

            VitalsState tough = TestHelp.Vitals(1f);
            tough.Stun[(int)BodyPart.Head] = 10f;
            HealthRules.Tick(tough, 2f, 0f);
            Assert.AreEqual(6f, tough.Stun[(int)BodyPart.Head], TestHelp.Tol);

            VitalsState tiny = TestHelp.Vitals(0f);
            tiny.Stun[(int)BodyPart.Head] = 0.5f;
            HealthRules.Tick(tiny, 2f, 0f);
            Assert.AreEqual(0f, tiny.Stun[(int)BodyPart.Head], TestHelp.Tol);
        }

        [Test]
        public void OutAndNotBleedingHealsHeadAndTorso()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            s.Wound[(int)BodyPart.Head] = 10f;
            s.Wound[(int)BodyPart.Torso] = 10f;
            HealthRules.Tick(s, 4f, 0f);
            Assert.AreEqual(9f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(9f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.IsTrue(s.IsOut);
        }

        [Test]
        public void OutHealingStillUsesTheNormalLimbRate()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            s.Wound[(int)BodyPart.LeftArm] = 10f;
            HealthRules.Tick(s, 0f, 1f);
            Assert.AreEqual(6.5f, s.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.IsTrue(s.IsOut);
        }

        [Test]
        public void OutDoesNotHealWhileBleeding()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsOut = true;
            s.OutMinSeconds = 1000f;
            s.BleedRate = 0.1f;
            s.Wound[(int)BodyPart.Head] = 10f;
            HealthRules.Tick(s, 0.1f, 0f);
            Assert.AreEqual(10f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
        }

        [Test]
        public void ConsciousWoundsHealPerGameHourAndBloodRegenerates()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.Wound[(int)BodyPart.Head] = 10f;
            s.Wound[(int)BodyPart.Torso] = 10f;
            s.Wound[(int)BodyPart.LeftArm] = 10f;
            s.BloodLost = 10f;
            HealthRules.Tick(s, 0f, 1f);
            Assert.AreEqual(6.5f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(5.5f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(6.5f, s.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(5f, s.BloodLost, TestHelp.Tol);
        }

        [Test]
        public void BloodRegenerationFloorsAtZero()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.BloodLost = 3f;
            HealthRules.Tick(s, 0f, 1f);
            Assert.AreEqual(0f, s.BloodLost, TestHelp.Tol);
        }

        [Test]
        public void CrippledLimbRestoresOnlyAboveThirtyPercent()
        {
            int bit = 1 << (int)BodyPart.LeftArm;
            VitalsState healed = TestHelp.Vitals(0f);
            healed.CrippledMask = bit;
            healed.SplintedMask = bit;
            healed.Wound[(int)BodyPart.LeftArm] = 20f;
            TickOutcome outcome = HealthRules.Tick(healed, 0f, 0f);
            Assert.IsTrue((outcome.RestoredMask & bit) != 0);
            Assert.IsTrue((healed.CrippledMask & bit) == 0);
            Assert.IsTrue((healed.SplintedMask & bit) == 0);

            VitalsState notYet = TestHelp.Vitals(0f);
            notYet.CrippledMask = bit;
            notYet.Wound[(int)BodyPart.LeftArm] = 25f;
            TickOutcome blocked = HealthRules.Tick(notYet, 0f, 0f);
            Assert.IsTrue((blocked.RestoredMask & bit) == 0);
            Assert.IsTrue((notYet.CrippledMask & bit) != 0);
        }

        [Test]
        public void TakedownTimingPassesExactlyAtTheTimerAtFullHp()
        {
            VitalsState s = TestHelp.Vitals(0f);
            HealthRules.ApplyTakedown(s, 30f);
            Assert.IsTrue(s.IsOut);
            Assert.IsTrue(s.OutCause == KnockoutCause.Takedown);
            Assert.AreEqual(30f, s.OutMinSeconds, TestHelp.Tol);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(100f, s.Blood, TestHelp.Tol);

            s.OutElapsed = 29.999f;
            Assert.IsFalse(WakeRules.CanWake(s));
            s.OutElapsed = 30f;
            Assert.IsTrue(WakeRules.CanWake(s));

            s.OutElapsed = 0f;
            TickOutcome before = HealthRules.Tick(s, 29.9f, 0f);
            Assert.IsFalse(before.Woke);
            Assert.IsTrue(s.IsOut);
            TickOutcome after = HealthRules.Tick(s, 0.2f, 0f);
            Assert.IsTrue(after.Woke);
            Assert.IsFalse(s.IsOut);
            Assert.AreEqual(20f, s.GroggyLeft, TestHelp.Tol);
            Assert.AreEqual(0f, s.SecondsSinceWake, TestHelp.Tol);
        }

        [Test]
        public void GroggyCountsDownAndSecondsSinceWakeCountsUp()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.GroggyLeft = 20f;
            s.SecondsSinceWake = 0f;
            HealthRules.Tick(s, 5f, 0f);
            Assert.AreEqual(15f, s.GroggyLeft, TestHelp.Tol);
            Assert.AreEqual(5f, s.SecondsSinceWake, TestHelp.Tol);
            HealthRules.Tick(s, 100f, 0f);
            Assert.AreEqual(0f, s.GroggyLeft, TestHelp.Tol);
            Assert.AreEqual(105f, s.SecondsSinceWake, TestHelp.Tol);
        }

        [Test]
        public void WakeGateAcceptsNegativeBloodForToughConstitution()
        {
            VitalsState tough = TestHelp.Vitals(1f);
            tough.IsOut = true;
            tough.OutMinSeconds = 60f;
            tough.OutElapsed = 100f;
            tough.BloodLost = 110f;
            TickOutcome outcome = HealthRules.Tick(tough, 0.1f, 0f);
            Assert.IsTrue(outcome.Woke);
            Assert.IsFalse(tough.IsOut);
            Assert.IsTrue(tough.GroggyLeft > 0f);

            VitalsState tooLow = TestHelp.Vitals(1f);
            tooLow.IsOut = true;
            tooLow.OutMinSeconds = 60f;
            tooLow.OutElapsed = 100f;
            tooLow.BloodLost = 125f;
            Assert.IsFalse(WakeRules.CanWake(tooLow));
        }

        [Test]
        public void WakeGateRejectsAVitalBelowFivePercent()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsOut = true;
            s.OutElapsed = 100f;
            s.OutMinSeconds = 0f;
            s.Wound[(int)BodyPart.Head] = 33.3f;
            Assert.IsFalse(WakeRules.CanWake(s));
        }

        [Test]
        public void PassesVitalsIsTheThreeVitalChecksWithoutTheTimer()
        {
            VitalsState full = TestHelp.Vitals(0f);
            full.IsOut = true;
            full.OutMinSeconds = 60f;
            full.OutElapsed = 0f;
            Assert.IsTrue(WakeRules.PassesVitals(full));
            Assert.IsFalse(WakeRules.CanWake(full));

            VitalsState lowHead = TestHelp.Vitals(0f);
            lowHead.Wound[(int)BodyPart.Head] = 34f;
            Assert.IsFalse(WakeRules.PassesVitals(lowHead));

            VitalsState lowTorso = TestHelp.Vitals(0f);
            lowTorso.Wound[(int)BodyPart.Torso] = 43f;
            Assert.IsFalse(WakeRules.PassesVitals(lowTorso));

            VitalsState lowBlood = TestHelp.Vitals(0f);
            lowBlood.BloodLost = 71f;
            Assert.IsFalse(WakeRules.PassesVitals(lowBlood));

            VitalsState tough = TestHelp.Vitals(1f);
            tough.BloodLost = 115f;
            Assert.IsTrue(WakeRules.PassesVitals(tough));

            VitalsState frail = TestHelp.Vitals(0f);
            frail.BloodLost = 115f;
            Assert.IsFalse(WakeRules.PassesVitals(frail));
        }

        [Test]
        public void HeldTickKeepsCountingButNeverWakesEvenPastTheMinimum()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsOut = true;
            s.OutMinSeconds = 1f;
            s.OutElapsed = 100f;
            s.WakeHeldExternally = true;

            TickOutcome outcome = HealthRules.Tick(s, 0.5f, 0f);
            Assert.IsFalse(outcome.Woke);
            Assert.IsTrue(s.IsOut);
            Assert.AreEqual(100.5f, s.OutElapsed, TestHelp.Tol);
            Assert.AreEqual(0f, s.GroggyLeft, TestHelp.Tol);
        }

        [Test]
        public void CompleteWakeClearsEveryWakeFieldAndReportsBleeding()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsOut = true;
            s.WakeHeldExternally = true;
            s.GroggyLeft = 3f;
            s.SecondsSinceWake = 50f;
            s.BleedRate = 0.1f;

            Assert.IsTrue(HealthRules.CompleteWake(s));
            Assert.IsFalse(s.IsOut);
            Assert.IsFalse(s.WakeHeldExternally);
            Assert.AreEqual(20f, s.GroggyLeft, TestHelp.Tol);
            Assert.AreEqual(0f, s.SecondsSinceWake, TestHelp.Tol);

            VitalsState clean = TestHelp.Vitals(0f);
            clean.IsOut = true;
            Assert.IsFalse(HealthRules.CompleteWake(clean));
        }

        [Test]
        public void TickStartsBloodLossKnockout()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.BloodLost = 61f;
            TickOutcome outcome = HealthRules.Tick(s, 0.1f, 0f);
            Assert.IsTrue(outcome.KnockedOut);
            Assert.IsTrue(s.IsOut);
            Assert.IsTrue(s.OutCause == KnockoutCause.BloodLoss);
            Assert.AreEqual(60f, s.OutMinSeconds, TestHelp.Tol);
        }

        [Test]
        public void TickStartsTraumaKnockoutWhenAVitalIsDown()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.Wound[(int)BodyPart.Head] = 40f;
            TickOutcome outcome = HealthRules.Tick(s, 0.1f, 0f);
            Assert.IsTrue(outcome.KnockedOut);
            Assert.IsTrue(s.IsOut);
            Assert.IsTrue(s.OutCause == KnockoutCause.Trauma);
        }

        [Test]
        public void WakingWhileBleedingWantsSelfTreatment()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsOut = true;
            s.OutMinSeconds = 1f;
            s.OutElapsed = 10f;
            s.BleedRate = 0.1f;
            TickOutcome outcome = HealthRules.Tick(s, 0.1f, 0f);
            Assert.IsTrue(outcome.Woke);
            Assert.IsTrue(outcome.WantsSelfTreatment);
        }

        [Test]
        public void DeadUnitsDoNotTick()
        {
            VitalsState s = TestHelp.Vitals(0f);
            s.IsDead = true;
            s.BloodLost = 200f;
            TickOutcome outcome = HealthRules.Tick(s, 1f, 1f);
            Assert.IsFalse(outcome.Died);
            Assert.IsFalse(outcome.KnockedOut);
            Assert.IsFalse(outcome.Woke);
        }

        [Test]
        public void BleedOutLineMatchesConstitutionFormula()
        {
            Assert.AreEqual(0f, HealthRules.BleedOutLine(TestHelp.Vitals(0f)), TestHelp.Tol);
            Assert.AreEqual(-20f, HealthRules.BleedOutLine(TestHelp.Vitals(0.5f)), TestHelp.Tol);
            Assert.AreEqual(-40f, HealthRules.BleedOutLine(TestHelp.Vitals(1f)), TestHelp.Tol);
        }
    }
}
