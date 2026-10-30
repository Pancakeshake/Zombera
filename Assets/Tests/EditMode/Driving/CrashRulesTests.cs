// CrashRules tests: thresholds, known damage values, skill halving and victim outcomes.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class CrashRulesTests
    {
        private readonly DrivingTuning _tuning = new DrivingTuning();

        [Test]
        public void BelowThresholds_ProducesNoDamageOrNoise()
        {
            var fx = DrivingSkillEffects.From(1f, _tuning);
            var outcome = CrashRules.Resolve(2f, in fx, _tuning);

            Assert.That(outcome.CarDamage, Is.EqualTo(0f));
            Assert.That(outcome.DriverDamage, Is.EqualTo(0f));
            Assert.That(outcome.NoiseRadius, Is.EqualTo(0f));
        }

        [Test]
        public void ImpactTenAtLevelOne_MatchesTheKnownCarDamage()
        {
            var fx = DrivingSkillEffects.From(1f, _tuning);
            var outcome = CrashRules.Resolve(10f, in fx, _tuning);

            Assert.That(outcome.CarDamage, Is.EqualTo(17.15f).Within(1e-4f));
            Assert.That(outcome.DriverDamage, Is.EqualTo(0f));
            Assert.That(outcome.NoiseRadius, Is.EqualTo(_tuning.CrashRadius));
        }

        [Test]
        public void LevelHundred_HalvesCarAndDriverDamage()
        {
            var low = DrivingSkillEffects.From(1f, _tuning);
            var high = DrivingSkillEffects.From(100f, _tuning);
            var lowOutcome = CrashRules.Resolve(20f, in low, _tuning);
            var highOutcome = CrashRules.Resolve(20f, in high, _tuning);

            Assert.That(lowOutcome.CarDamage, Is.EqualTo(101.15f).Within(1e-3f));
            Assert.That(highOutcome.CarDamage, Is.EqualTo(lowOutcome.CarDamage * 0.5f).Within(1e-4f));
            Assert.That(lowOutcome.DriverDamage, Is.EqualTo(12.5f).Within(1e-4f));
            Assert.That(highOutcome.DriverDamage, Is.EqualTo(6.25f).Within(1e-4f));
        }

        [TestCase(0.4f, 0f, false, false, 0f, 1f)]
        [TestCase(3f, 8.1f, false, false, 0f, 1f)]
        [TestCase(5f, 22.5f, true, false, 3f, 0.85f)]
        [TestCase(15f, 202.5f, true, true, 3f, 0.85f)]
        public void VictimOutcomes_MatchTheThresholdTable(
            float impact,
            float expectedDamage,
            bool expectedKnockdown,
            bool expectedKilled,
            float expectedCarDamage,
            float expectedRetention)
        {
            var fx = DrivingSkillEffects.From(1f, _tuning);
            var outcome = CrashRules.ResolveVictim(impact, in fx, _tuning);

            Assert.That(outcome.VictimDamage, Is.EqualTo(expectedDamage).Within(1e-4f));
            Assert.That(outcome.Knockdown, Is.EqualTo(expectedKnockdown));
            Assert.That(outcome.Killed, Is.EqualTo(expectedKilled));
            Assert.That(outcome.CarDamage, Is.EqualTo(expectedCarDamage).Within(1e-4f));
            Assert.That(outcome.SpeedRetention, Is.EqualTo(expectedRetention).Within(1e-4f));
        }
    }
}
