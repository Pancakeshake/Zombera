// Stealth skill curve (shared eased curve) and the "unseen near an observer" XP gate.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class StealthSkillModelTests
    {
        [Test]
        public void SkillTCoversZeroToOneAndClamps()
        {
            Assert.That(StealthSkillModel.SkillT(1), Is.EqualTo(0f));
            Assert.That(StealthSkillModel.SkillT(0), Is.EqualTo(0f));
            Assert.That(StealthSkillModel.SkillT(100), Is.EqualTo(1f));
            Assert.That(StealthSkillModel.SkillT(150), Is.EqualTo(1f));
            Assert.That(StealthSkillModel.SkillT(50), Is.EqualTo(0.661f).Within(0.001f));
        }

        [Test]
        public void VisibilityAndNoiseMultipliersBlendTowardsTheirCap()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();

            Assert.That(StealthSkillModel.VisibilityMultiplier(1, tuning),
                Is.EqualTo(1f).Within(PerceptionTestKit.Epsilon));
            Assert.That(StealthSkillModel.VisibilityMultiplier(100, tuning),
                Is.EqualTo(tuning.StealthVisibilityAt100).Within(PerceptionTestKit.Epsilon));
            Assert.That(StealthSkillModel.NoiseMultiplier(1, tuning),
                Is.EqualTo(1f).Within(PerceptionTestKit.Epsilon));
            Assert.That(StealthSkillModel.NoiseMultiplier(100, tuning),
                Is.EqualTo(tuning.StealthNoiseAt100).Within(PerceptionTestKit.Epsilon));
        }

        [Test]
        public void MidLevelsAreFrontLoadedComparedWithTheOldLinearCurve()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            float linearMidpoint = 1f - 0.5f * (1f - tuning.StealthVisibilityAt100);

            Assert.That(StealthSkillModel.VisibilityMultiplier(50, tuning), Is.LessThan(linearMidpoint));
        }

        [Test]
        public void UndetectedXpNeedsProximityAndFullUnawareness()
        {
            PerceptionTuning tuning = PerceptionTestKit.Tuning();
            float expected = 10f * tuning.StealthXpPerSecondUndetected;

            Assert.That(StealthSkillModel.UndetectedXp(10f, true, AwarenessState.Unaware, tuning),
                Is.EqualTo(expected).Within(PerceptionTestKit.Epsilon));
            Assert.That(StealthSkillModel.UndetectedXp(10f, false, AwarenessState.Unaware, tuning), Is.EqualTo(0f));
            Assert.That(StealthSkillModel.UndetectedXp(10f, true, AwarenessState.Suspicious, tuning), Is.EqualTo(0f));
            Assert.That(StealthSkillModel.UndetectedXp(10f, true, AwarenessState.Searching, tuning), Is.EqualTo(0f));
            Assert.That(StealthSkillModel.UndetectedXp(10f, true, AwarenessState.Alerted, tuning), Is.EqualTo(0f));
            Assert.That(StealthSkillModel.UndetectedXp(-5f, true, AwarenessState.Unaware, tuning), Is.EqualTo(0f));
        }
    }
}
