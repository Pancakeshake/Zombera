// Shot planner: pellet count/buffer clamping, randomness order and the hit-chance/flinch composition.
using System;
using NUnit.Framework;
using Zombera.Combat.Firearms;

namespace Zombera.LogicTests.Firearm
{
    [TestFixture]
    public sealed class FirearmShotPlannerTests
    {
        private static FirearmAccuracyTuning NeutralTuning()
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

        private static FirearmAccuracyProfile Profile(float baseSpread, float pattern, float maxHitChance = 1f)
        {
            return new FirearmAccuracyProfile
            {
                BaseSpreadDegrees = baseSpread,
                SkillMultiplierAtSkill0 = 1f,
                SkillMultiplierAtSkill1 = 1f,
                SkillResponse = SkillResponse.LinearMultiplier,
                MaxHitChance01 = maxHitChance,
                PelletCount = 1,
                PelletPatternDegrees = pattern,
                PelletPatternMultiplierAtSkill1 = 1f
            };
        }

        private static FirearmShotPlannerInputs Inputs(FirearmAccuracyProfile profile, FirearmAccuracyTuning tuning)
        {
            return new FirearmShotPlannerInputs
            {
                Profile = profile,
                Tuning = tuning,
                Skill01 = 0f,
                Perception01 = 0f,
                BaseSpreadDegrees = 10f,
                MoveSpeedRatio = 0f,
                StaminaRatio = 1f,
                BloomDegrees = 0f,
                IsSprinting = false,
                IsAiming = false,
                HasTarget = false,
                Stance = FirearmStance.Upright,
                TargetDistance = 10f,
                TargetRadius = 0.5f,
                TargetHeight = 2f,
                PelletCount = 1
            };
        }

        private static double AngleBetweenDegrees(Float3 first, Float3 second)
        {
            var firstLength = Math.Sqrt((first.X * first.X) + (first.Y * first.Y) + (first.Z * first.Z));
            var secondLength = Math.Sqrt((second.X * second.X) + (second.Y * second.Y) + (second.Z * second.Z));
            var dot = ((first.X * second.X) + (first.Y * second.Y) + (first.Z * second.Z)) / (firstLength * secondLength);
            return Math.Acos(Math.Clamp(dot, -1.0, 1.0)) * (180.0 / Math.PI);
        }

        private static Float3 CentreForTenDegrees()
        {
            var radians = 10.0 * Math.PI / 180.0;
            return new Float3((float)Math.Sin(radians), 0f, (float)Math.Cos(radians));
        }

        [Test]
        public void Plan_NullProfileOrTuning_ReturnsZero()
        {
            var directions = new Float3[4];
            var inputs = Inputs(null, null);

            Assert.That(FirearmShotPlanner.Plan(inputs, new ScriptedRandom(), directions, out var cone), Is.EqualTo(0));
            Assert.That(cone, Is.EqualTo(0f));

            inputs.Profile = Profile(10f, 0f);
            Assert.That(FirearmShotPlanner.Plan(inputs, new ScriptedRandom(), directions, out cone), Is.EqualTo(0), "no tuning");
            Assert.That(cone, Is.EqualTo(0f));

            inputs.Profile = null;
            inputs.Tuning = NeutralTuning();
            Assert.That(FirearmShotPlanner.Plan(inputs, new ScriptedRandom(), directions, out cone), Is.EqualTo(0), "no profile");
            Assert.That(cone, Is.EqualTo(0f));
        }

        [Test]
        public void Plan_NullRandomOrDirections_Throws()
        {
            var inputs = Inputs(Profile(10f, 0f), NeutralTuning());

            Assert.Throws<ArgumentNullException>(() => FirearmShotPlanner.Plan(inputs, null, new Float3[1], out _));
            Assert.Throws<ArgumentNullException>(() => FirearmShotPlanner.Plan(inputs, new ScriptedRandom(), null, out _));
        }

        [Test]
        public void Plan_EmptyBufferReportsTheConeButWritesNothing()
        {
            var inputs = Inputs(Profile(10f, 0f), NeutralTuning());
            var random = new ScriptedRandom();

            var count = FirearmShotPlanner.Plan(inputs, random, new Float3[0], out var cone);

            Assert.That(count, Is.EqualTo(0));
            Assert.That(cone, Is.EqualTo(10f).Within(1e-5f), "the cone is still reported");
            Assert.That(random.Draws, Is.EqualTo(0), "no pellet is sampled");
        }

        [Test]
        public void Plan_DefaultsToAOnePelletCentreWithNoPattern()
        {
            var inputs = Inputs(Profile(10f, 0f), NeutralTuning());
            inputs.PelletCount = 0;
            var random = new ScriptedRandom(0f, 0f);
            var directions = new Float3[4];

            var count = FirearmShotPlanner.Plan(inputs, random, directions, out var cone);

            Assert.That(count, Is.EqualTo(1), "a non-positive request means one pellet");
            Assert.That(cone, Is.EqualTo(10f).Within(1e-5f));
            Assert.That(random.Draws, Is.EqualTo(2), "one centre needs cos and phi; no pattern means no pellet draw");
            Assert.That(directions[0].X, Is.EqualTo(CentreForTenDegrees().X).Within(1e-4f));
            Assert.That(directions[0].Y, Is.EqualTo(0f).Within(1e-6f));
            Assert.That(directions[0].Z, Is.EqualTo(CentreForTenDegrees().Z).Within(1e-4f));
        }

        [Test]
        public void Plan_ClampsPelletsToTheBuffer()
        {
            var inputs = Inputs(Profile(10f, 0f), NeutralTuning());
            inputs.PelletCount = 10;
            var directions = new Float3[5];

            var count = FirearmShotPlanner.Plan(inputs, new ScriptedRandom(0f, 0f), directions, out _);

            Assert.That(count, Is.EqualTo(5));
            for (var i = 0; i < count; i++)
            {
                Assert.That(Math.Abs(directions[i].Length - 1f), Is.LessThan(1e-5f));
            }
        }

