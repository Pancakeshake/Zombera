// VitalsSaveMapping: model 2 capture/restore and legacy single-health saves.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class VitalsSaveMappingTests
    {
        [Test]
        public void Capture_WritesModelTwoArraysAndFlags()
        {
            VitalsState s = TestHelp.Vitals();
            VitalsSaveData d = VitalsSaveMapping.Capture(s);
            Assert.IsTrue(d.healthModel == VitalsSaveMapping.CurrentModel);
            Assert.IsTrue(d.partWound != null && d.partWound.Length == 6);
            Assert.IsTrue(d.partStun != null && d.partStun.Length == 6);
            Assert.AreEqual(0f, d.koSecondsLeft, TestHelp.Tol);
            Assert.IsFalse(d.dead);
        }

        [Test]
        public void Capture_OutStateWritesSecondsLeftAndCause()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsOut = true;
            s.OutCause = KnockoutCause.Trauma;
            s.OutMinSeconds = 60f;
            s.OutElapsed = 10f;
            s.SplintedMask = 1 << (int)BodyPart.LeftLeg;
            s.BloodLost = 25f;
            s.BleedRate = 0.5f;
            s.Wound[(int)BodyPart.Torso] = 3f;
            s.Stun[(int)BodyPart.Head] = 2f;

            VitalsSaveData d = VitalsSaveMapping.Capture(s);
            Assert.AreEqual(50f, d.koSecondsLeft, TestHelp.Tol);
            Assert.IsTrue(d.koCause == (byte)KnockoutCause.Trauma);
            Assert.IsTrue(d.splinted == s.SplintedMask);
            Assert.AreEqual(25f, d.bloodLost, TestHelp.Tol);
            Assert.AreEqual(0.5f, d.bleedRate, TestHelp.Tol);
            Assert.AreEqual(3f, d.partWound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(2f, d.partStun[(int)BodyPart.Head], TestHelp.Tol);
        }

        [Test]
        public void Capture_OutSecondsLeftNeverDropsBelowMinimum()
        {
            VitalsState s = TestHelp.Vitals();
            s.IsOut = true;
            s.OutMinSeconds = 10f;
            s.OutElapsed = 20f;
            VitalsSaveData d = VitalsSaveMapping.Capture(s);
            Assert.AreEqual(HealthTuning.MinKoSecondsLeft, d.koSecondsLeft, TestHelp.Tol);
        }

        [Test]
        public void Restore_NullDataUsesLegacyTorsoFraction()
        {
            VitalsState s = VitalsSaveMapping.Restore(null, 100f, 0f, 50f);
            Assert.AreEqual(22.5f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(100f, s.Blood, TestHelp.Tol);
            Assert.IsFalse(s.IsDead);
        }

        [Test]
        public void Restore_ModelZeroIsLegacyEvenWhenArraysArePresent()
        {
            var d = new VitalsSaveData
            {
                healthModel = 0,
                partWound = new float[] { 99f, 99f, 99f, 99f, 99f, 99f }
            };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 25f);
            Assert.AreEqual(33.75f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
        }

        [Test]
        public void Restore_LegacyFullHealthLeavesTorsoWhole()
        {
            VitalsState s = VitalsSaveMapping.Restore(null, 100f, 0f, 100f);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.IsFalse(s.IsDead);
        }

        [Test]
        public void Restore_LegacyDeathUsesNoneCause()
        {
            VitalsState s = VitalsSaveMapping.Restore(null, 100f, 0f, 0f);
            Assert.IsTrue(s.IsDead);
            Assert.IsTrue(s.DeathCause == DeathCause.None);
            Assert.AreEqual(45f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
        }

        [Test]
        public void Restore_ModelTwoCopiesArraysMasksBloodAndKnockout()
        {
            var d = new VitalsSaveData
            {
                healthModel = 2,
                partWound = new float[] { 1f, 2f, 3f, 4f, 5f, 6f },
                partStun = new float[] { 0.5f, 0.5f, 0.5f, 0.5f, 0.5f, 0.5f },
                splinted = 1 << (int)BodyPart.LeftLeg,
                bloodLost = 12f,
                bleedRate = 0.5f,
                koSecondsLeft = 30f,
                koCause = (byte)KnockoutCause.BloodLoss,
                dead = false
            };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 999f);
            Assert.AreEqual(1f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(2f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(6f, s.Wound[(int)BodyPart.RightLeg], TestHelp.Tol);
            Assert.AreEqual(0.5f, s.Stun[(int)BodyPart.Head], TestHelp.Tol);
            Assert.IsTrue(s.SplintedMask == d.splinted);
            Assert.AreEqual(88f, s.Blood, TestHelp.Tol);
            Assert.AreEqual(0.5f, s.BleedRate, TestHelp.Tol);
            Assert.IsTrue(s.IsOut);
            Assert.IsTrue(s.OutCause == KnockoutCause.BloodLoss);
            Assert.AreEqual(0f, s.OutElapsed, TestHelp.Tol);
            Assert.AreEqual(30f, s.OutMinSeconds, TestHelp.Tol);
            Assert.IsFalse(s.IsDead);
        }

        [Test]
        public void Restore_ModelTwoNullArraysBecomeZero()
        {
            var d = new VitalsSaveData { healthModel = 2, koSecondsLeft = 0f };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 50f);
            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                Assert.AreEqual(0f, s.Wound[i], TestHelp.Tol);
                Assert.AreEqual(0f, s.Stun[i], TestHelp.Tol);
            }
            Assert.IsFalse(s.IsOut);
        }

        [Test]
        public void Restore_ModelTwoLengthZeroArraysBecomeZero()
        {
            var d = new VitalsSaveData
            {
                healthModel = 2,
                partWound = new float[0],
                partStun = new float[0]
            };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 50f);
            for (int i = 0; i < BodyPartTable.Count; i++)
            {
                Assert.AreEqual(0f, s.Wound[i], TestHelp.Tol);
                Assert.AreEqual(0f, s.Stun[i], TestHelp.Tol);
            }
        }

        [Test]
        public void Restore_ModelTwoShortArraysPadWithZero()
        {
            var d = new VitalsSaveData
            {
                healthModel = 2,
                partWound = new float[] { 10f, 20f },
                partStun = new float[] { 1f }
            };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 50f);
            Assert.AreEqual(10f, s.Wound[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(20f, s.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(0f, s.Wound[(int)BodyPart.LeftArm], TestHelp.Tol);
            Assert.AreEqual(1f, s.Stun[(int)BodyPart.Head], TestHelp.Tol);
            Assert.AreEqual(0f, s.Stun[(int)BodyPart.Torso], TestHelp.Tol);
        }

        [Test]
        public void Restore_ModelTwoLongerArraysIgnoreExtras()
        {
            var d = new VitalsSaveData
            {
                healthModel = 2,
                partWound = new float[] { 1f, 2f, 3f, 4f, 5f, 6f, 999f },
                partStun = new float[] { 1f, 1f, 1f, 1f, 1f, 1f, 999f }
            };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 50f);
            Assert.AreEqual(5f, s.Wound[(int)BodyPart.LeftLeg], TestHelp.Tol);
            Assert.AreEqual(6f, s.Wound[(int)BodyPart.RightLeg], TestHelp.Tol);
            Assert.AreEqual(1f, s.Stun[(int)BodyPart.RightLeg], TestHelp.Tol);
        }

        [Test]
        public void Restore_ModelTwoDerivesCrippledLimbs()
        {
            var d = new VitalsSaveData
            {
                healthModel = 2,
                partWound = new float[] { 0f, 0f, 40f, 0f, 0f, 0f },
                splinted = 1 << (int)BodyPart.LeftArm
            };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 50f);
            Assert.IsTrue((s.CrippledMask & (1 << (int)BodyPart.LeftArm)) != 0);
            Assert.IsTrue(s.SplintedMask == d.splinted);
        }

        [Test]
        public void Restore_ModelTwoDeadAndNoTimerIsNotOut()
        {
            var d = new VitalsSaveData
            {
                healthModel = 2,
                dead = true,
                koSecondsLeft = 0f,
                koCause = (byte)KnockoutCause.Trauma
            };
            VitalsState s = VitalsSaveMapping.Restore(d, 100f, 0f, 99f);
            Assert.IsTrue(s.IsDead);
            Assert.IsFalse(s.IsOut);
        }

        [Test]
        public void CaptureAndRestore_RoundTripsKnockedOutState()
        {
            VitalsState original = TestHelp.Vitals(0.75f);
            original.IsOut = true;
            original.OutCause = KnockoutCause.Trauma;
            original.OutMinSeconds = 44f;
            original.OutElapsed = 14f;
            original.BloodLost = 33f;
            original.BleedRate = 0.25f;
            original.Wound[(int)BodyPart.Torso] = 7f;
            original.Stun[(int)BodyPart.RightArm] = 2f;

            VitalsSaveData d = VitalsSaveMapping.Capture(original);
            VitalsState restored = VitalsSaveMapping.Restore(d, 100f, 0.75f, 0f);
            Assert.AreEqual(7f, restored.Wound[(int)BodyPart.Torso], TestHelp.Tol);
            Assert.AreEqual(2f, restored.Stun[(int)BodyPart.RightArm], TestHelp.Tol);
            Assert.AreEqual(33f, restored.BloodLost, TestHelp.Tol);
            Assert.AreEqual(0.25f, restored.BleedRate, TestHelp.Tol);
            Assert.IsTrue(restored.IsOut);
            Assert.IsTrue(restored.OutCause == KnockoutCause.Trauma);
            Assert.AreEqual(30f, restored.OutMinSeconds, TestHelp.Tol);
            Assert.AreEqual(0f, restored.OutElapsed, TestHelp.Tol);
        }
    }
}
