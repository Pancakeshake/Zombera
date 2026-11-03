// Cash must commit at the one quality a real ItemContainer uses by default: ItemQuality.Common.
// These tests add cash the way the game does (TryAdd(defId, n), no test cash key) and fail if a
// money path still talks to the store at quality 0.
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Tests.Economy
{
    public sealed class RealStoreCashTests
    {
        private const string Can = "food_canned";
        private const string Glock = "weapon_glock";

        private static ItemContainer RealStore(int capacity)
        {
            return TestSupport.CreateStore("player", capacity);
        }

        private static NpcWallet Wallet(int cash)
        {
            return new NpcWallet("p:42", cash, true, StockTemplate.Medical, 3, 0, EconomyTuning.Default);
        }

        private static TradeCommitRequest Request(TradeOffer offer, IItemStore player, NpcWallet wallet)
        {
            return new TradeCommitRequest(
                offer,
                player,
                wallet,
                TestSupport.ReferencePrices(),
                TestSupport.Trader(0),
                TestSupport.Skills(50),
                0,
                0);
        }

        private static int CanonicalCash(IItemStore store)
        {
            return store.Count(new ItemStackKey(
                EconomyIds.CurrencyCash,
                (byte)ItemQuality.Common,
                0));
        }

        [Test]
        public void PlayerCashToNpcWallet_CommitsAndConservesCash()
        {
            var player = RealStore(10000);
            Assert.That(player.TryAdd(EconomyIds.CurrencyCash, 2000), Is.True);
            var wallet = Wallet(0);
            Assert.That(wallet.TryAdd(Can, 2), Is.True);
            var before = player.Count(EconomyIds.CurrencyCash) + wallet.Cash;

            var offer = new TradeOffer().AddPlayerCash(1200).AddNpcGives(Can, 2);
            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet));

            Assert.That(result.Ok, Is.True, "refusal=" + result.Refusal);
            Assert.That(player.Count(EconomyIds.CurrencyCash) + wallet.Cash, Is.EqualTo(before));
            Assert.That(player.Count(EconomyIds.CurrencyCash), Is.EqualTo(800));
            Assert.That(wallet.Cash, Is.EqualTo(1200));
            Assert.That(CanonicalCash(player), Is.EqualTo(800));
        }

        [Test]
        public void NpcCashReachesTheRealStore_ThenThePlayerSpendsItAgain()
        {
            var player = RealStore(10000);
            Assert.That(player.TryAdd(Glock, 1), Is.True);
            Assert.That(player.TryAdd(EconomyIds.CurrencyCash, 100), Is.True);
            var wallet = Wallet(500);
            Assert.That(wallet.TryAdd(Can, 1), Is.True);
            var before = player.Count(EconomyIds.CurrencyCash) + wallet.Cash;

            var earned = new TradeTransaction().TryCommit(Request(
                new TradeOffer().AddPlayerGives(Glock, 1).AddNpcCash(500),
                player,
                wallet));
            Assert.That(earned.Ok, Is.True, "first refusal=" + earned.Refusal);
            Assert.That(CanonicalCash(player), Is.EqualTo(600),
                "NPC cash must land in the real store at Common and merge with the cash already there");

            var spent = new TradeTransaction().TryCommit(Request(
                new TradeOffer().AddPlayerCash(500).AddNpcGives(Can, 1),
                player,
                wallet));
            Assert.That(spent.Ok, Is.True, "second refusal=" + spent.Refusal);
            Assert.That(player.Count(EconomyIds.CurrencyCash) + wallet.Cash, Is.EqualTo(before));
            Assert.That(CanonicalCash(player), Is.EqualTo(100));
            Assert.That(wallet.Cash, Is.EqualTo(500));
        }

        [Test]
        public void PocketTakeCashTake_LandsInTheRealStoreAtCommon()
        {
            var wallet = Wallet(1000);
            var thief = RealStore(5000);
            var expected = PocketTake.CashShare(wallet.Cash, 50, EconomyTuning.Default);

            var moved = PocketTake.TakePocket(
                wallet,
                thief,
                EconomyKeys.PersonOwnerKey(42),
                50,
                0,
                EconomyTuning.Default);

            Assert.That(moved, Is.EqualTo(1));
            Assert.That(expected, Is.GreaterThan(0));
            Assert.That(wallet.Cash, Is.EqualTo(1000 - expected));
            Assert.That(thief.Count(EconomyIds.CurrencyCash), Is.EqualTo(expected));
            Assert.That(CanonicalCash(thief), Is.EqualTo(expected));
        }

        [Test]
        public void NpcWalletCashKey_IsTheCanonicalQuality()
        {
            var wallet = Wallet(100);
            var cash = wallet.Contents[0];
            Assert.That(cash.DefId, Is.EqualTo(EconomyIds.CurrencyCash));
            Assert.That((byte)cash.Quality, Is.EqualTo((byte)ItemQuality.Common));
            Assert.That(wallet.Count(new ItemStackKey(
                EconomyIds.CurrencyCash,
                (byte)ItemQuality.Common,
                0)), Is.EqualTo(100));
            Assert.That(wallet.TryRemove(
                new ItemStackKey(EconomyIds.CurrencyCash, (byte)ItemQuality.Poor, 0),
                1,
                null), Is.False);
        }
    }
}
