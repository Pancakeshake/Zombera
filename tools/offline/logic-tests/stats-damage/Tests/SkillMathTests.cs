using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     Shared skill maths and the authored data asset. All expectations are the documented
    ///     formulas, not observed output.
    /// </summary>
    public sealed class SkillMathTests
    {
        [Test]
        public void ProgressionCurve_NormalizesTheOneToHundredBand()
        {
            Assert.That(SkillProgressionCurve.Normalize(1f), Is.EqualTo(0f).Within(0.0001f));
            Assert.That(SkillProgressionCurve.Normalize(100f), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(SkillProgressionCurve.Normalize(50.5f), Is.EqualTo(0.5f).Within(0.0001f),
                "the midpoint of 1..100");
            Assert.That(SkillProgressionCurve.Normalize(-40f), Is.EqualTo(0f));
            Assert.That(SkillProgressionCurve.Normalize(400f), Is.EqualTo(1f));
        }

        [Test]
        public void ProgressionCurve_EasedReachesTwoThirdsAtTheMidpoint()
        {
            // "at the 50.5 midpoint of the 1..100 range the curve has gained exactly 2/3"
            Assert.That(SkillProgressionCurve.Eased(1f), Is.EqualTo(0f).Within(0.0001f));
            Assert.That(SkillProgressionCurve.Eased(100f), Is.EqualTo(1f).Within(0.0001f));
            Assert.That(SkillProgressionCurve.Eased(50.5f), Is.EqualTo(2f / 3f).Within(0.0001f));
        }

        [Test]
        public void SkillXpCost_FollowsTheDocumentedGeometricFormula()
        {
            // xpToNext(level) = round(339 × 1.072^(level - 1)), 0 at level 100+.
            Assert.That(SkillXpCost.XpToNext(1), Is.EqualTo(339));
            Assert.That(SkillXpCost.XpToNext(2), Is.EqualTo(363));
            Assert.That(SkillXpCost.XpToNext(99), Is.EqualTo(308524));
            Assert.That(SkillXpCost.XpToNext(100), Is.EqualTo(0));
            Assert.That(SkillXpCost.XpToNext(101), Is.EqualTo(0));
            Assert.That(SkillXpCost.XpToNext(0), Is.EqualTo(339), "clamped up to level 1");
        }

        [Test]
        public void SkillXpCost_CumulativeAndHitsReach()
        {
            Assert.That(SkillXpCost.CumulativeXp(1), Is.EqualTo(0), "level 1 is the starting point");
            Assert.That(SkillXpCost.CumulativeXp(2), Is.EqualTo(339));
            Assert.That(SkillXpCost.CumulativeXp(3), Is.EqualTo(702), "339 + 363");

            Assert.That(SkillXpCost.HitsToReach(3, 3f), Is.EqualTo(234), "702 / 3");
            Assert.That(SkillXpCost.HitsToReach(3, 0f), Is.EqualTo(0), "no per-hit XP means no hit count");
        }

        [Test]
        public void TargetXpFalloff_PaysTheDocumentedOneHundredSixtyThirtyTenZeroTable()
        {
            var falloff = new TargetXpFalloff();
            var target = 7;

            Assert.That(falloff.NextMultiplier(target, 0f), Is.EqualTo(1f));
            Assert.That(falloff.NextMultiplier(target, 1f), Is.EqualTo(0.6f));
            Assert.That(falloff.NextMultiplier(target, 2f), Is.EqualTo(0.3f));
            Assert.That(falloff.NextMultiplier(target, 3f), Is.EqualTo(0.1f));
            Assert.That(falloff.NextMultiplier(target, 4f), Is.EqualTo(0f));
            Assert.That(falloff.NextMultiplier(target, 5f), Is.EqualTo(0f), "later hits still pay 0");
        }

        [Test]
        public void TargetXpFalloff_ResetsAfterExactlySixtySecondsIdle()
        {
            var falloff = new TargetXpFalloff();

            Assert.That(falloff.NextMultiplier(3, 0f), Is.EqualTo(1f));
            Assert.That(falloff.NextMultiplier(3, 59.9f), Is.EqualTo(0.6f), "just inside the window");
            Assert.That(falloff.NextMultiplier(3, 119.9f), Is.EqualTo(1f), "60 s after 59.9 resets the count");
        }

        [Test]
        public void TargetXpFalloff_EvictsTheLeastRecentlyUsedNinthTarget()
        {
            var falloff = new TargetXpFalloff();

            for (var target = 0; target < TargetXpFalloff.Capacity; target++)
                Assert.That(falloff.NextMultiplier(target, target), Is.EqualTo(1f), target.ToString());

            Assert.That(falloff.NextMultiplier(100, 8f), Is.EqualTo(1f), "a ninth target is admitted");
            Assert.That(falloff.NextMultiplier(1, 9f), Is.EqualTo(0.6f), "target 1 was not the oldest");
            Assert.That(falloff.NextMultiplier(0, 10f), Is.EqualTo(1f),
                "target 0 was the oldest and was evicted, so it starts over");
        }

        [Test]
        public void TargetXpFalloff_ResetForgetsEveryTarget()
        {
            var falloff = new TargetXpFalloff();
            falloff.NextMultiplier(5, 0f);
            falloff.NextMultiplier(5, 1f);
            falloff.NextMultiplier(5, 2f);

            falloff.Reset();

            Assert.That(falloff.NextMultiplier(5, 3f), Is.EqualTo(1f));
        }

        [Test]
        public void AttributeConfiguration_ExposesTheAuthoredProgressionRows()
        {
            var config = new AttributeConfiguration();

            Assert.That(config.TryGetProgression(UnitStatKey.Strength, out var strength), Is.True);
            Assert.That(strength.baseXpRequirement, Is.EqualTo(20f).Within(0.0001f));
            Assert.That(strength.growthPerLevel, Is.EqualTo(4f).Within(0.0001f));

            Assert.That(config.TryGetProgression(UnitStatKey.Medical, out var medical), Is.True);
            Assert.That(medical.baseXpRequirement, Is.EqualTo(25f).Within(0.0001f));
            Assert.That(medical.growthPerLevel, Is.EqualTo(5f).Within(0.0001f));

            Assert.That(config.TryGetProgression(UnitStatKey.Toughness, out _), Is.False,
                "the reserved slot has no progression row");
        }

        [Test]
        public void AttributeConfiguration_EvaluateXpRequirementUsesTheRow()
        {
            var config = new AttributeConfiguration();

            Assert.That(config.EvaluateXpRequirement(UnitStatKey.Medical, 1, 1, 100, 999f, 999f),
                Is.EqualTo(25f).Within(0.0001f), "the row wins over the caller's fallback");
            Assert.That(config.EvaluateXpRequirement(UnitStatKey.Medical, 2, 1, 100, 999f, 999f),
                Is.EqualTo(30f).Within(0.0001f));
            Assert.That(config.EvaluateXpRequirement(UnitStatKey.Medical, 100, 1, 100, 999f, 999f),
                Is.EqualTo(0f));
        }

        [Test]
        public void AttributeConfiguration_UnknownKeyFallsBackToTheCallerConstants()
        {
            var config = new AttributeConfiguration();

            Assert.That(config.EvaluateXpRequirement((UnitStatKey)19, 3, 1, 100, 20f, 4f),
                Is.EqualTo(28f).Within(0.0001f), "20 + (3 - 1) * 4");
        }

        [Test]
        public void AttributeConfiguration_GetXpRateUsesTheRowAndFallsBackWhenAbsent()
        {
            var config = new AttributeConfiguration();

            Assert.That(config.GetXpRate(AttributeXpRateKey.ShootingHit, 0f), Is.EqualTo(3f).Within(0.0001f));
            Assert.That(config.GetXpRate((AttributeXpRateKey)999, 5f), Is.EqualTo(5f).Within(0.0001f));
            Assert.That(config.GetXpRate((AttributeXpRateKey)999, -2f), Is.EqualTo(0f),
                "a negative fallback is clamped to zero");
        }
    }
}