        [Test]
        public void Plan_ClampsPelletsToMaxPellets()
        {
            var inputs = Inputs(Profile(10f, 0f), NeutralTuning());
            inputs.PelletCount = 40;
            var directions = new Float3[40];

            var count = FirearmShotPlanner.Plan(inputs, new ScriptedRandom(0f, 0f), directions, out _);

            Assert.That(count, Is.EqualTo(FirearmShotPlanner.MaxPellets));
        }

        [Test]
        public void Plan_ConsumesTwoDrawsPerPatternedPellet()
        {
            var inputs = Inputs(Profile(10f, 30f), NeutralTuning());
            inputs.PelletCount = 2;
            var random = new ScriptedRandom(0f, 0f, 0f, 0f, 0.5f, 0.25f);
            var directions = new Float3[2];
            var centre = CentreForTenDegrees();

            var count = FirearmShotPlanner.Plan(inputs, random, directions, out _);

            Assert.That(count, Is.EqualTo(2));
            Assert.That(random.Draws, Is.EqualTo(6), "two for the centre plus two per pellet");
            Assert.That(AngleBetweenDegrees(directions[0], centre), Is.EqualTo(30.0).Within(1e-3), "the choke cone is thirty degrees");
            Assert.That(directions[0].Length, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(directions[1].Length, Is.EqualTo(1f).Within(1e-5f));
            Assert.That(directions[1].X, Is.Not.EqualTo(directions[0].X), "each pellet takes its own draws");
        }

        [Test]
        public void Plan_ARollAtTheHitChanceCapFlinchesOutsideTheSilhouette()
        {
            var inputs = Inputs(Profile(10f, 0f, 0.5f), NeutralTuning());
            inputs.HasTarget = true;
            var random = new ScriptedRandom(0.5f, 0f, 0f);
            var directions = new Float3[1];

            var count = FirearmShotPlanner.Plan(inputs, random, directions, out _);
            var silhouette = ExpectedSilhouette.Degrees(10f, 0.5f, 2f);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(random.Draws, Is.EqualTo(3), "one hit-chance roll plus the flinch ring's two draws");
            Assert.That(
                AngleBetweenDegrees(directions[0], new Float3(0f, 0f, 1f)),
                Is.EqualTo(silhouette + FlinchSampler.MarginDegrees).Within(1e-3),
                "a flinch can never hit the target");
        }

        [Test]
        public void Plan_ARollBelowTheHitChanceCapUsesTheAimCone()
        {
            var inputs = Inputs(Profile(10f, 0f, 0.5f), NeutralTuning());
            inputs.HasTarget = true;
            var random = new ScriptedRandom(0.49f, 0f, 0f);
            var directions = new Float3[1];

            var count = FirearmShotPlanner.Plan(inputs, random, directions, out _);

            Assert.That(count, Is.EqualTo(1));
            Assert.That(random.Draws, Is.EqualTo(3));
            Assert.That(AngleBetweenDegrees(directions[0], new Float3(0f, 0f, 1f)), Is.EqualTo(10.0).Within(1e-3));
        }

        [Test]
        public void Plan_AFullHitChanceCapNeverFlinches()
        {
            var inputs = Inputs(Profile(10f, 0f, 1f), NeutralTuning());
            inputs.HasTarget = true;
            var directions = new Float3[1];

            FirearmShotPlanner.Plan(inputs, new ScriptedRandom(0.999f, 0f, 0f), directions, out _);

            Assert.That(AngleBetweenDegrees(directions[0], new Float3(0f, 0f, 1f)), Is.EqualTo(10.0).Within(1e-3));
        }

        [Test]
        public void Plan_ProfileBaseSpreadOverridesTheWeaponInput()
        {
            var directions = new Float3[1];

            var count = FirearmShotPlanner.Plan(
                Inputs(Profile(4f, 0f), NeutralTuning()),
                new ScriptedRandom(0f, 0f),
                directions,
                out var cone);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(cone, Is.EqualTo(4f).Within(1e-5f), "a positive profile spread wins over the input");

            var fallback = Inputs(Profile(0f, 0f), NeutralTuning());
            fallback.BaseSpreadDegrees = 6f;
            FirearmShotPlanner.Plan(fallback, new ScriptedRandom(0f, 0f), directions, out cone);
            Assert.That(cone, Is.EqualTo(6f).Within(1e-5f), "a zero profile spread falls back to the weapon input");
        }

        [Test]
        public void Plan_TheSameScriptProducesTheSameShot()
        {
            var inputs = Inputs(Profile(10f, 30f), NeutralTuning());
            inputs.PelletCount = 2;
            var first = new Float3[2];
            var second = new Float3[2];

            var firstCount = FirearmShotPlanner.Plan(
                inputs,
                new ScriptedRandom(0f, 0f, 0.25f, 0.5f, 0.75f, 0.1f),
                first,
                out var firstCone);
            var secondCount = FirearmShotPlanner.Plan(
                inputs,
                new ScriptedRandom(0f, 0f, 0.25f, 0.5f, 0.75f, 0.1f),
                second,
                out var secondCone);

            Assert.That(firstCount, Is.EqualTo(secondCount));
            Assert.That(firstCone, Is.EqualTo(secondCone));
            for (var i = 0; i < firstCount; i++)
            {
                Assert.That(first[i].X, Is.EqualTo(second[i].X));
                Assert.That(first[i].Y, Is.EqualTo(second[i].Y));
                Assert.That(first[i].Z, Is.EqualTo(second[i].Z));
            }
        }
    }
}
