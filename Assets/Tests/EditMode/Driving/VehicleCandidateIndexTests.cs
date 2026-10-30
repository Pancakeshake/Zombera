// VehicleCandidateIndex tests: traffic encoding round trips and the -1 / parked-index boundaries.
using NUnit.Framework;
using Zombera.Driving;

namespace Zombera.Tests.Driving
{
    public sealed class VehicleCandidateIndexTests
    {
        [TestCase(0)]
        [TestCase(1)]
        [TestCase(1234567)]
        public void EncodeThenDecode_RoundTripsTheCarId(int carId)
        {
            var encoded = VehicleCandidateIndex.EncodeTraffic(carId);

            Assert.That(VehicleCandidateIndex.IsTraffic(encoded), Is.True);
            Assert.That(VehicleCandidateIndex.DecodeTraffic(encoded), Is.EqualTo(carId));
        }

        [Test]
        public void EncodeTraffic_StartsBelowMinusOne()
        {
            Assert.That(VehicleCandidateIndex.EncodeTraffic(0), Is.EqualTo(-2));
        }

        [Test]
        public void IsTraffic_MinusOneIsNotTraffic()
        {
            Assert.That(VehicleCandidateIndex.IsTraffic(-1), Is.False);
        }

        [Test]
        public void IsTraffic_AParkedIndexIsNotTraffic()
        {
            Assert.That(VehicleCandidateIndex.IsTraffic(0), Is.False);
        }
    }
}
