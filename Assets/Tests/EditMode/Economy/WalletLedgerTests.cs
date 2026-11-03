// Wallet ledger: delta-only round-trip, transient keys, 3-day restock and 25%/day cash regen.
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class WalletLedgerTests
    {
        private static NpcWallet NewTrader(string key, int cash, int seed)
        {
            return new NpcWallet(key, cash, true, StockTemplate.Grocer, seed, 0, EconomyTuning.Default);
        }

        [TestCase(0, 4000)]
        [TestCase(1700, 10800)]
        [TestCase(6800, 31200)]
        [TestCase(8000, 36000)]
        [TestCase(10000, 40000)]
        public void TillFormula_MatchesPlan(int profileCash, int expected)
        {
            Assert.That(NpcWallet.TillFor(profileCash), Is.EqualTo(expected));
        }

        [TestCase(true, 8000, 36000)]
        [TestCase(false, 8000, 8000)]
        [TestCase(false, -5, 0)]
        public void Create_UsesTillForTradersAndProfileCashForCivilians(bool isTrader, int profileCash, int expected)
        {
            var wallet = NpcWallet.Create(
                "p:5", profileCash, isTrader, StockTemplate.Grocer, 5, 0, EconomyTuning.Default);
            Assert.That(wallet.StartCash, Is.EqualTo(expected));
            Assert.That(wallet.Cash, Is.EqualTo(expected));
        }

        [Test]
        public void Ledger_RoundTripsDeltasExactly()
        {
            var ledger = new NpcWalletLedger();
            var wallet = ledger.GetOrCreate("p:5", 1000, true, StockTemplate.Grocer, 11, 0, EconomyTuning.Default);
            wallet.TryAdd(TestSupport.CleanKey("food_water"), 4);
            wallet.TryRemove(TestSupport.CashKey(), 250, null);
            wallet.AdvanceDay(1, 0.0);
            var text = ledger.Serialise();
            Assert.That(text, Is.Not.Empty);

            var restored = new NpcWalletLedger();
            restored.Deserialise(text, EconomyTuning.Default);
            var copy = restored.Get("p:5");

            Assert.That(copy.Cash, Is.EqualTo(wallet.Cash));
            Assert.That(copy.RestockDay, Is.EqualTo(wallet.RestockDay));
            Assert.That(copy.LastAdvancedDay, Is.EqualTo(wallet.LastAdvancedDay));
            Assert.That(TestSupport.Snapshot(copy), Is.EqualTo(TestSupport.Snapshot(wallet)));
        }

        [Test]
        public void UntouchedWallets_SerialiseToNothing()
        {
            var ledger = new NpcWalletLedger();
            ledger.GetOrCreate("p:1", 1000, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default);
            Assert.That(ledger.Serialise(), Is.Empty);
        }

        [Test]
        public void TransientCrowdKeys_AreNeverSerialised()
        {
            var ledger = new NpcWalletLedger();
            var wallet = ledger.GetOrCreate("c:abc", 120, false, StockTemplate.Pockets, 2, 0, EconomyTuning.Default);
            wallet.TryAdd(TestSupport.CashKey(), 25);
            var text = ledger.Serialise();
            Assert.That(text, Is.Empty);
            Assert.That(text.Contains("c:abc"), Is.False);
        }

        [Test]
        public void PersistedKeys_SerialiseInOrdinalOrder()
        {
            var first = new NpcWalletLedger();
            var second = new NpcWalletLedger();
            first.GetOrCreate("p:2", 1000, true, StockTemplate.Grocer, 2, 0, EconomyTuning.Default)
                .TryAdd(TestSupport.CashKey(), 5);
            first.GetOrCreate("p:1", 1000, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default)
                .TryAdd(TestSupport.CashKey(), 5);
            second.GetOrCreate("p:1", 1000, true, StockTemplate.Grocer, 1, 0, EconomyTuning.Default)
                .TryAdd(TestSupport.CashKey(), 5);
            second.GetOrCreate("p:2", 1000, true, StockTemplate.Grocer, 2, 0, EconomyTuning.Default)
                .TryAdd(TestSupport.CashKey(), 5);
            Assert.That(first.Serialise(), Is.EqualTo(second.Serialise()));
            Assert.That(first.Serialise().IndexOf("p:1", System.StringComparison.Ordinal),
                Is.LessThan(first.Serialise().IndexOf("p:2", System.StringComparison.Ordinal)));
        }

        [Test]
        public void Restock_RerollsEveryThreeDaysAndKeepsPlayerLinesAndRemovals()
        {
            var wallet = NewTrader("p:5", 1000, 5);
            wallet.TryAdd(TestSupport.CleanKey("food_water"), 3);
            var removedDefId = FindRemovableDefId(wallet);
            TestSupport.RemoveAll(wallet, removedDefId);

            wallet.AdvanceDay(2, 0.0);
            Assert.That(wallet.RestockDay, Is.EqualTo(0));
            wallet.AdvanceDay(3, 0.0);

            Assert.That(wallet.RestockDay, Is.EqualTo(3));
            Assert.That(wallet.Count(removedDefId), Is.EqualTo(0));
            var kept = false;
            for (var i = 0; i < wallet.Lines.Count; i++)
            {
                var line = wallet.Lines[i];
                if (line.Source == WalletLineSource.Player
                    && line.DefId == "food_water"
                    && line.Quantity >= 3)
                {
                    kept = true;
                }
            }

            Assert.That(kept, Is.True, "player-sold line must survive the reroll");
        }

        [Test]
        public void Cash_RegeneratesTwentyFivePercentPerDayCappedAtStart()
        {
            var wallet = NewTrader("p:5", 1000, 5);
            wallet.TryRemove(TestSupport.CashKey(), 400, null);

            wallet.AdvanceDay(1, 0.0);
            Assert.That(wallet.Cash, Is.EqualTo(700));
            wallet.AdvanceDay(2, 0.0);
            Assert.That(wallet.Cash, Is.EqualTo(775));
            wallet.AdvanceDay(3, 0.0);
            Assert.That(wallet.Cash, Is.EqualTo(832));

            wallet.AdvanceDay(120, 0.0);
            Assert.That(wallet.Cash, Is.EqualTo(1000));
        }

        [Test]
        public void RestockAndCashRegen_StopAtCollapseSixtyPercent()
        {
            var wallet = NewTrader("p:5", 1000, 5);
            wallet.TryRemove(TestSupport.CashKey(), 400, null);
            var removedDefId = FindRemovableDefId(wallet);
            TestSupport.RemoveAll(wallet, removedDefId);

            wallet.AdvanceDay(3, 0.60);

            Assert.That(wallet.Cash, Is.EqualTo(600));
            Assert.That(wallet.RestockDay, Is.EqualTo(0));
            Assert.That(wallet.Count(removedDefId), Is.EqualTo(0));
        }

        [Test]
        public void RestockDay_AdvancesByThreeFromTheLastReroll()
        {
            var wallet = NewTrader("p:5", 1000, 5);
            wallet.AdvanceDay(3, 0.0);
            Assert.That(wallet.RestockDay, Is.EqualTo(3));
            wallet.AdvanceDay(5, 0.0);
            Assert.That(wallet.RestockDay, Is.EqualTo(3));
            wallet.AdvanceDay(6, 0.0);
            Assert.That(wallet.RestockDay, Is.EqualTo(6));
        }

        private static string FindRemovableDefId(NpcWallet wallet)
        {
            for (var i = 0; i < wallet.Lines.Count; i++)
            {
                var line = wallet.Lines[i];
                if (!line.Removed && line.Quantity > 0 && line.DefId != "food_water")
                {
                    return line.DefId;
                }
            }

            return "food_canned";
        }
    }
}
