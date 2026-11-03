// TradeTransaction: conservation, staleness, capacity failure, idempotent retry and stolen marks.
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Tests.Economy
{
    public sealed class TradeCommitTests
    {
        private static NpcWallet WalletWithBandages(int cash, int bandages)
        {
            var wallet = new NpcWallet("p:1", cash, true, StockTemplate.Medical, 7, 0, EconomyTuning.Default);
            wallet.TryAdd(TestSupport.CleanKey("med_bandage"), bandages);
            return wallet;
        }

        private static ItemContainer PlayerStore(int capacity)
        {
            var store = TestSupport.CreateStore("player", capacity);
            store.TryAdd(TestSupport.CleanKey("food_canned"), 10);
            store.TryAdd(TestSupport.CashKey(), 4000);
            return store;
        }

        private static TradeCommitRequest Request(
            TradeOffer offer,
            IItemStore player,
            NpcWallet wallet,
            int existingTransactionId)
        {
            return new TradeCommitRequest(
                offer,
                player,
                wallet,
                TestSupport.ReferencePrices(),
                TestSupport.Trader(0),
                TestSupport.Skills(50),
                0,
                existingTransactionId);
        }

        [Test]
        public void Commit_ConservesEveryDefIdAndCash()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var foodBefore = player.Count("food_canned") + wallet.Count("food_canned");
            var bandageBefore = player.Count("med_bandage") + wallet.Count("med_bandage");
            var cashBefore = player.Count(EconomyIds.CurrencyCash) + wallet.Cash;
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 2)
                .AddPlayerCash(200)
                .AddNpcGives("med_bandage", 1);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.True);
            Assert.That(player.Count("food_canned") + wallet.Count("food_canned"), Is.EqualTo(foodBefore));
            Assert.That(player.Count("med_bandage") + wallet.Count("med_bandage"), Is.EqualTo(bandageBefore));
            Assert.That(player.Count(EconomyIds.CurrencyCash) + wallet.Cash, Is.EqualTo(cashBefore));
            Assert.That(player.Count("food_canned"), Is.EqualTo(8));
            Assert.That(player.Count("med_bandage"), Is.EqualTo(1));
            Assert.That(player.Count(EconomyIds.CurrencyCash), Is.EqualTo(3800));
            Assert.That(wallet.Cash, Is.EqualTo(20200));
        }

        [Test]
        public void Commit_ReturnsTrustAndNegotiationXpWithoutApplyingThem()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 2)
                .AddPlayerCash(200)
                .AddNpcGives("med_bandage", 1);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.True);
            Assert.That(result.TrustAwarded, Is.EqualTo(1));
            Assert.That(result.NegotiationXp, Is.EqualTo(3));
            Assert.That(wallet.TrustGainedToday, Is.EqualTo(1));
        }

        [Test]
        public void Commit_ProducesNoNegativeQuantities()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 2)
                .AddPlayerCash(200)
                .AddNpcGives("med_bandage", 1);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.True);
            Assert.That(wallet.Cash, Is.GreaterThanOrEqualTo(0));
            for (var i = 0; i < player.Contents.Count; i++)
            {
                Assert.That(player.Contents[i].Quantity, Is.GreaterThan(0));
            }

            for (var i = 0; i < wallet.Contents.Count; i++)
            {
                Assert.That(wallet.Contents[i].Quantity, Is.GreaterThan(0));
            }
        }

        [Test]
        public void NegotiationXp_IsCappedAtTen()
        {
            var wallet = WalletWithBandages(20000, 1);
            wallet.TryAdd(TestSupport.CleanKey("weapon_glock"), 1);
            var player = TestSupport.CreateStore("player", 30000);
            player.TryAdd(TestSupport.CashKey(), 20000);
            var offer = new TradeOffer()
                .AddPlayerCash(10000)
                .AddNpcGives("weapon_glock", 1);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.True);
            Assert.That(result.NegotiationXp, Is.EqualTo(10));
        }

        [Test]
        public void StaleHoldings_MoveNothing()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 50)
                .AddNpcGives("med_bandage", 1);
            var before = TestSupport.Snapshot(player, wallet);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(TradeRefusal.StaleHoldings));
            Assert.That(TestSupport.Snapshot(player, wallet), Is.EqualTo(before));
        }

        [Test]
        public void CleanLine_CannotPassOnAStolenStack()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = TestSupport.CreateStore("player", 500);
            player.TryAdd(TestSupport.CleanKey("food_canned"), 10);
            player.TryAdd(TestSupport.StolenKey("food_canned", 99), 5);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 12)
                .AddNpcGives("med_bandage", 1);
            var before = TestSupport.Snapshot(player, wallet);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(TradeRefusal.StaleHoldings));
            Assert.That(TestSupport.Snapshot(player, wallet), Is.EqualTo(before));
        }

        [Test]
        public void PlayerOverweight_MovesNothing()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = TestSupport.CreateStore("player", 5);
            player.TryAdd(TestSupport.CleanKey("food_canned"), 5);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 3)
                .AddNpcGives("med_bandage", 1);
            var before = TestSupport.Snapshot(player, wallet);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(TradeRefusal.PlayerOverweight));
            Assert.That(TestSupport.Snapshot(player, wallet), Is.EqualTo(before));
        }

        [Test]
        public void RetryWithTheCommittedId_MovesNothingAndReturnsTheFirstResult()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 2)
                .AddPlayerCash(200)
                .AddNpcGives("med_bandage", 1);
            var transaction = new TradeTransaction();
            var first = transaction.TryCommit(Request(offer, player, wallet, 0));
            var before = TestSupport.Snapshot(player, wallet);

            var retry = transaction.TryCommit(Request(offer, player, wallet, first.TransactionId));

            Assert.That(retry.Ok, Is.True);
            Assert.That(retry.TransactionId, Is.EqualTo(first.TransactionId));
            Assert.That(retry.TrustAwarded, Is.EqualTo(first.TrustAwarded));
            Assert.That(TestSupport.Snapshot(player, wallet), Is.EqualTo(before));
        }

        [Test]
        public void UnknownRetryId_IsStaleAndMovesNothing()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 2)
                .AddNpcGives("med_bandage", 1);
            var before = TestSupport.Snapshot(player, wallet);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 999));

            Assert.That(result.Refusal, Is.EqualTo(TradeRefusal.StaleTransaction));
            Assert.That(TestSupport.Snapshot(player, wallet), Is.EqualTo(before));
        }

        [Test]
        public void NpcLootLine_ReachesThePlayerStolenFlagged()
        {
            var wallet = WalletWithBandages(20000, 5);
            var owner = EconomyKeys.PersonOwnerKey(99);
            wallet.TryAdd(new ItemStackKey("med_bandage", 1, owner), 2);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 3)
                .AddNpcGives("med_bandage", 1, owner);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.True);
            Assert.That(player.CountStolen("med_bandage"), Is.EqualTo(1));
            Assert.That(player.Count(new ItemStackKey("med_bandage", 1, owner)), Is.EqualTo(1));
        }

        [Test]
        public void CashLine_IsNeverStolenFlagged()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 3)
                .AddPlayerCash(200)
                .AddNpcGives("med_bandage", 1);

            var result = new TradeTransaction().TryCommit(Request(offer, player, wallet, 0));

            Assert.That(result.Ok, Is.True);
            Assert.That(wallet.CountStolen(EconomyIds.CurrencyCash), Is.EqualTo(0));
            Assert.That(player.CountStolen(EconomyIds.CurrencyCash), Is.EqualTo(0));
        }

        [Test]
        public void OwnerRefusal_FailsAndSignalsMinusFifteenTrust()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var owner = EconomyKeys.PersonOwnerKey(1);
            player.TryAdd(new ItemStackKey("med_bandage", 1, owner), 1);
            var offer = new TradeOffer()
                .AddPlayerGives("med_bandage", 1, owner)
                .AddNpcGives(EconomyIds.CurrencyCash, 5);
            var request = new TradeCommitRequest(
                offer,
                player,
                wallet,
                TestSupport.ReferencePrices(),
                TestSupport.Trader(0, 0, 0, owner),
                TestSupport.Skills(50),
                0,
                0);
            var before = TestSupport.Snapshot(player, wallet);

            var result = new TradeTransaction().TryCommit(request);

            Assert.That(result.Ok, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(TradeRefusal.OwnerRefusesStolen));
            Assert.That(result.TrustAwarded, Is.EqualTo(-15));
            Assert.That(TestSupport.Snapshot(player, wallet), Is.EqualTo(before));
        }

        [Test]
        public void RestoreNextTransactionId_AcceptsAValueAboveEveryCommittedId()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 2)
                .AddPlayerCash(200)
                .AddNpcGives("med_bandage", 1);
            var transaction = new TradeTransaction();
            var first = transaction.TryCommit(Request(offer, player, wallet, 0));

            var restored = transaction.RestoreNextTransactionId(first.TransactionId + 7);
            var second = transaction.TryCommit(Request(offer, player, wallet, 0));

            Assert.That(restored, Is.True);
            Assert.That(second.Ok, Is.True);
            Assert.That(second.TransactionId, Is.EqualTo(first.TransactionId + 7));
        }

        [Test]
        public void RestoreNextTransactionId_RejectsAValueThatCouldReuseACommittedId()
        {
            var wallet = WalletWithBandages(20000, 5);
            var player = PlayerStore(10000);
            var offer = new TradeOffer()
                .AddPlayerGives("food_canned", 2)
                .AddPlayerCash(200)
                .AddNpcGives("med_bandage", 1);
            var transaction = new TradeTransaction();
            var first = transaction.TryCommit(Request(offer, player, wallet, 0));

            var reused = transaction.RestoreNextTransactionId(first.TransactionId);
            var zero = transaction.RestoreNextTransactionId(0);
            var nextAfterRejection = transaction.NextTransactionId;
            var second = transaction.TryCommit(Request(offer, player, wallet, 0));

            Assert.That(reused, Is.False);
            Assert.That(zero, Is.False);
            Assert.That(nextAfterRejection, Is.EqualTo(first.TransactionId + 1));
            Assert.That(second.TransactionId, Is.EqualTo(first.TransactionId + 1));
        }

        [Test]
        public void TrustGain_IsCappedAtTenPerDay()
        {
            var wallet = WalletWithBandages(20000, 5);
            var total = 0;
            for (var i = 0; i < 12; i++)
            {
                total += wallet.TryRecordTrustGain(3);
            }

            Assert.That(total, Is.EqualTo(10));
            Assert.That(wallet.TryRecordTrustGain(3), Is.EqualTo(0));
            Assert.That(wallet.TryRecordTrustGain(4), Is.EqualTo(1));
        }
    }
}
