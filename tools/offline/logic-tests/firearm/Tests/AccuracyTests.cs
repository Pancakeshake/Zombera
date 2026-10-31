// Accuracy cone formula, skill curve, tuning multipliers and recoil bloom.
using System;
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class FirearmAccuracyTuningTests
    {
        private static FirearmAccuracyTuning NewTuning()
        {
            return new FirearmAccuracyTuning
            {
                SkillMultiplierAtSkill0 = 2f,
                SkillMultiplierAtSkill1 = 0.5f,
                MoveMultiplierStill = 1f,
                MoveMultiplierWalk = 2f,
                MoveMultiplierSprint = 3f,
                StanceMultiplierUpright = 1f,
                StanceMultiplierCrouching = 0.75f,
                StanceMultiplierCrawling = 0.5f,
                FatigueMultiplierAtZeroStamina = 1.5f,
                AimingMultiplier = 0.8f,
                MaxPerceptionReduction = 0.2f
            };
        }

        [Test]
        public void SkillMultiplier_ClampsTheEasedSkill()
        {
            var tuning = NewTuning();

            Assert.That(tuning.SkillMultiplier(0f), Is.EqualTo(2f));
            Assert.That(tuning.SkillMultiplier(1f), Is.EqualTo(0.5f));
            Assert.That(tuning.SkillMultiplier(0.5f), Is.EqualTo(1.25f).Within(1e-5f));
            Assert.That(tuning.SkillMultiplier(-1f), Is.EqualTo(2f), "below zero is untrained");
            Assert.That(tuning.SkillMultiplier(2f), Is.EqualTo(0.5f), "above one is mastered");
        }

        [Test]
        public void MoveMultiplier_InterpolatesStillToWalkAndSprintOverrides()
        {
            var tuning = NewTuning();

            Assert.That(tuning.MoveMultiplier(0f, false), Is.EqualTo(1f));
            Assert.That(tuning.MoveMultiplier(1f, false), Is.EqualTo(2f));
            Assert.That(tuning.MoveMultiplier(0.5f, false), Is.EqualTo(1.5f).Within(1e-5f));
            Assert.That(tuning.MoveMultiplier(-1f, false), Is.EqualTo(1f), "ratio clamps low");
            Assert.That(tuning.MoveMultiplier(2f, false), Is.EqualTo(2f), "ratio clamps high");
            Assert.That(tuning.MoveMultiplier(0f, true), Is.EqualTo(3f), "sprinting ignores the ratio");
            Assert.That(tuning.MoveMultiplier(1f, true), Is.EqualTo(3f));
        }

        [Test]
        public void StanceMultiplier_MapsEachPostureAndDefaultsToUpright()
        {
            var tuning = NewTuning();

            Assert.That(tuning.StanceMultiplier(FirearmStance.Upright), Is.EqualTo(1f));
            Assert.That(tuning.StanceMultiplier(FirearmStance.Crouching), Is.EqualTo(0.75f));
            Assert.That(tuning.StanceMultiplier(FirearmStance.Crawling), Is.EqualTo(0.5f));
            Assert.That(tuning.StanceMultiplier((FirearmStance)99), Is.EqualTo(1f), "an unknown posture is upright");
        }
    }

    [TestFixture]
    public sealed class FirearmAccuracyProfileTests
    {
        [Test]
        public void SkillMultiplier_ReturnsTheEndpointsVerbatim()
        {
            var profile = new FirearmAccuracyProfile
            {
                SkillMultiplierAtSkill0 = 4f,
                SkillMultiplierAtSkill1 = 1f,
                SkillResponse = SkillResponse.LinearMultiplier
            };

            Assert.That(profile.SkillMultiplier(0f), Is.EqualTo(4f));
            Assert.That(profile.SkillMultiplier(1f), Is.EqualTo(1f));
            Assert.That(profile.SkillMultiplier(-1f), Is.EqualTo(4f), "below zero stays at skill zero");
            Assert.That(profile.SkillMultiplier(2f), Is.EqualTo(1f), "above one stays at skill one");
            Assert.That(profile.SkillMultiplier(0.25f), Is.EqualTo(3.25f).Within(1e-5f), "linear travels from skill0 to skill1");
            Assert.That(profile.SkillMultiplier(0.5f), Is.EqualTo(2.5f).Within(1e-5f));
        }

        [Test]
        public void SkillMultiplier_UsesEachResponseCurve()
        {
            var profile = new FirearmAccuracyProfile
            {
                SkillMultiplierAtSkill0 = 4f,
                SkillMultiplierAtSkill1 = 1f
            };

            profile.SkillResponse = SkillResponse.InverseSquareRootMultiplier;
            Assert.That(
                profile.SkillMultiplier(0.5f),
                Is.EqualTo(16.0 / 9.0).Within(1e-5),
                "inverse square root interpolates the inverse square root of the multipliers");

            profile.SkillResponse = SkillResponse.InverseMultiplier;
            Assert.That(profile.SkillMultiplier(0.5f), Is.EqualTo(1.6).Within(1e-5), "inverse interpolates the reciprocal");

            profile.SkillResponse = SkillResponse.InverseSquareMultiplier;
            Assert.That(
                profile.SkillMultiplier(0.5f),
                Is.EqualTo(1.0 / Math.Sqrt(0.53125)).Within(1e-5),
                "inverse square interpolates the reciprocal square");
        }

        [Test]
        public void PelletPatternDegreesAt_InterpolatesTheChoke()
        {
            var profile = new FirearmAccuracyProfile
            {
                PelletPatternDegrees = 4f,
                PelletPatternMultiplierAtSkill1 = 0.5f
            };

            Assert.That(profile.PelletPatternDegreesAt(0f), Is.EqualTo(4f));
            Assert.That(profile.PelletPatternDegreesAt(1f), Is.EqualTo(2f));
            Assert.That(profile.PelletPatternDegreesAt(0.5f), Is.EqualTo(3f).Within(1e-5f));
            Assert.That(profile.PelletPatternDegreesAt(-1f), Is.EqualTo(4f));
            Assert.That(profile.PelletPatternDegreesAt(2f), Is.EqualTo(2f));
        }

        [Test]
        public void PelletPatternDegreesAt_ZeroOrNegativePatternIsNoPattern()
        {
            var profile = new FirearmAccuracyProfile { PelletPatternDegrees = 0f, PelletPatternMultiplierAtSkill1 = 0.5f };
            Assert.That(profile.PelletPatternDegreesAt(0f), Is.EqualTo(0f));

            profile.PelletPatternDegrees = -3f;
            Assert.That(profile.PelletPatternDegreesAt(1f), Is.EqualTo(0f));
        }

        [Test]
        public void EffectivePelletCount_IsNeverZero()
        {
            var profile = new FirearmAccuracyProfile { PelletCount = 0 };
            Assert.That(profile.EffectivePelletCount, Is.EqualTo(1));

            profile.PelletCount = -3;
            Assert.That(profile.EffectivePelletCount, Is.EqualTo(1));

            profile.PelletCount = 8;
            Assert.That(profile.EffectivePelletCount, Is.EqualTo(8));
        }
    }

    [TestFixture]
    public sealed class FirearmAccuracyModelTests
    {
        private static FirearmAccuracyTuning Tuning()
        {
            return new FirearmAccuracyTuning
            {
                SkillMultiplierAtSkill0 = 2f,
                SkillMultiplierAtSkill1 = 0.5f,
                MoveMultiplierStill = 1f,
                MoveMultiplierWalk = 2f,
                MoveMultiplierSprint = 3f,
                StanceMultiplierUpright = 1f,
                StanceMultiplierCrouching = 0.75f,
                StanceMultiplierCrawling = 0.5f,
                FatigueMultiplierAtZeroStamina = 1.5f,
                AimingMultiplier = 0.8f,
                MaxPerceptionReduction = 0.2f,
                MinConeHalfAngleDegrees = 0.1f,
                MaxConeHalfAngleDegrees = 50f
            };
        }

        private static FirearmAccuracyTuning UnitTuning()
        {
            return new FirearmAccuracyTuning
            {
                SkillMultiplierAtSkill0 = 1f,
                SkillMultiplierAtSkill1 = 1f,
                MoveMultiplierStill = 1f,
                MoveMultiplierWalk = 1f,
                MoveMultiplierSprint = 1f,
                StanceMultiplierUpright = 1f,
                StanceMultiplierCrouching = 1f,
                StanceMultiplierCrawling = 1f,
                FatigueMultiplierAtZeroStamina = 1f,
                AimingMultiplier = 1f,
                MaxPerceptionReduction = 0f,
                MinConeHalfAngleDegrees = 0.01f,
                MaxConeHalfAngleDegrees = 90f
            };
        }

        private static FirearmAccuracyInputs Inputs(
            float skill = 0.5f,
            float perception = 0f,
            float baseSpread = 10f,
            float move = 0f,
            bool sprint = false,
            FirearmStance stance = FirearmStance.Upright,
            float stamina = 1f,
            bool aiming = false,
            float bloom = 0f)
        {
            return new FirearmAccuracyInputs(
                skill,
                perception,
                baseSpread,
                move,
                sprint,
                stance,
                stamina,
                aiming,
                bloom);
        }

        [Test]
        public void Compute_AppliesTheSkillCurveToTheBaseSpread()
        {
            var tuning = Tuning();

            Assert.That(FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(), tuning), Is.EqualTo(12.5f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(skill: 0f), tuning),
                Is.EqualTo(20f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(skill: 1f), tuning),
                Is.EqualTo(5f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(skill: -1f), tuning),
                Is.EqualTo(20f).Within(1e-5f));
        }

        [Test]
        public void Compute_AppliesMovementAndSprint()
        {
            var tuning = Tuning();

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(move: 1f), tuning),
                Is.EqualTo(25f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(move: 0.5f), tuning),
                Is.EqualTo(18.75f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(move: -1f), tuning),
                Is.EqualTo(12.5f).Within(1e-5f), "a negative ratio clamps to still");
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(move: 0f, sprint: true), tuning),
                Is.EqualTo(37.5f).Within(1e-5f), "sprinting replaces the ratio");
        }

        [Test]
        public void Compute_AppliesStance()
        {
            var tuning = Tuning();

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(stance: FirearmStance.Crouching), tuning),
                Is.EqualTo(9.375f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(stance: FirearmStance.Crawling), tuning),
                Is.EqualTo(6.25f).Within(1e-5f));
        }

        [Test]
        public void Compute_FatigueRunsFromZeroStaminaToRested()
        {
            var tuning = Tuning();

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(stamina: 0f), tuning),
                Is.EqualTo(18.75f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(stamina: 0.5f), tuning),
                Is.EqualTo(15.625f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(stamina: 2f), tuning),
                Is.EqualTo(12.5f).Within(1e-5f), "more than full stamina is not better than rested");
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(stamina: -1f), tuning),
                Is.EqualTo(18.75f).Within(1e-5f));
        }

        [Test]
        public void Compute_AppliesAimAndPerception()
        {
            var tuning = Tuning();

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(aiming: true), tuning),
                Is.EqualTo(10f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(perception: 1f), tuning),
                Is.EqualTo(10f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(perception: 0.5f), tuning),
                Is.EqualTo(11.25f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(perception: -1f), tuning),
                Is.EqualTo(12.5f).Within(1e-5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(aiming: true, perception: 1f), tuning),
                Is.EqualTo(8f).Within(1e-5f));
        }

        [Test]
        public void Compute_AddsBloomAfterEveryMultiplier()
        {
            var tuning = Tuning();

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(bloom: 5f), tuning),
                Is.EqualTo(17.5f).Within(1e-5f), "bloom is +5 degrees, not a 1.5x multiplier");
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(bloom: -5f), tuning),
                Is.EqualTo(12.5f).Within(1e-5f), "negative bloom is ignored");
        }

        [Test]
        public void Compute_ClampsToTheTuningRange()
        {
            var tuning = Tuning();

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(baseSpread: 0.01f), tuning),
                Is.EqualTo(0.1f).Within(1e-6f), "the minimum half-angle wins");
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(baseSpread: 100f), tuning),
                Is.EqualTo(50f), "the maximum half-angle wins");
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(bloom: 100f), tuning),
                Is.EqualTo(50f));
        }

        [Test]
        public void Compute_MaxBelowMinCollapsesToMin()
        {
            var tuning = Tuning();
            tuning.MinConeHalfAngleDegrees = 5f;
            tuning.MaxConeHalfAngleDegrees = 1f;

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(baseSpread: 0.01f), tuning),
                Is.EqualTo(5f));
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(baseSpread: 100f), tuning),
                Is.EqualTo(5f));
        }

        [Test]
        public void Compute_ProfileOverridesBaseSpreadAndSkillCurve()
        {
            var profile = new FirearmAccuracyProfile
            {
                BaseSpreadDegrees = 4f,
                SkillMultiplierAtSkill0 = 1f,
                SkillMultiplierAtSkill1 = 0.25f,
                SkillResponse = SkillResponse.LinearMultiplier
            };

            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(skill: 0.5f, baseSpread: 99f), profile, UnitTuning()),
                Is.EqualTo(2.5f).Within(1e-5f),
                "the profile's base spread and skill curve replace the inputs and the tuning's curve");

            profile.BaseSpreadDegrees = 0f;
            Assert.That(
                FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(skill: 0.5f, baseSpread: 8f), profile, UnitTuning()),
                Is.EqualTo(5f).Within(1e-5f),
                "a non-positive profile spread falls back to the weapon input");
        }

        [Test]
        public void Compute_RejectsMissingTuningAndProfile()
        {
            Assert.Throws<ArgumentNullException>(() => FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(), null));
            Assert.Throws<ArgumentNullException>(
                () => FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(), null, Tuning()));
            Assert.Throws<ArgumentNullException>(
                () => FirearmAccuracyModel.ComputeConeHalfAngleDegrees(Inputs(), new FirearmAccuracyProfile(), null));
        }
    }

    [TestFixture]
    public sealed class RecoilBloomTests
    {
        [Test]
        public void AddShot_AccumulatesAndCaps()
        {
            var bloom = new RecoilBloom();

            Assert.That(bloom.Degrees, Is.EqualTo(0f));
            bloom.AddShot(2f, 5f);
            Assert.That(bloom.Degrees, Is.EqualTo(2f));
            bloom.AddShot(2f, 5f);
            Assert.That(bloom.Degrees, Is.EqualTo(4f));
            bloom.AddShot(2f, 5f);
            Assert.That(bloom.Degrees, Is.EqualTo(5f), "the cap wins");
            bloom.AddShot(2f, 5f);
            Assert.That(bloom.Degrees, Is.EqualTo(5f));
        }

        [Test]
        public void AddShot_IgnoresNonPositiveAndNonNumericAdds()
        {
            var bloom = new RecoilBloom();
            bloom.AddShot(2f, 5f);

            bloom.AddShot(0f, 5f);
            bloom.AddShot(-3f, 5f);
            bloom.AddShot(float.NaN, 5f);

            Assert.That(bloom.Degrees, Is.EqualTo(2f));
        }

        [Test]
        public void AddShot_NonPositiveCapIsZero()
        {
            var zeroCap = new RecoilBloom();
            zeroCap.AddShot(2f, 0f);
            Assert.That(zeroCap.Degrees, Is.EqualTo(0f));

            var negativeCap = new RecoilBloom();
            negativeCap.AddShot(2f, -5f);
            Assert.That(negativeCap.Degrees, Is.EqualTo(0f));
        }

        [Test]
        public void Decay_RecoversLinearlyAndStopsAtZero()
        {
            var bloom = new RecoilBloom();
            bloom.AddShot(5f, 10f);

            bloom.Decay(1f, 2f);
            Assert.That(bloom.Degrees, Is.EqualTo(3f).Within(1e-5f));
            bloom.Decay(1f, 2f);
            Assert.That(bloom.Degrees, Is.EqualTo(1f).Within(1e-5f));
            bloom.Decay(1f, 2f);
            Assert.That(bloom.Degrees, Is.EqualTo(0f), "recovery never goes negative");
            bloom.Decay(1f, 2f);
            Assert.That(bloom.Degrees, Is.EqualTo(0f));
        }

        [Test]
        public void Decay_IgnoresNonPositiveTimeAndZeroRecovery()
        {
            var bloom = new RecoilBloom();
            bloom.AddShot(5f, 10f);

            bloom.Decay(0f, 2f);
            Assert.That(bloom.Degrees, Is.EqualTo(5f));
            bloom.Decay(-1f, 2f);
            Assert.That(bloom.Degrees, Is.EqualTo(5f));
            bloom.Decay(float.NaN, 2f);
            Assert.That(bloom.Degrees, Is.EqualTo(5f));
            bloom.Decay(1f, 0f);
            Assert.That(bloom.Degrees, Is.EqualTo(5f));
        }

        [Test]
        public void Reset_ClearsTheBloom()
        {
            var bloom = new RecoilBloom();
            bloom.AddShot(5f, 10f);
            bloom.Reset();
            Assert.That(bloom.Degrees, Is.EqualTo(0f));
        }
    }
}
