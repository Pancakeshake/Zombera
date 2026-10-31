// HorseCrash tests: threshold, linear ramps to gallop chance and seeded roll determinism.
using NUnit.Framework;
using Zombera.Core;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseCrashTests
    {
        private readonly HorseTuning _tuning = HorseTuning.Default();
        private readonly RidingSkillEffects _effects = RidingSkillEffects.ForLevel(1);

        [Test]
        public void BelowTheCrashMinimum_NoThrowChance()
        {
            Assert.That(HorseCrash.ThrownChance(4.99f, 10.5f, in _effects, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void ExactlyAtTheCrashMinimum_HasNoThrowChance()
        {
            Assert.That(HorseCrash.ThrownChance(5f, 10.5f, in _effects, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void AtGallopSpeed_UsesTheSkillChance()
        {
            Assert.That(
                HorseCrash.ThrownChance(10.5f, 10.5f, in _effects, _tuning),
                Is.EqualTo(0.40f).Within(1e-5f));
        }

        [Test]
        public void AboveGallopSpeed_UsesTheSkillChance()
        {
            Assert.That(
                HorseCrash.ThrownChance(15f, 10.5f, in _effects, _tuning),
                Is.EqualTo(0.40f).Within(1e-5f));
        }

        [Test]
        public void BetweenTheMinimumAndGallop_IsLinear()
        {
            var expected = 0.40f * 0.5f;

            Assert.That(
                HorseCrash.ThrownChance(7.75f, 10.5f, in _effects, _tuning),
                Is.EqualTo(expected).Within(1e-5f));
        }

        [Test]
        public void RollBelowTheChance_Throws()
        {
            var random = new FakeRandomSource(0.399f);

            var thrown = HorseCrash.RollThrown(10.5f, 10.5f, in _effects, _tuning, random);

            Assert.That(thrown, Is.True);
            Assert.That(random.Draws, Is.EqualTo(1));
        }

        [Test]
        public void RollExactlyAtTheChance_DoesNotThrow()
        {
            var random = new FakeRandomSource(0.40f);

            Assert.That(HorseCrash.RollThrown(10.5f, 10.5f, in _effects, _tuning, random), Is.False);
        }

        [Test]
        public void NullRandom_NeverThrows()
        {
            Assert.That(HorseCrash.RollThrown(10.5f, 10.5f, in _effects, _tuning, null), Is.False);
        }

        [Test]
        public void SameSeed_ProducesTheSameThrowCount()
        {
            var first = CountThrows(new SystemRandomSource(12345));
            var second = CountThrows(new SystemRandomSource(12345));

            Assert.That(first, Is.EqualTo(second));
        }

        [Test]
        public void SeededThousandRolls_AreWithinThreePointsOfTheSkillChance()
        {
            var rate = CountThrows(new SystemRandomSource(42)) / 1000f;

            Assert.That(rate, Is.EqualTo(0.40f).Within(0.03f));
        }

        [Test]
        public void ObstacleTreeAndBuildingAtCrashSpeed_AreCrashes()
        {
            Assert.That(HorseCrash.IsCrash(BlockReason.Obstacle, 5f, _tuning), Is.True);
            Assert.That(HorseCrash.IsCrash(BlockReason.Tree, 5f, _tuning), Is.True);
            Assert.That(HorseCrash.IsCrash(BlockReason.Building, 5f, _tuning), Is.True);
        }

        [Test]
        public void WaterSlopeAndNoGround_AreNeverCrashes()
        {
            Assert.That(HorseCrash.IsCrash(BlockReason.Water, 13f, _tuning), Is.False);
            Assert.That(HorseCrash.IsCrash(BlockReason.Slope, 13f, _tuning), Is.False);
            Assert.That(HorseCrash.IsCrash(BlockReason.NoGround, 13f, _tuning), Is.False);
            Assert.That(HorseCrash.IsCrash(BlockReason.None, 13f, _tuning), Is.False);
        }

        [Test]
        public void BelowTheCrashMinimum_IsNotACrashEvenAgainstAnObstacle()
        {
            Assert.That(HorseCrash.IsCrash(BlockReason.Obstacle, 4.999f, _tuning), Is.False);
        }

        [Test]
        public void CrashDamage_ScalesWithTheSpeedRatio()
        {
            Assert.That(HorseCrash.HorseDamage(13f, 13f, _tuning), Is.EqualTo(40f).Within(1e-4f));
            Assert.That(HorseCrash.HorseDamage(6.5f, 13f, _tuning), Is.EqualTo(20f).Within(1e-4f));
            Assert.That(HorseCrash.RiderDamage(13f, 13f, _tuning), Is.EqualTo(25f).Within(1e-4f));
            Assert.That(HorseCrash.RiderDamage(6.5f, 13f, _tuning), Is.EqualTo(12.5f).Within(1e-4f));
        }

        [Test]
        public void CrashDamage_CapsAtTheGallopValueAndHandlesBadInputs()
        {
            Assert.That(HorseCrash.HorseDamage(30f, 13f, _tuning), Is.EqualTo(40f).Within(1e-4f));
            Assert.That(HorseCrash.HorseDamage(13f, 0f, _tuning), Is.EqualTo(40f).Within(1e-4f));
            Assert.That(HorseCrash.HorseDamage(0f, 13f, _tuning), Is.Zero);
            Assert.That(HorseCrash.RiderDamage(13f, 13f, null), Is.Zero);
        }

        private int CountThrows(IRandomSource random)
        {
            var count = 0;
            for (var i = 0; i < 1000; i++)
            {
                if (HorseCrash.RollThrown(10.5f, 10.5f, in _effects, _tuning, random))
                {
                    count++;
                }
            }

            return count;
        }
    }
}
