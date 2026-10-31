// Determinism: the same (seed, day) reproduces identical stock and pockets.
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class DeterminismTests
    {
        [Test]
        public void SameSeed_ProducesIdenticalTraderStock()
        {
            var first = new NpcWallet("p:1", 1000, true, StockTemplate.Weapons, 1234, 0, EconomyTuning.Default);
            var second = new NpcWallet("p:1", 1000, true, StockTemplate.Weapons, 1234, 0, EconomyTuning.Default);
            Assert.That(TestSupport.Snapshot(second), Is.EqualTo(TestSupport.Snapshot(first)));
        }

        [Test]
        public void DifferentSeeds_ProduceDifferentTraderStock()
        {
            var first = new NpcWallet("p:1", 1000, true, StockTemplate.Weapons, 1, 0, EconomyTuning.Default);
            var second = new NpcWallet("p:1", 1000, true, StockTemplate.Weapons, 2, 0, EconomyTuning.Default);
            Assert.That(TestSupport.Snapshot(second), Is.Not.EqualTo(TestSupport.Snapshot(first)));
        }

        [Test]
        public void TraderStock_IsAlwaysEightToTwentyLines()
        {
            for (var seed = 0; seed < 40; seed++)
            {
                var wallet = new NpcWallet("p:1", 1000, true, StockTemplate.Grocer, seed, 0, EconomyTuning.Default);
                Assert.That(wallet.Lines.Count, Is.InRange(8, 20), "seed " + seed);
            }
        }

        [Test]
        public void SamePocketSeed_ProducesIdenticalPockets()
        {
            var first = PocketGenerator.Generate(987654321u, EconomyTuning.Default);
            var second = PocketGenerator.Generate(987654321u, EconomyTuning.Default);
            Assert.That(TestSupport.LineSnapshot(second), Is.EqualTo(TestSupport.LineSnapshot(first)));
        }

        [Test]
        public void Pocket_IsAlwaysZeroToThreeItems()
        {
            for (uint seed = 0; seed < 100; seed++)
            {
                var pocket = PocketGenerator.Generate(seed, EconomyTuning.Default);
                Assert.That(pocket.Count, Is.InRange(0, 3), "seed " + seed);
            }
        }

        [Test]
        public void Restock_IsDeterministicForTheSameSeedAndDay()
        {
            var first = new NpcWallet("p:1", 1000, true, StockTemplate.Hardware, 77, 0, EconomyTuning.Default);
            var second = new NpcWallet("p:1", 1000, true, StockTemplate.Hardware, 77, 0, EconomyTuning.Default);
            first.AdvanceDay(3, 0.0);
            second.AdvanceDay(3, 0.0);
            Assert.That(TestSupport.Snapshot(second), Is.EqualTo(TestSupport.Snapshot(first)));
        }

        [Test]
        public void SameSeedSameDay_ProducesIdenticalLines()
        {
            var first = StockGenerator.GenerateTraderLines(42, 9, StockTemplate.Medical, EconomyTuning.Default);
            var second = StockGenerator.GenerateTraderLines(42, 9, StockTemplate.Medical, EconomyTuning.Default);
            Assert.That(TestSupport.LineSnapshot(second), Is.EqualTo(TestSupport.LineSnapshot(first)));
        }
    }
}
