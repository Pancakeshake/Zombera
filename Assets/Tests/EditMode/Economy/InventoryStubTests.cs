// Real Inventory Store contract: atomic batch, exact rollback, exact stack keys, cash never stolen,
// plus NpcWallet's "no reservations" IItemStore surface.
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Tests.Economy
{
    public sealed class InventoryStoreContractTests
    {
        [Test]
        public void Move_ConservesQuantityAndMarksStolen()
        {
            var source = TestSupport.CreateStore("source", 10);
            var target = TestSupport.CreateStore("target", 10);
            var clean = TestSupport.CleanKey("food_canned");
            var stolen = EconomyKeys.PersonOwnerKey(7);
            source.TryAdd(in clean, 5);

            var tx = new ItemTransaction();
            tx.Add(source, target, in clean, 3, stolen);
            Assert.That(ItemTransactions.TryApply(in tx, out var failed), Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(failed, Is.EqualTo(-1));
            Assert.That(source.Count("food_canned"), Is.EqualTo(2));
            Assert.That(target.Count("food_canned"), Is.EqualTo(3));
            Assert.That(target.Count(new ItemStackKey("food_canned", 1, stolen)), Is.EqualTo(3));
            Assert.That(target.Count(in clean), Is.EqualTo(0));
            Assert.That(target.CountStolen("food_canned"), Is.EqualTo(3));
            Assert.That(target.Contents[0].StolenFromOwnerKey, Is.EqualTo(stolen));
        }

        [Test]
        public void TargetFull_RollsBackBothStoresExactly()
        {
            var source = TestSupport.CreateStore("source", 10);
            var target = TestSupport.CreateStore("target", 2);
            var key = TestSupport.CleanKey("food_canned");
            source.TryAdd(in key, 5);
            var before = TestSupport.Snapshot(source, target);

            var tx = new ItemTransaction();
            tx.Add(source, target, in key, 5, 0);
            Assert.That(ItemTransactions.TryApply(in tx, out var failed), Is.EqualTo(ItemTransactionResult.TargetFull));
            Assert.That(failed, Is.EqualTo(0));
            Assert.That(TestSupport.Snapshot(source, target), Is.EqualTo(before));
        }

        [Test]
        public void InsufficientSource_LeavesBothStoresIdentical()
        {
            var source = TestSupport.CreateStore("source", 10);
            var target = TestSupport.CreateStore("target", 10);
            var key = TestSupport.CleanKey("food_canned");
            source.TryAdd(in key, 2);
            var before = TestSupport.Snapshot(source, target);

            var tx = new ItemTransaction();
            tx.Add(source, target, in key, 6, 0);
            Assert.That(ItemTransactions.TryApply(in tx), Is.EqualTo(ItemTransactionResult.InsufficientSource));
            Assert.That(TestSupport.Snapshot(source, target), Is.EqualTo(before));
        }

        [Test]
        public void MultiLine_IsAllOrNothing()
        {
            var source = TestSupport.CreateStore("source", 20);
            var middle = TestSupport.CreateStore("middle", 10);
            var target = TestSupport.CreateStore("target", 0);
            var canned = TestSupport.CleanKey("food_canned");
            var bandage = TestSupport.CleanKey("med_bandage");
            source.TryAdd(in canned, 5);
            source.TryAdd(in bandage, 4);
            var before = TestSupport.Snapshot(source, middle, target);

            var tx = new ItemTransaction();
            tx.Add(source, middle, in canned, 3, 0);
            tx.Add(source, target, in bandage, 1, 0);
            Assert.That(ItemTransactions.TryApply(in tx, out var failed), Is.EqualTo(ItemTransactionResult.TargetFull));
            Assert.That(failed, Is.EqualTo(1));
            Assert.That(TestSupport.Snapshot(source, middle, target), Is.EqualTo(before));
        }

        [Test]
        public void InvalidLine_RejectsWholeBatch()
        {
            var source = TestSupport.CreateStore("source", 10);
            var target = TestSupport.CreateStore("target", 10);
            var key = TestSupport.CleanKey("food_canned");
            source.TryAdd(in key, 2);
            var before = TestSupport.Snapshot(source, target);

            var tx = new ItemTransaction();
            tx.Add(source, target, in key, 0, 0);
            Assert.That(ItemTransactions.TryApply(in tx), Is.EqualTo(ItemTransactionResult.InvalidLine));
            Assert.That(TestSupport.Snapshot(source, target), Is.EqualTo(before));
        }

        [Test]
        public void Cash_IgnoresAndClearsTheStolenMark()
        {
            var source = TestSupport.CreateStore("source", 1000);
            var target = TestSupport.CreateStore("target", 1000);
            var owner = EconomyKeys.PersonOwnerKey(9);
            source.TryAdd(TestSupport.CashKey(), 50);

            var tx = new ItemTransaction();
            tx.Add(source, target, TestSupport.CashKey(), 20, owner);
            Assert.That(ItemTransactions.TryApply(in tx), Is.EqualTo(ItemTransactionResult.Ok));
            Assert.That(target.Count("currency_cash"), Is.EqualTo(20));
            Assert.That(target.Count(TestSupport.CashKey()), Is.EqualTo(20));
            Assert.That(target.CountStolen("currency_cash"), Is.EqualTo(0));
            Assert.That(target.Contents[0].StolenFromOwnerKey, Is.EqualTo(0));
        }

        [Test]
        public void StacksMergeOnlyOnAnEqualKey()
        {
            var store = TestSupport.CreateStore("store", 100);
            var normalClean = TestSupport.CleanKey("food_canned");
            var goodClean = new ItemStackKey("food_canned", 2, 0);
            var normalStolen = TestSupport.StolenKey("food_canned", 99);

            store.TryAdd(in normalClean, 2);
            store.TryAdd(in normalClean, 3);
            store.TryAdd(in goodClean, 4);
            store.TryAdd(in normalStolen, 5);

            Assert.That(store.Count("food_canned"), Is.EqualTo(14));
            Assert.That(store.Count(in normalClean), Is.EqualTo(5));
            Assert.That(store.Count(in goodClean), Is.EqualTo(4));
            Assert.That(store.Count(in normalStolen), Is.EqualTo(5));
            Assert.That(store.CountStolen("food_canned"), Is.EqualTo(5));
            Assert.That(store.Contents.Count, Is.EqualTo(3));
        }

        [Test]
        public void Capacity_IsCountedInUnits()
        {
            var store = TestSupport.CreateStore("store", 3);
            var key = TestSupport.CleanKey("food_canned");
            Assert.That(store.CanAdd(in key, 3), Is.True);
            Assert.That(store.TryAdd(in key, 3), Is.True);
            Assert.That(store.CanAdd(in key, 1), Is.False);
            Assert.That(store.TryAdd(in key, 1), Is.False);
        }

        [Test]
        public void NpcWallet_OwnerIsAPersonAndCashKeyIsClean()
        {
            var wallet = new NpcWallet(
                "p:123456",
                100,
                true,
                StockTemplate.Grocer,
                1,
                0,
                EconomyTuning.Default);
            Assert.That(wallet.Owner.Kind, Is.EqualTo(OwnerKind.Person));
            Assert.That(wallet.Owner.PersonId, Is.EqualTo(123456));
            Assert.That(wallet.Owner.StolenKey, Is.EqualTo(EconomyKeys.PersonOwnerKey(123456)));
            var cash = wallet.Contents[0];
            Assert.That(
                new ItemStackKey(cash.DefId, (byte)cash.Quality, cash.StolenFromOwnerKey),
                Is.EqualTo(TestSupport.CashKey()));
        }

        [Test]
        public void NpcWallet_HasNoReservationsAndReleasesAsANoop()
        {
            var wallet = new NpcWallet("p:9", 100, false, StockTemplate.Pockets, 1, 0, EconomyTuning.Default);
            wallet.RemoveAll(null);
            var key = TestSupport.CleanKey("food_canned");
            wallet.TryAdd(in key, 2);

            Assert.That(wallet.TryReserve(in key, 0L, 1, 42L, out var reservationId), Is.False);
            Assert.That(reservationId, Is.EqualTo(0));
            wallet.Release(0);
            wallet.Release(12345);
            Assert.That(wallet.Count(in key), Is.EqualTo(2));
            Assert.That(wallet.CountTag("anything"), Is.EqualTo(0));
        }

        [Test]
        public void NpcWallet_InstanceIdsAreStableAcrossOtherLineRemovals()
        {
            var wallet = new NpcWallet("p:9", 0, false, StockTemplate.Pockets, 1, 0, EconomyTuning.Default);
            wallet.RemoveAll(null);
            wallet.TryAdd(new ItemStackKey("food_canned", 1, 0), 2);
            wallet.TryAdd(new ItemStackKey("med_bandage", 1, 0), 3);
            var bandage = FindInstance(wallet, "med_bandage");
            var before = bandage.InstanceId;

            wallet.TryRemove(new ItemStackKey("food_canned", 1, 0), 1, null);

            Assert.That(before, Is.Not.EqualTo(0));
            Assert.That(FindInstance(wallet, "med_bandage").InstanceId, Is.EqualTo(before));
            Assert.That(wallet.TryRemoveInstance(before, 2, null), Is.True);
            Assert.That(wallet.Count("med_bandage"), Is.EqualTo(1));
        }

        private static ItemInstance FindInstance(NpcWallet wallet, string defId)
        {
            var contents = wallet.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (string.Equals(contents[i].DefId, defId, System.StringComparison.Ordinal))
                {
                    return contents[i];
                }
            }

            return null;
        }
    }
}
