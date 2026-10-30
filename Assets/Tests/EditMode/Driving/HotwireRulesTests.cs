// HotwireRules tests: no draw when unlocked, exactly one when locked, alarm threshold and skill seconds.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class HotwireRulesTests
    {
        private readonly DrivingTuning _tuning = new DrivingTuning();

        [Test]
        public void UnlockedCar_ConsumesNoRandomnessAndAwardsNothing()
        {
            var rng = new FakeRandomSource(0.1f);
            var context = new HotwireContext { DrivingLevel = 1f, IsLocked = false };

            var outcome = HotwireRules.Resolve(in context, rng, _tuning);

            Assert.That(rng.Draws, Is.EqualTo(0));
            Assert.That(outcome.Seconds, Is.EqualTo(0f));
            Assert.That(outcome.AlarmTriggered, Is.False);
            Assert.That(outcome.AlarmChance, Is.EqualTo(0f));
            Assert.That(outcome.Xp, Is.EqualTo(0f));
        }

        [Test]
        public void LockedCar_ConsumesExactlyOneDraw()
        {
            var rng = new FakeRandomSource(0.2f, 0.9f);
            var context = new HotwireContext { DrivingLevel = 50f, IsLocked = true };

            HotwireRules.Resolve(in context, rng, _tuning);

            Assert.That(rng.Draws, Is.EqualTo(1));
        }

        [Test]
        public void AlarmTriggersWhenTheDrawIsBelowTheChance()
        {
            var context = new HotwireContext { DrivingLevel = 100f, IsLocked = true };

            var low = HotwireRules.Resolve(in context, new FakeRandomSource(0.04f), _tuning);
            var high = HotwireRules.Resolve(in context, new FakeRandomSource(0.06f), _tuning);

            Assert.That(low.AlarmTriggered, Is.True);
            Assert.That(high.AlarmTriggered, Is.False);
        }

        [Test]
        public void LevelOneAndHundred_ReturnTheirHotwireSeconds()
        {
            var lowContext = new HotwireContext { DrivingLevel = 1f, IsLocked = true };
            var highContext = new HotwireContext { DrivingLevel = 100f, IsLocked = true };

            var low = HotwireRules.Resolve(in lowContext, new FakeRandomSource(0.9f), _tuning);
            var high = HotwireRules.Resolve(in highContext, new FakeRandomSource(0.9f), _tuning);

            Assert.That(low.Seconds, Is.EqualTo(12f).Within(1e-4f));
            Assert.That(high.Seconds, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(low.Xp, Is.EqualTo(_tuning.HotwireSuccessXp));
            Assert.That(high.Xp, Is.EqualTo(_tuning.HotwireSuccessXp));
        }
    }
}
