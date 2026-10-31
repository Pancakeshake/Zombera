// TakePocket: Thieving cash share, one stolen pocket line, and an empty pocket returning zero.
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Tests.Economy
{
    public sealed class TakePocketTests
    {
        private static NpcWallet Civilian(int cash, int seed)
        {
            return new NpcWallet("p:9", cash, false, StockTemplate.Pockets, seed, 0, EconomyTuning.Default);
        }

        private static void ClearItems(NpcWallet wallet)
        {
            for (var i = wallet.Lines.Count - 1; i >= 0; i--)
            {
                var line = wallet.Lines[i];
                if (!line.Removed && line.Quantity > 0)
                {
                    var key = line.Key;
                    wallet.TryRemove(in key, line.Quantity, null);
                }
            }
        }

        [TestCase(1, 150)]
        [TestCase(50, 381)]
        [TestCase(100, 500)]
        public void CashShare_MatchesTheThievingFormula(int level, int expected)
        {
            var wallet = Civilian(1000, 1);
            ClearItems(wallet);
            var thief = TestSupport.CreateStore("thief", 5000);

            var moved = PocketTake.TakePocket(
                wallet,
                thief,
                EconomyKeys.PersonOwnerKey(9),
                level,
                0,
                EconomyTuning.Default);

            Assert.That(moved, Is.EqualTo(1));
            Assert.That(wallet.Cash, Is.EqualTo(1000 - expected));
            Assert.That(thief.Count(EconomyIds.CurrencyCash), Is.EqualTo(expected));
        }

        [Test]
        public void CashShare_IsNeverStolenFlagged()
        {
            var wallet = Civilian(1000, 1);
            ClearItems(wallet);
            var thief = TestSupport.CreateStore("thief", 5000);

            PocketTake.TakePocket(
                wallet,
                thief,
                EconomyKeys.PersonOwnerKey(9),
                50,
                0,
                EconomyTuning.Default);

            Assert.That(thief.CountStolen(EconomyIds.CurrencyCash), Is.EqualTo(0));
            Assert.That(thief.Contents[0].StolenFromOwnerKey, Is.EqualTo(0));
        }

        [Test]
        public void ItemPocket_IsTakenAsOneStolenLine()
        {
            var seed = FirstSeedWithPocketItems();
            var wallet = Civilian(0, seed);
            var first = FirstPocketLine(wallet);
            Assert.That(first, Is.Not.Null);
            var firstDefId = first.DefId;
            var firstQuantity = first.Quantity;
            var before = wallet.Count(firstDefId);
            var thief = TestSupport.CreateStore("thief", 100);

            var moved = PocketTake.TakePocket(
                wallet,
                thief,
                EconomyKeys.PersonOwnerKey(9),
                50,
                0,
                EconomyTuning.Default);

            Assert.That(moved, Is.EqualTo(1));
            Assert.That(thief.CountStolen(firstDefId), Is.EqualTo(firstQuantity));
            Assert.That(wallet.Count(firstDefId), Is.EqualTo(before - firstQuantity));
        }

        [Test]
        public void EmptyPocket_ReturnsZero()
        {
            var wallet = Civilian(0, 1);
            ClearItems(wallet);
            var thief = TestSupport.CreateStore("thief", 100);

            var moved = PocketTake.TakePocket(
                wallet,
                thief,
                EconomyKeys.PersonOwnerKey(9),
                100,
                0,
                EconomyTuning.Default);

            Assert.That(moved, Is.EqualTo(0));
            Assert.That(thief.Contents.Count, Is.EqualTo(0));
        }

        [Test]
        public void CashShareAtLevelOne_IsFifteenPercent()
        {
            Assert.That(PocketTake.CashShare(1000, 1, EconomyTuning.Default), Is.EqualTo(150));
        }

        [Test]
        public void CashShareAtMastery_IsFiftyPercent()
        {
            Assert.That(PocketTake.CashShare(1000, 100, EconomyTuning.Default), Is.EqualTo(500));
        }

        private static int FirstSeedWithPocketItems()
        {
            for (uint seed = 0; seed < 1000; seed++)
            {
                if (PocketGenerator.Generate(seed, EconomyTuning.Default).Count > 0)
                {
                    return (int)seed;
                }
            }

            NUnit.Framework.Assert.Fail("no seed produced pocket items");
            return 0;
        }

        private static NpcWalletLine FirstPocketLine(NpcWallet wallet)
        {
            for (var i = 0; i < wallet.Lines.Count; i++)
            {
                var line = wallet.Lines[i];
                if (line.Source == WalletLineSource.Pocket && !line.Removed && line.Quantity > 0)
                {
                    return line;
                }
            }

            return null;
        }
    }
}
