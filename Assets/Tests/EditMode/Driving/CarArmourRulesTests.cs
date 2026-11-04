// Car-armour rule tests: reduction endpoints and clamping, fit curve monotonicity and the plate decision.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class CarArmourRulesTests
    {
        private const float Tolerance = 1e-4f;
        private readonly DrivingTuning _tuning = new DrivingTuning();

        [Test]
        public void LevelZero_LeavesDamageUnchanged()
        {
            Assert.That(CarArmourRules.Reduce(100f, 0, _tuning), Is.EqualTo(100f).Within(Tolerance));
        }

        [Test]
        public void EachLevel_RemovesTwentyPercent()
        {
            Assert.That(CarArmourRules.Reduce(100f, 1, _tuning), Is.EqualTo(80f).Within(Tolerance));
            Assert.That(CarArmourRules.Reduce(100f, 2, _tuning), Is.EqualTo(60f).Within(Tolerance));
            Assert.That(CarArmourRules.Reduce(100f, 3, _tuning), Is.EqualTo(40f).Within(Tolerance));
        }

        [Test]
        public void LevelAboveMaximum_IsTreatedAsMaximum()
        {
            var maximum = CarArmourRules.Reduce(100f, _tuning.ArmourMaxLevel, _tuning);

            Assert.That(CarArmourRules.Reduce(100f, _tuning.ArmourMaxLevel + 1, _tuning),
                Is.EqualTo(maximum).Within(Tolerance));
            Assert.That(CarArmourRules.Reduce(100f, 99, _tuning), Is.EqualTo(maximum).Within(Tolerance));
        }

        [Test]
        public void ZeroDamage_StaysZero()
        {
            for (var level = 0; level <= _tuning.ArmourMaxLevel; level++)
                Assert.That(CarArmourRules.Reduce(0f, level, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void NegativeDamage_IsFlooredAtZero()
        {
            Assert.That(CarArmourRules.Reduce(-20f, 1, _tuning), Is.EqualTo(0f));
        }

        [Test]
        public void FitTime_UsesTheSkillCurveEndpoints()
        {
            var untrained = CarArmourRules.ResolveFit(1, _tuning);
            var mastered = CarArmourRules.ResolveFit(100, _tuning);

            Assert.That(untrained.Seconds, Is.EqualTo(_tuning.ArmourFitSecondsAtMin).Within(Tolerance));
            Assert.That(mastered.Seconds, Is.EqualTo(_tuning.ArmourFitSecondsAtMax).Within(Tolerance));
            Assert.That(untrained.Xp, Is.EqualTo(_tuning.ArmourFitXp).Within(Tolerance));
            Assert.That(mastered.Xp, Is.EqualTo(_tuning.ArmourFitXp).Within(Tolerance));
        }

        [Test]
        public void FitValues_AreMonotonicAcrossTheLevelRange()
        {
            var previous = CarArmourRules.ResolveFit(1, _tuning);
            for (var level = 2; level <= 100; level++)
            {
                var current = CarArmourRules.ResolveFit(level, _tuning);
                Assert.That(current.Seconds, Is.LessThanOrEqualTo(previous.Seconds));
                Assert.That(current.Xp, Is.EqualTo(previous.Xp));
                previous = current;
            }
        }

        [Test]
        public void DecideFit_AtMaximumIsRefusedEvenWithAPlate()
        {
            Assert.That(CarArmourRules.DecideFit(_tuning.ArmourMaxLevel, false, _tuning),
                Is.EqualTo(CarArmourDecision.AtMaximum));
            Assert.That(CarArmourRules.DecideFit(_tuning.ArmourMaxLevel, true, _tuning),
                Is.EqualTo(CarArmourDecision.AtMaximum));
        }

        [Test]
        public void DecideFit_BelowMaximumWithoutAPlate_NeedsPlate()
        {
            Assert.That(CarArmourRules.DecideFit(0, false, _tuning), Is.EqualTo(CarArmourDecision.NeedsPlate));
        }

        [Test]
        public void DecideFit_BelowMaximumWithAPlate_IsAllowed()
        {
            Assert.That(CarArmourRules.DecideFit(0, true, _tuning), Is.EqualTo(CarArmourDecision.Allowed));
        }

        [Test]
        public void ArmourPlateId_IsTheSaveKey()
        {
            Assert.That(VehicleItemIds.ArmourPlate, Is.EqualTo("vehicle_armour_plate"));
        }
    }
}
