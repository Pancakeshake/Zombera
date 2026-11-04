// HotwireRules tests: no draw when unlocked, exactly one when locked, alarm threshold and Electrician seconds.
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
            var context = new HotwireContext { ElectricianLevel = 1, IsLocked = false };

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
            var context = new HotwireContext { ElectricianLevel = 50, IsLocked = true };

            HotwireRules.Resolve(in context, rng, _tuning);

            Assert.That(rng.Draws, Is.EqualTo(1));
        }

        [Test]
        public void AlarmTriggersWhenTheDrawIsBelowTheChance()
        {
            var context = new HotwireContext { ElectricianLevel = 100, IsLocked = true };

            var low = HotwireRules.Resolve(in context, new FakeRandomSource(0.04f), _tuning);
            var high = HotwireRules.Resolve(in context, new FakeRandomSource(0.06f), _tuning);

            Assert.That(low.AlarmTriggered, Is.True);
            Assert.That(high.AlarmTriggered, Is.False);
        }

        [Test]
        public void ElectricianLevelOneAndHundred_ReturnTheirHotwireSeconds()
        {
            var lowContext = new HotwireContext { ElectricianLevel = 1, IsLocked = true };
            var highContext = new HotwireContext { ElectricianLevel = 100, IsLocked = true };

            var low = HotwireRules.Resolve(in lowContext, new FakeRandomSource(0.9f), _tuning);
            var high = HotwireRules.Resolve(in highContext, new FakeRandomSource(0.9f), _tuning);

            Assert.That(low.Seconds, Is.EqualTo(12f).Within(1e-4f));
            Assert.That(high.Seconds, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(low.Xp, Is.EqualTo(_tuning.HotwireSuccessXp));
            Assert.That(high.Xp, Is.EqualTo(_tuning.HotwireSuccessXp));
        }

        [Test]
        public void ElectricianLevel_ChangesSecondsAndAlarmChance()
        {
            var lowContext = new HotwireContext { ElectricianLevel = 1, IsLocked = true };
            var highContext = new HotwireContext { ElectricianLevel = 100, IsLocked = true };

            var low = HotwireRules.Resolve(in lowContext, new FakeRandomSource(0.9f), _tuning);
            var high = HotwireRules.Resolve(in highContext, new FakeRandomSource(0.9f), _tuning);

            Assert.That(high.Seconds, Is.LessThan(low.Seconds),
                "A higher Electrician level must finish the hotwire sooner.");
            Assert.That(high.AlarmChance, Is.LessThan(low.AlarmChance),
                "A higher Electrician level must make the alarm less likely.");
            Assert.That(low.Xp, Is.EqualTo(high.Xp), "Hotwire XP comes from tuning, not from the level.");
        }

        [Test]
        public void DrivingLevel_DoesNotInfluenceHotwire()
        {
            // Hotwire reads Electrician only: the two hotwire values no longer exist on Driving's
            // effect bundle, and the context has no Driving level to pass.
            Assert.That(typeof(DrivingSkillEffects).GetProperty("HotwireSeconds"), Is.Null);
            Assert.That(typeof(DrivingSkillEffects).GetProperty("AlarmChance"), Is.Null);
            Assert.That(typeof(HotwireContext).GetField("DrivingLevel"), Is.Null);
        }
    }
}
