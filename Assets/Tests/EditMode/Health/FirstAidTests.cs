// FirstAidRules: treat time, bleed stop, splints and the treat gate.
using NUnit.Framework;
using Zombera.Health;

namespace Zombera.Tests.Health
{
    public class FirstAidTests
    {
        [Test]
        public void TreatSecondsLerpsFromTwelveToFour()
        {
            Assert.AreEqual(12f, FirstAidRules.TreatSeconds(0f), TestHelp.Tol);
            Assert.AreEqual(8f, FirstAidRules.TreatSeconds(0.5f), TestHelp.Tol);
            Assert.AreEqual(4f, FirstAidRules.TreatSeconds(1f), TestHelp.Tol);
        }

        [Test]
        public void StoppedFractionLerpsFromSixtyToHundredPercent()
        {
            Assert.AreEqual(0.6f, FirstAidRules.StoppedFraction(0f), TestHelp.Tol);
            Assert.AreEqual(0.8f, FirstAidRules.StoppedFraction(0.5f), TestHelp.Tol);
            Assert.AreEqual(1f, FirstAidRules.StoppedFraction(1f), TestHelp.Tol);
        }

        [Test]
        public void BandageScalesBleedRateAndFloorsAtZero()
        {
            VitalsState s = TestHelp.Vitals();
            s.BleedRate = 1f;
            FirstAidRules.ApplyBandage(s, 0f);
            Assert.AreEqual(0.4f, s.BleedRate, TestHelp.Tol);

            VitalsState expert = TestHelp.Vitals();
            expert.BleedRate = 1f;
            FirstAidRules.ApplyBandage(expert, 1f);
            Assert.AreEqual(0f, expert.BleedRate, 0f);

            VitalsState tiny = TestHelp.Vitals();
            tiny.BleedRate = 0.02f;
            FirstAidRules.ApplyBandage(tiny, 0f);
            Assert.AreEqual(0f, tiny.BleedRate, 0f);
        }

        [Test]
        public void SplintOnlyAppliesToCrippledLimbs()
        {
            VitalsState s = TestHelp.Vitals();
            s.CrippledMask = 1 << (int)BodyPart.LeftLeg;
            Assert.IsTrue(FirstAidRules.ApplySplint(s, BodyPart.LeftLeg));
            Assert.IsTrue((s.SplintedMask & (1 << (int)BodyPart.LeftLeg)) != 0);
            Assert.IsTrue(FirstAidRules.ApplySplint(s, BodyPart.LeftLeg));
            Assert.IsFalse(FirstAidRules.ApplySplint(s, BodyPart.RightLeg));
            Assert.IsFalse(FirstAidRules.ApplySplint(s, BodyPart.Torso));
            Assert.IsFalse(FirstAidRules.ApplySplint(s, BodyPart.None));
        }

        [Test]
        public void CanTreatUsesTheMedicsWorkingArms()
        {
            var blocked = new LimbEffectsResult();
            Assert.IsFalse(FirstAidRules.CanTreat(blocked, false));
            Assert.IsFalse(FirstAidRules.CanTreat(blocked, true));

            var working = new LimbEffectsResult { CanTreatOthers = true };
            Assert.IsTrue(FirstAidRules.CanTreat(working, false));
            Assert.IsTrue(FirstAidRules.CanTreat(working, true));
        }
    }
}
