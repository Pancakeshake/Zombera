// The four handling multipliers: endpoints, exactness and monotonicity.
using NUnit.Framework;
using Zombera.Characters;

namespace Zombera.Specialities.Tests
{
    public sealed class SpecialityTuningTests
    {
        [Test]
        public void EveryMultiplier_IsExactlyOneAtLevelOneAndZero()
        {
            foreach (var level in new[] { 1f, 0f })
            {
                Assert.That(CombatSpecialityTuning.ReloadSecondsMultiplier(level), Is.EqualTo(1f),
                    "reload at " + level);
                Assert.That(CombatSpecialityTuning.RecoilMultiplier(level), Is.EqualTo(1f),
                    "recoil at " + level);
                Assert.That(CombatSpecialityTuning.SwingStaminaMultiplier(level), Is.EqualTo(1f),
                    "stamina at " + level);
                Assert.That(CombatSpecialityTuning.SwingSpeedMultiplier(level), Is.EqualTo(1f),
                    "swing speed at " + level);
            }
        }

        [Test]
        public void Multipliers_AtLevelHundred_AreThePlanEnds()
        {
            Assert.That(CombatSpecialityTuning.ReloadSecondsMultiplier(100f), Is.EqualTo(0.80f));
            Assert.That(CombatSpecialityTuning.RecoilMultiplier(100f), Is.EqualTo(0.85f));
            Assert.That(CombatSpecialityTuning.SwingStaminaMultiplier(100f), Is.EqualTo(0.85f));
            Assert.That(CombatSpecialityTuning.SwingSpeedMultiplier(100f), Is.EqualTo(1.10f));
        }

        [Test]
        public void ReloadRecoilAndStamina_AreMonotonicNonIncreasing()
        {
            var reload = CombatSpecialityTuning.ReloadSecondsMultiplier(1f);
            var recoil = CombatSpecialityTuning.RecoilMultiplier(1f);
            var stamina = CombatSpecialityTuning.SwingStaminaMultiplier(1f);
            for (var level = 2; level <= 100; level++)
            {
                Assert.That(CombatSpecialityTuning.ReloadSecondsMultiplier(level),
                    Is.LessThanOrEqualTo(reload), "reload at " + level);
                Assert.That(CombatSpecialityTuning.RecoilMultiplier(level),
                    Is.LessThanOrEqualTo(recoil), "recoil at " + level);
                Assert.That(CombatSpecialityTuning.SwingStaminaMultiplier(level),
                    Is.LessThanOrEqualTo(stamina), "stamina at " + level);

                reload = CombatSpecialityTuning.ReloadSecondsMultiplier(level);
                recoil = CombatSpecialityTuning.RecoilMultiplier(level);
                stamina = CombatSpecialityTuning.SwingStaminaMultiplier(level);
            }
        }

        [Test]
        public void SwingSpeed_IsMonotonicNonDecreasing()
        {
            var previous = CombatSpecialityTuning.SwingSpeedMultiplier(1f);
            for (var level = 2; level <= 100; level++)
            {
                var current = CombatSpecialityTuning.SwingSpeedMultiplier(level);
                Assert.That(current, Is.GreaterThanOrEqualTo(previous), "swing speed at " + level);
                previous = current;
            }
        }
    }
}
