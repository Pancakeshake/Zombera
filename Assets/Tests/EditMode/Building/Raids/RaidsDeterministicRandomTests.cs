// DeterministicRandom: pinned SplitMix64 vector, seed mixing, and range contracts.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    [TestFixture]
    public sealed class RaidsDeterministicRandomTests
    {
        [Test]
        public void SplitMix64_FirstOutputFromZeroState_IsPinnedVector_E220A8397B1DCDAF()
        {
            // The published SplitMix64 sequence for state 0 starts with these two values.
            var rng = default(DeterministicRandom);
            Assert.That(rng.NextUInt64(), Is.EqualTo(0xE220A8397B1DCDAFUL));
            Assert.That(rng.NextUInt64(), Is.EqualTo(0x6E789E6AA1B965F4UL));
        }

        [Test]
        public void SameSeed_ProducesIdentical64ValueStream()
        {
            var a = default(DeterministicRandom);
            var b = default(DeterministicRandom);
            a.Seed(7, 3, 11);
            b.Seed(7, 3, 11);

            for (var i = 0; i < 64; i++)
            {
                Assert.That(b.NextUInt64(), Is.EqualTo(a.NextUInt64()), "draw " + i);
            }
        }

        [Test]
        public void SeedMixing_WorldSeedChangesTheStream()
        {
            var a = default(DeterministicRandom);
            var b = default(DeterministicRandom);
            a.Seed(1, 2, 3);
            b.Seed(2, 2, 3);

            Assert.That(b.NextUInt64(), Is.Not.EqualTo(a.NextUInt64()));
        }

        [Test]
        public void SeedMixing_BaseIdChangesTheStream()
        {
            var a = default(DeterministicRandom);
            var b = default(DeterministicRandom);
            a.Seed(1, 2, 3);
            b.Seed(1, 3, 3);

            Assert.That(b.NextUInt64(), Is.Not.EqualTo(a.NextUInt64()));
        }

        [Test]
        public void SeedMixing_GameHourChangesTheStream()
        {
            var a = default(DeterministicRandom);
            var b = default(DeterministicRandom);
            a.Seed(1, 2, 3);
            b.Seed(1, 2, 4);

            Assert.That(b.NextUInt64(), Is.Not.EqualTo(a.NextUInt64()));
        }

        [Test]
        public void NextFloat01_StaysInHalfOpenUnitInterval()
        {
            var rng = default(DeterministicRandom);
            rng.Seed(123, 456, 789);

            for (var i = 0; i < 4096; i++)
            {
                var value = rng.NextFloat01();
                Assert.That(value, Is.GreaterThanOrEqualTo(0f));
                Assert.That(value, Is.LessThan(1f));
            }
        }

        [Test]
        public void NextInt_UsesMinInclusiveMaxExclusive()
        {
            var rng = default(DeterministicRandom);
            rng.Seed(9, 9, 9);

            for (var i = 0; i < 4096; i++)
            {
                var value = rng.NextInt(3, 9);
                Assert.That(value, Is.GreaterThanOrEqualTo(3));
                Assert.That(value, Is.LessThan(9));
            }
        }

        [Test]
        public void NextInt_EmptyOrReversedRange_ReturnsMinimum()
        {
            var rng = default(DeterministicRandom);
            rng.Seed(4, 5, 6);

            Assert.That(rng.NextInt(5, 5), Is.EqualTo(5));
            Assert.That(rng.NextInt(5, 3), Is.EqualTo(5));
        }

        [Test]
        public void NextUInt64_ConsecutiveDrawsDiffer()
        {
            var rng = default(DeterministicRandom);
            rng.Seed(1, 1, 1);

            var previous = rng.NextUInt64();
            for (var i = 1; i < 32; i++)
            {
                var current = rng.NextUInt64();
                Assert.That(current, Is.Not.EqualTo(previous), "draw " + i);
                previous = current;
            }
        }
    }
}
