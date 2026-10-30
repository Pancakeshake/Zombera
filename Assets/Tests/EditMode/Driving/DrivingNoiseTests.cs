// DrivingNoise tests: idle/full radius endpoints and the level-100 noise multiplier.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class DrivingNoiseTests
    {
        private readonly DrivingTuning _tuning = new DrivingTuning();
        private readonly VehicleTuning _vehicle = VehicleTuning.Sedan();

        [Test]
        public void Idle_ReturnsTheIdleRadiusAtLevelOne()
        {
            var fx = DrivingSkillEffects.From(1f, _tuning);

            var radius = DrivingNoise.EngineRadius(0f, _vehicle, in fx, _tuning);

            Assert.That(radius, Is.EqualTo(12f).Within(1e-4f));
        }

        [Test]
        public void MaxSpeed_ReturnsTheMaxRadiusAtLevelOne()
        {
            var fx = DrivingSkillEffects.From(1f, _tuning);

            var radius = DrivingNoise.EngineRadius(_vehicle.MaxForwardSpeed, _vehicle, in fx, _tuning);

            Assert.That(radius, Is.EqualTo(35f).Within(1e-4f));
        }

        [Test]
        public void LevelHundred_ScalesBothEndpointsByPointEight()
        {
            var fx = DrivingSkillEffects.From(100f, _tuning);

            var idle = DrivingNoise.EngineRadius(0f, _vehicle, in fx, _tuning);
            var fast = DrivingNoise.EngineRadius(_vehicle.MaxForwardSpeed, _vehicle, in fx, _tuning);

            Assert.That(idle, Is.EqualTo(9.6f).Within(1e-4f));
            Assert.That(fast, Is.EqualTo(28f).Within(1e-4f));
        }

        [Test]
        public void AboveTopSpeed_ClampsToTheMaxRadius()
        {
            var fx = DrivingSkillEffects.From(1f, _tuning);

            var radius = DrivingNoise.EngineRadius(_vehicle.MaxForwardSpeed * 2f, _vehicle, in fx, _tuning);

            Assert.That(radius, Is.EqualTo(35f).Within(1e-4f));
        }
    }
}
