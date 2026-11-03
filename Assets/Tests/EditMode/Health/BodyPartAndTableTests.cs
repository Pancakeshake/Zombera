// Body part table, wound profiles and deterministic RNG tests.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class BodyPartAndTableTests
    {
        [Test]
        public void BodyPart_HasExplicitAppendOnlyValues()
        {
            Assert.IsTrue((byte)BodyPart.Head == 0);
            Assert.IsTrue((byte)BodyPart.Torso == 1);
            Assert.IsTrue((byte)BodyPart.LeftArm == 2);
            Assert.IsTrue((byte)BodyPart.RightArm == 3);
            Assert.IsTrue((byte)BodyPart.LeftLeg == 4);
            Assert.IsTrue((byte)BodyPart.RightLeg == 5);
            Assert.IsTrue((byte)BodyPart.None == 255);
            Assert.IsTrue(BodyPartTable.Count == 6);
        }

        [Test]
        public void BodyPartTable_BaseMaxMatchesDesign()
        {
            Assert.AreEqual(35f, BodyPartTable.BaseMax(BodyPart.Head), TestHelp.Tol);
            Assert.AreEqual(45f, BodyPartTable.BaseMax(BodyPart.Torso), TestHelp.Tol);
            Assert.AreEqual(35f, BodyPartTable.BaseMax(BodyPart.LeftArm), TestHelp.Tol);
            Assert.AreEqual(35f, BodyPartTable.BaseMax(BodyPart.RightArm), TestHelp.Tol);
            Assert.AreEqual(40f, BodyPartTable.BaseMax(BodyPart.LeftLeg), TestHelp.Tol);
            Assert.AreEqual(40f, BodyPartTable.BaseMax(BodyPart.RightLeg), TestHelp.Tol);
        }

        [Test]
        public void BodyPartTable_MaxScalesWithMaxHp()
        {
            Assert.AreEqual(52.5f, BodyPartTable.Max(BodyPart.Head, 150f), TestHelp.Tol);
            Assert.AreEqual(67.5f, BodyPartTable.Max(BodyPart.Torso, 150f), TestHelp.Tol);
            Assert.AreEqual(60f, BodyPartTable.Max(BodyPart.LeftLeg, 150f), TestHelp.Tol);
            Assert.AreEqual(0f, BodyPartTable.Max(BodyPart.None, 150f), TestHelp.Tol);
        }

        [Test]
        public void BodyPartTable_VitalAndLimbPredicates()
        {
            Assert.IsTrue(BodyPartTable.IsVital(BodyPart.Head));
            Assert.IsTrue(BodyPartTable.IsVital(BodyPart.Torso));
            Assert.IsFalse(BodyPartTable.IsVital(BodyPart.LeftArm));
            Assert.IsTrue(BodyPartTable.IsLimb(BodyPart.LeftArm));
            Assert.IsTrue(BodyPartTable.IsLimb(BodyPart.RightLeg));
            Assert.IsFalse(BodyPartTable.IsLimb(BodyPart.Torso));
            Assert.IsFalse(BodyPartTable.IsLimb(BodyPart.None));
        }

        [Test]
        public void WoundProfiles_MatchDesignTable()
        {
            WoundProfile p = WoundProfiles.Get(WoundKind.Generic);
            Assert.AreEqual(0.30f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.005f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0.03f, p.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(0.10f, p.CritAtL100, TestHelp.Tol);
            Assert.AreEqual(1.0f, p.DownedMultiplier, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Blunt);
            Assert.IsTrue(p.Bias == WoundBias.Subdue);
            Assert.AreEqual(0.60f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.00175f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0.02f, p.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(0.08f, p.CritAtL100, TestHelp.Tol);
            Assert.AreEqual(0.75f, p.DownedMultiplier, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Blade);
            Assert.AreEqual(0.10f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.006f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(1.5f, p.DownedMultiplier, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Pierce);
            Assert.AreEqual(0.0072f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0.04f, p.CritAtL1, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Bullet);
            Assert.AreEqual(0.05f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.005f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0.08f, p.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(0.15f, p.CritAtL100, TestHelp.Tol);
            Assert.AreEqual(2.0f, p.DownedMultiplier, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Explosive);
            Assert.AreEqual(0.30f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.008f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0.10f, p.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(0.10f, p.CritAtL100, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Fire);
            Assert.AreEqual(0f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0f, p.CritAtL1, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Unarmed);
            Assert.AreEqual(0.80f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0.005f, p.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(0.02f, p.CritAtL100, TestHelp.Tol);
            Assert.AreEqual(0.5f, p.DownedMultiplier, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Electric);
            Assert.AreEqual(1.00f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0f, p.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(0f, p.DownedMultiplier, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.ZombieClaw);
            Assert.AreEqual(0.25f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.004f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0f, p.CritAtL1, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.ZombieBite);
            Assert.AreEqual(0f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.010f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(1.5f, p.DownedMultiplier, TestHelp.Tol);

            p = WoundProfiles.Get(WoundKind.Impact);
            Assert.AreEqual(0.50f, p.StunShare, TestHelp.Tol);
            Assert.AreEqual(0.003f, p.BleedPerWound, TestHelp.Tol);
            Assert.AreEqual(0f, p.CritAtL1, TestHelp.Tol);
            Assert.AreEqual(0f, p.CritAtL100, TestHelp.Tol);
            Assert.AreEqual(1.0f, p.DownedMultiplier, TestHelp.Tol);
        }

        [Test]
        public void HealthRandom_ZeroStateIsReplacedAndStaysInRange()
        {
            uint state = 0u;
            for (int i = 0; i < 1000; i++)
            {
                float roll = HealthRandom.Next01(ref state);
                Assert.IsTrue(roll >= 0f);
                Assert.IsTrue(roll < 1f);
                Assert.IsTrue(state != 0u);
            }
        }

        [Test]
        public void HealthRandom_IsDeterministicForSameSeed()
        {
            uint a = 123456789u;
            uint b = 123456789u;
            for (int i = 0; i < 100; i++)
            {
                float ra = HealthRandom.Next01(ref a);
                float rb = HealthRandom.Next01(ref b);
                Assert.AreEqual(ra, rb, 0f);
            }
        }
    }
}
