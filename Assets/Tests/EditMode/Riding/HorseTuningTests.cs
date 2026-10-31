// HorseTuning tests: the stock preset exposes the specified gait, stamina, terrain and lance numbers.
using NUnit.Framework;
using Zombera.Riding;

namespace Zombera.Tests.Riding
{
    public sealed class HorseTuningTests
    {
        [Test]
        public void Default_MatchesTheSpecifiedValues()
        {
            var tuning = HorseTuning.Default();

            Assert.That(tuning.WalkSpeed, Is.EqualTo(1.8f));
            Assert.That(tuning.TrotSpeed, Is.EqualTo(4f));
            Assert.That(tuning.CanterSpeed, Is.EqualTo(7.5f));
            Assert.That(tuning.Acceleration, Is.EqualTo(3.5f));
            Assert.That(tuning.Deceleration, Is.EqualTo(5f));
            Assert.That(tuning.HardHaltDeceleration, Is.EqualTo(9f));
            Assert.That(tuning.WalkTurnRateDegrees, Is.EqualTo(140f));
            Assert.That(tuning.StaminaMax, Is.EqualTo(100f));
            Assert.That(tuning.StaminaDrainGallopPerSecond, Is.EqualTo(100f / 45f).Within(1e-5f));
            Assert.That(tuning.StaminaDrainCanterPerSecond, Is.EqualTo(0.5f));
            Assert.That(tuning.StaminaRegenTrotPerSecond, Is.EqualTo(1f));
            Assert.That(tuning.StaminaRegenWalkPerSecond, Is.EqualTo(3f));
            Assert.That(tuning.StaminaRegenHaltPerSecond, Is.EqualTo(5f));
            Assert.That(tuning.GallopRecoveryStamina, Is.EqualTo(20f));
            Assert.That(tuning.SlopeSlowFromDegrees, Is.EqualTo(20f));
            Assert.That(tuning.SlopeLimitDegrees, Is.EqualTo(38f));
            Assert.That(tuning.SlopeMinimumMultiplier, Is.EqualTo(0.35f));
            Assert.That(tuning.WaterSlowFromMeters, Is.EqualTo(0.5f));
            Assert.That(tuning.WaterLimitMeters, Is.EqualTo(1.2f));
            Assert.That(tuning.WaterMinimumMultiplier, Is.EqualTo(0.4f));
            Assert.That(tuning.ContactHorseShare, Is.EqualTo(0.7f));
            Assert.That(tuning.ContactDamagePerZombiePerSecond, Is.EqualTo(8f));
            Assert.That(tuning.ContactTickSeconds, Is.EqualTo(0.5f));
            Assert.That(tuning.ContactPadding, Is.EqualTo(0.4f));
            Assert.That(tuning.HorseMaxHealth, Is.EqualTo(300f));
            Assert.That(tuning.CrashMinimumSpeed, Is.EqualTo(5f));
            Assert.That(tuning.CrashHorseDamageAtGallop, Is.EqualTo(40f));
            Assert.That(tuning.CrashRiderDamageWhenThrown, Is.EqualTo(25f));
            Assert.That(tuning.LanceMinimumSpeed, Is.EqualTo(5f));
            Assert.That(tuning.LanceReferenceSpeed, Is.EqualTo(13f));
            Assert.That(tuning.LanceExponent, Is.EqualTo(1.5f));
            Assert.That(tuning.LanceRecouchSeconds, Is.EqualTo(1.5f));
            Assert.That(tuning.LanceHitSpeedLossFraction, Is.EqualTo(0.15f));
            Assert.That(tuning.NoiseRadiusWalk, Is.EqualTo(4f));
            Assert.That(tuning.NoiseRadiusTrot, Is.EqualTo(8f));
            Assert.That(tuning.NoiseRadiusCanter, Is.EqualTo(14f));
            Assert.That(tuning.NoiseRadiusGallop, Is.EqualTo(22f));
        }

        [Test]
        public void NoiseRadius_MatchesTheGait()
        {
            var tuning = HorseTuning.Default();

            Assert.That(tuning.NoiseRadiusForGait(HorseGait.Halt), Is.EqualTo(4f));
            Assert.That(tuning.NoiseRadiusForGait(HorseGait.Walk), Is.EqualTo(4f));
            Assert.That(tuning.NoiseRadiusForGait(HorseGait.Trot), Is.EqualTo(8f));
            Assert.That(tuning.NoiseRadiusForGait(HorseGait.Canter), Is.EqualTo(14f));
            Assert.That(tuning.NoiseRadiusForGait(HorseGait.Gallop), Is.EqualTo(22f));
        }

        [Test]
        public void Default_ReturnsAFreshInstance()
        {
            var first = HorseTuning.Default();
            var second = HorseTuning.Default();

            Assert.That(ReferenceEquals(first, second), Is.False);
            first.WalkSpeed = 9f;
            Assert.That(second.WalkSpeed, Is.EqualTo(1.8f));
        }
    }
}
