// NoiseRateGate tests: the first call fires, then at most once per configured interval.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class NoiseRateGateTests
    {
        [Test]
        public void TryFire_FirstCallAtZero_Fires()
        {
            var gate = new NoiseRateGate { MinIntervalSeconds = 1f };

            Assert.That(gate.TryFire(0f), Is.True);
        }

        [Test]
        public void TryFire_HalfSecondLater_DoesNotFire()
        {
            var gate = new NoiseRateGate { MinIntervalSeconds = 1f };
            gate.TryFire(0f);

            Assert.That(gate.TryFire(0.5f), Is.False);
        }

        [Test]
        public void TryFire_OneSecondLater_FiresAgain()
        {
            var gate = new NoiseRateGate { MinIntervalSeconds = 1f };
            gate.TryFire(0f);

            Assert.That(gate.TryFire(1f), Is.True);
        }

        [Test]
        public void Reset_AllowsTheNextCallToFire()
        {
            var gate = new NoiseRateGate { MinIntervalSeconds = 1f };
            gate.TryFire(0f);
            gate.TryFire(0.5f);

            gate.Reset();

            Assert.That(gate.TryFire(5f), Is.True);
        }
    }
}
