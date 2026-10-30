// Skill-effect tests: level endpoints, front-loaded midpoints and monotonicity across 1..100.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class SkillEffectsTests
    {
        private readonly DrivingTuning _tuning = new DrivingTuning();

        [Test]
        public void LevelOne_UsesTheAtMinEndpoints()
        {
            var fx = DrivingSkillEffects.From(1f, _tuning);

            Assert.That(fx.TopSpeedMultiplier, Is.EqualTo(0.70f).Within(1e-6f));
            Assert.That(fx.AccelerationMultiplier, Is.EqualTo(0.80f).Within(1e-6f));
            Assert.That(fx.HandlingMultiplier, Is.EqualTo(0.75f).Within(1e-6f));
            Assert.That(fx.CrashDamageMultiplier, Is.EqualTo(1.00f).Within(1e-6f));
            Assert.That(fx.HotwireSeconds, Is.EqualTo(12f).Within(1e-6f));
            Assert.That(fx.AlarmChance, Is.EqualTo(0.45f).Within(1e-6f));
            Assert.That(fx.NoiseMultiplier, Is.EqualTo(1.00f).Within(1e-6f));
        }

        [Test]
        public void LevelHundred_UsesTheAtMaxEndpoints()
        {
            var fx = DrivingSkillEffects.From(100f, _tuning);

            Assert.That(fx.TopSpeedMultiplier, Is.EqualTo(1.00f).Within(1e-6f));
            Assert.That(fx.AccelerationMultiplier, Is.EqualTo(1.00f).Within(1e-6f));
            Assert.That(fx.HandlingMultiplier, Is.EqualTo(1.00f).Within(1e-6f));
            Assert.That(fx.CrashDamageMultiplier, Is.EqualTo(0.50f).Within(1e-6f));
            Assert.That(fx.HotwireSeconds, Is.EqualTo(3f).Within(1e-6f));
            Assert.That(fx.AlarmChance, Is.EqualTo(0.05f).Within(1e-6f));
            Assert.That(fx.NoiseMultiplier, Is.EqualTo(0.80f).Within(1e-6f));
        }

        [Test]
        public void LevelFifty_IsStrictlyBetweenTheEndpoints()
        {
            var fx = DrivingSkillEffects.From(50f, _tuning);

            Assert.That(fx.TopSpeedMultiplier, Is.GreaterThan(0.70f).And.LessThan(1.00f));
            Assert.That(fx.AccelerationMultiplier, Is.GreaterThan(0.80f).And.LessThan(1.00f));
            Assert.That(fx.HandlingMultiplier, Is.GreaterThan(0.75f).And.LessThan(1.00f));
            Assert.That(fx.CrashDamageMultiplier, Is.GreaterThan(0.50f).And.LessThan(1.00f));
            Assert.That(fx.HotwireSeconds, Is.GreaterThan(3f).And.LessThan(12f));
            Assert.That(fx.AlarmChance, Is.GreaterThan(0.05f).And.LessThan(0.45f));
            Assert.That(fx.NoiseMultiplier, Is.GreaterThan(0.80f).And.LessThan(1.00f));
        }

        [Test]
        public void LevelFifty_IsFrontLoaded_MoreThanHalfTheGainIsAlreadyBanked()
        {
            var fx = DrivingSkillEffects.From(50f, _tuning);

            // Improving values sit above the linear midpoint...
            Assert.That(fx.TopSpeedMultiplier, Is.GreaterThan(0.85f));
            Assert.That(fx.AccelerationMultiplier, Is.GreaterThan(0.90f));
            Assert.That(fx.HandlingMultiplier, Is.GreaterThan(0.875f));

            // ...and penalties sit below it, because the eased curve is past 50 % at level 50.
            Assert.That(fx.CrashDamageMultiplier, Is.LessThan(0.75f));
            Assert.That(fx.HotwireSeconds, Is.LessThan(7.5f));
            Assert.That(fx.AlarmChance, Is.LessThan(0.25f));
            Assert.That(fx.NoiseMultiplier, Is.LessThan(0.90f));
        }

        [Test]
        public void Effects_AreMonotonicAcrossTheLevelRange()
        {
            var previous = DrivingSkillEffects.From(1f, _tuning);
            for (var level = 2; level <= 100; level++)
            {
                var current = DrivingSkillEffects.From(level, _tuning);
                Assert.That(current.TopSpeedMultiplier, Is.GreaterThanOrEqualTo(previous.TopSpeedMultiplier));
                Assert.That(current.AccelerationMultiplier, Is.GreaterThanOrEqualTo(previous.AccelerationMultiplier));
                Assert.That(current.HandlingMultiplier, Is.GreaterThanOrEqualTo(previous.HandlingMultiplier));
                Assert.That(current.CrashDamageMultiplier, Is.LessThanOrEqualTo(previous.CrashDamageMultiplier));
                Assert.That(current.HotwireSeconds, Is.LessThanOrEqualTo(previous.HotwireSeconds));
                Assert.That(current.AlarmChance, Is.LessThanOrEqualTo(previous.AlarmChance));
                Assert.That(current.NoiseMultiplier, Is.LessThanOrEqualTo(previous.NoiseMultiplier));
                previous = current;
            }
        }

        [Test]
        public void Neutral_HasNoSkillInfluence()
        {
            var fx = DrivingSkillEffects.Neutral;

            Assert.That(fx.TopSpeedMultiplier, Is.EqualTo(1f));
            Assert.That(fx.AccelerationMultiplier, Is.EqualTo(1f));
            Assert.That(fx.HandlingMultiplier, Is.EqualTo(1f));
            Assert.That(fx.CrashDamageMultiplier, Is.EqualTo(1f));
            Assert.That(fx.HotwireSeconds, Is.EqualTo(0f));
            Assert.That(fx.AlarmChance, Is.EqualTo(0f));
            Assert.That(fx.NoiseMultiplier, Is.EqualTo(1f));
        }
    }
}
