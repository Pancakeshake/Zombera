// Injected RNG: deterministic per seed, uniform range, seed zero handled.
using NUnit.Framework;
using Zombera.Perception;

namespace Zombera.Tests.Perception
{
    [TestFixture]
    public sealed class PerceptionRandomTests
    {
        [Test]
        public void SameSeedProducesTheSameSequence()
        {
            var first = new XorShiftPerceptionRandom(12345u);
            var second = new XorShiftPerceptionRandom(12345u);

            for (int i = 0; i < 1000; i++)
            {
                Assert.That(first.NextFloat01(), Is.EqualTo(second.NextFloat01()));
            }
        }

        [Test]
        public void SeedZeroIsReplacedAndStillProducesValues()
        {
            var random = new XorShiftPerceptionRandom(0u);

            Assert.That(random.NextUInt(), Is.Not.EqualTo(0u));
        }

        [Test]
        public void ValuesStayInsideTheUnitInterval()
        {
            var random = new XorShiftPerceptionRandom(7u);

            for (int i = 0; i < 10000; i++)
            {
                float value = random.NextFloat01();
                Assert.That(value, Is.GreaterThanOrEqualTo(0f));
                Assert.That(value, Is.LessThan(1f));
            }
        }
    }
}
