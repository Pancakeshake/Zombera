// Hotwire-skill effect tests: the Electrician curve still yields the numbers Driving used to give.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class HotwireSkillEffectsTests
    {
        private readonly DrivingTuning _tuning = new DrivingTuning();

        [Test]
        public void LevelOne_MatchesTheOldDrivingValues()
        {
            var fx = HotwireSkillEffects.From(1, _tuning);

            Assert.That(fx.HotwireSeconds, Is.EqualTo(12f).Within(1e-6f));
            Assert.That(fx.AlarmChance, Is.EqualTo(0.45f).Within(1e-6f));
        }

        [Test]
        public void LevelFifty_MatchesTheOldDrivingValues()
        {
            var fx = HotwireSkillEffects.From(50, _tuning);

            Assert.That(fx.HotwireSeconds, Is.EqualTo(6.0481709f).Within(1e-5f));
            Assert.That(fx.AlarmChance, Is.EqualTo(0.18547426f).Within(1e-6f));
        }

        [Test]
        public void LevelHundred_MatchesTheOldDrivingValues()
        {
            var fx = HotwireSkillEffects.From(100, _tuning);

            Assert.That(fx.HotwireSeconds, Is.EqualTo(3f).Within(1e-6f));
            Assert.That(fx.AlarmChance, Is.EqualTo(0.05f).Within(1e-6f));
        }

        [Test]
        public void Effects_AreMonotonicAcrossTheLevelRange()
        {
            var previous = HotwireSkillEffects.From(1, _tuning);
            for (var level = 2; level <= 100; level++)
            {
                var current = HotwireSkillEffects.From(level, _tuning);
                Assert.That(current.HotwireSeconds, Is.LessThanOrEqualTo(previous.HotwireSeconds));
                Assert.That(current.AlarmChance, Is.LessThanOrEqualTo(previous.AlarmChance));
                previous = current;
            }
        }

        [Test]
        public void Neutral_HasNoSkillInfluence()
        {
            var fx = HotwireSkillEffects.Neutral;

            Assert.That(fx.HotwireSeconds, Is.EqualTo(0f));
            Assert.That(fx.AlarmChance, Is.EqualTo(0f));
        }
    }
}
