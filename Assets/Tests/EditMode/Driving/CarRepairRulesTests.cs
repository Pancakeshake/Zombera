// Car-repair rule tests: Mechanics endpoints, the shared eased curve, the max-health cap and the kit decision.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class CarRepairRulesTests
    {
        private const float Tolerance = 1e-4f;
        private readonly DrivingTuning _tuning = new DrivingTuning();

        [Test]
        public void LevelOne_UsesTheMinimumEndpoints()
        {
            var outcome = CarRepairRules.Resolve(1, 0f, 100f, _tuning);

            Assert.That(outcome.Seconds, Is.EqualTo(20f).Within(Tolerance));
            Assert.That(outcome.Restored, Is.EqualTo(40f).Within(Tolerance));
            Assert.That(outcome.Xp, Is.EqualTo(3f).Within(Tolerance));
        }

        [Test]
        public void LevelFifty_SitsOnTheSharedEasedCurve()
        {
            var outcome = CarRepairRules.Resolve(50, 0f, 100f, _tuning);

            Assert.That(outcome.Seconds, Is.EqualTo(10.741599f).Within(1e-3f));
            Assert.That(outcome.Restored, Is.EqualTo(79.67886f).Within(1e-3f));
            Assert.That(outcome.Xp, Is.EqualTo(3f).Within(Tolerance));
        }

        [Test]
        public void LevelHundred_UsesTheMaximumEndpoints()
        {
            var outcome = CarRepairRules.Resolve(100, 0f, 100f, _tuning);

            Assert.That(outcome.Seconds, Is.EqualTo(6f).Within(Tolerance));
            Assert.That(outcome.Restored, Is.EqualTo(100f).Within(Tolerance));
            Assert.That(outcome.Xp, Is.EqualTo(3f).Within(Tolerance));
        }

        [Test]
        public void Effects_AreMonotonicAcrossTheLevelRange()
        {
            var previous = CarRepairRules.Resolve(1, 0f, 100f, _tuning);
            for (var level = 2; level <= 100; level++)
            {
                var current = CarRepairRules.Resolve(level, 0f, 100f, _tuning);
                Assert.That(current.Seconds, Is.LessThanOrEqualTo(previous.Seconds));
                Assert.That(current.Restored, Is.GreaterThanOrEqualTo(previous.Restored));
                Assert.That(current.Xp, Is.EqualTo(previous.Xp));
                previous = current;
            }
        }

        [Test]
        public void RestoredAmount_IsCappedAtFullHealth()
        {
            var outcome = CarRepairRules.Resolve(100, 90f, 100f, _tuning);

            Assert.That(outcome.Restored, Is.EqualTo(10f).Within(Tolerance));
        }

        [Test]
        public void WreckAtZero_RestoresAboveZeroHealth()
        {
            var outcome = CarRepairRules.Resolve(1, 0f, 100f, _tuning);

            Assert.That(outcome.Restored, Is.GreaterThan(0f));
        }

        [Test]
        public void Decide_FullHealthIsNotNeeded()
        {
            Assert.That(CarRepairRules.Decide(100f, 100f, true), Is.EqualTo(CarRepairDecision.NotNeeded));
        }

        [Test]
        public void Decide_DamagedWithoutKitNeedsKit()
        {
            Assert.That(CarRepairRules.Decide(50f, 100f, false), Is.EqualTo(CarRepairDecision.NeedsKit));
        }

        [Test]
        public void Decide_DamagedWithKitIsAllowed()
        {
            Assert.That(CarRepairRules.Decide(50f, 100f, true), Is.EqualTo(CarRepairDecision.Allowed));
        }

        [Test]
        public void RepairKitId_IsTheSaveKey()
        {
            Assert.That(VehicleItemIds.RepairKit, Is.EqualTo("vehicle_repair_kit"));
        }
    }
}
