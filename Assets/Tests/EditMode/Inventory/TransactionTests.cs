using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class TransactionTests
    {
        [Test]
        public void TryApply_ThreeLinesAcrossStores_LandsEachInstanceOnce()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var a = Bag("a", ids, catalog);
            var b = Bag("b", ids, catalog);
            var c = Bag("c", ids, catalog);
            var target = Bag("target", ids, catalog);

            InventoryFixtures.Add(a, InventoryFixtures.Sword, 1);
            InventoryFixtures.Add(b, InventoryFixtures.Knife, 1);
            InventoryFixtures.Add(c, InventoryFixtures.Blade120, 1);
            var swordId = InventoryFixtures.Single(a, InventoryFixtures.Sword).InstanceId;
            var knifeId = InventoryFixtures.Single(b, InventoryFixtures.Knife).InstanceId;
            var bladeId = InventoryFixtures.Single(c, InventoryFixtures.Blade120).InstanceId;
            var targetVersion = target.Version;

            var tx = new ItemTransaction()
                .AddInstance(a, target, swordId, 1)
                .AddInstance(b, target, knifeId, 1)
                .AddInstance(c, target, bladeId, 1);

            var result = ItemTransactions.TryApply(tx, out var failedLine);

            Assert.AreEqual(ItemTransactionResult.Ok, result);
            Assert.AreEqual(-1, failedLine);
            Assert.AreEqual(3, target.Contents.Count);
            Assert.AreEqual(0, a.Count(InventoryFixtures.Sword));
            Assert.AreEqual(0, b.Count(InventoryFixtures.Knife));
            Assert.AreEqual(0, c.Count(InventoryFixtures.Blade120));
            Assert.IsTrue(HasInstance(target, swordId));
            Assert.IsTrue(HasInstance(target, knifeId));
            Assert.IsTrue(HasInstance(target, bladeId));
            Assert.Greater(target.Version, targetVersion);
        }

        [Test]
        public void TryApply_FailingThirdLine_LeavesEveryStoreAndVersionUnchanged()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var s1 = Bag("s1", ids, catalog);
            var s2 = Bag("s2", ids, catalog);
            var s3 = Bag("s3", ids, catalog);
            var target = Bag("target", ids, catalog);

            InventoryFixtures.Add(s1, InventoryFixtures.Sword, 1);
            InventoryFixtures.Add(s2, InventoryFixtures.Knife, 1);
            InventoryFixtures.Add(s3, InventoryFixtures.Bandage, 1);
            var s1Version = s1.Version;
            var s2Version = s2.Version;
            var s3Version = s3.Version;
            var targetVersion = target.Version;

            var tx = new ItemTransaction()
                .Add(s1, target, new ItemStackKey(InventoryFixtures.Sword, 1, 0L), 1)
                .Add(s2, target, new ItemStackKey(InventoryFixtures.Knife, 1, 0L), 1)
                .Add(s3, target, new ItemStackKey(InventoryFixtures.Bandage, 1, 0L), 5);

            var result = ItemTransactions.TryApply(tx, out var failedLine);

            Assert.AreEqual(ItemTransactionResult.InsufficientSource, result);
            Assert.AreEqual(2, failedLine);
            Assert.AreEqual(s1Version, s1.Version);
            Assert.AreEqual(s2Version, s2.Version);
            Assert.AreEqual(s3Version, s3.Version);
            Assert.AreEqual(targetVersion, target.Version);
            Assert.AreEqual(1, s1.Count(InventoryFixtures.Sword));
            Assert.AreEqual(1, s2.Count(InventoryFixtures.Knife));
            Assert.AreEqual(1, s3.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(0, target.Contents.Count);
        }

        [Test]
        public void TryApply_FailingStoreMidApply_RewindsMergedQuantitiesExactly()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var source = Bag("source", ids, catalog);
            var target = Bag("target", ids, catalog);
            var second = Bag("second", ids, catalog);
            var failingBag = Bag("failing", ids, catalog);
            var failing = new FailingStore(failingBag);

            InventoryFixtures.Add(source, InventoryFixtures.Ammo, 5);
            InventoryFixtures.Add(target, InventoryFixtures.Ammo, 3);
            InventoryFixtures.Add(second, InventoryFixtures.Food, 2);
            var sourceVersion = source.Version;
            var targetVersion = target.Version;
            var secondVersion = second.Version;

            var tx = new ItemTransaction()
                .Add(source, target, new ItemStackKey(InventoryFixtures.Ammo, 1, 0L), 2)
                .Add(second, failing, new ItemStackKey(InventoryFixtures.Food, 1, 0L), 2);

            var result = ItemTransactions.TryApply(tx, out var failedLine);

            Assert.AreEqual(ItemTransactionResult.InvalidLine, result);
            Assert.AreEqual(1, failedLine);
            Assert.AreEqual(5, source.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(3, target.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(2, second.Count(InventoryFixtures.Food));
            Assert.AreEqual(0, failing.Count(InventoryFixtures.Food));
            Assert.AreEqual(sourceVersion, source.Version);
            Assert.AreEqual(targetVersion, target.Version);
            Assert.AreEqual(secondVersion, second.Version);
        }

        [Test]
        public void MarkStolen_SplitsStack_MarksNonCash_LeavesCashClean()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var source = Bag("source", ids, catalog);
            var target = Bag("target", ids, catalog);
            var cashSource = Bag("cash-source", ids, catalog);
            var cashTarget = Bag("cash-target", ids, catalog);

            InventoryFixtures.Add(source, InventoryFixtures.Bandage, 3);
            InventoryFixtures.Add(target, InventoryFixtures.Bandage, 1);
            InventoryFixtures.Add(cashSource, InventoryFixtures.Cash, 5);
            InventoryFixtures.Add(cashTarget, InventoryFixtures.Cash, 1);

            var bandageSourceId = InventoryFixtures.Single(
                source,
                InventoryFixtures.Bandage).InstanceId;

            var stolenTx = new ItemTransaction().Add(
                source,
                target,
                new ItemStackKey(InventoryFixtures.Bandage, 1, 0L),
                2,
                777L);
            Assert.AreEqual(ItemTransactionResult.Ok, ItemTransactions.TryApply(stolenTx));

            Assert.AreEqual(3, target.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(1, target.Count(new ItemStackKey(InventoryFixtures.Bandage, 1, 0L)));
            Assert.AreEqual(2, target.Count(new ItemStackKey(InventoryFixtures.Bandage, 1, 777L)));
            Assert.AreEqual(2, target.CountStolen(InventoryFixtures.Bandage));
            Assert.AreEqual(1, source.Count(InventoryFixtures.Bandage));
            Assert.AreNotEqual(
                bandageSourceId,
                target.Contents[1].InstanceId);

            var cashTx = new ItemTransaction().Add(
                cashSource,
                cashTarget,
                new ItemStackKey(InventoryFixtures.Cash, 1, 0L),
                3,
                999L);
            Assert.AreEqual(ItemTransactionResult.Ok, ItemTransactions.TryApply(cashTx));

            Assert.AreEqual(4, cashTarget.Count(InventoryFixtures.Cash));
            Assert.AreEqual(0, cashTarget.CountStolen(InventoryFixtures.Cash));
            Assert.AreEqual(0L, InventoryFixtures.Single(
                cashTarget,
                InventoryFixtures.Cash).StolenFromOwnerKey);
            Assert.AreEqual(2, cashSource.Count(InventoryFixtures.Cash));
        }

        [Test]
        public void TryApply_DefIdLineTakesAnyQuality_AndMarksEveryChunk()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var source = Bag("source", ids, catalog);
            var target = Bag("target", ids, catalog);
            InventoryFixtures.Add(source, InventoryFixtures.Bandage, 3);
            InventoryFixtures.Add(source, InventoryFixtures.Bandage, 2, ItemQuality.Good);

            var tx = new ItemTransaction().Add(
                source,
                target,
                InventoryFixtures.Bandage,
                4,
                555L);
            Assert.AreEqual(1, tx.Lines.Count);
            Assert.AreEqual(ItemTransactionResult.Ok, ItemTransactions.TryApply(tx));

            Assert.AreEqual(4, target.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(4, target.CountStolen(InventoryFixtures.Bandage));
            Assert.AreEqual(1, source.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(
                ItemQuality.Good,
                InventoryFixtures.Single(source, InventoryFixtures.Bandage).Quality);
            Assert.AreEqual(2, target.Contents.Count);
        }

        [Test]
        public void TryApply_LineHittingAnotherOwnersReservation_ReturnsReserved()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var source = Bag("source", ids, catalog);
            var target = Bag("target", ids, catalog);
            InventoryFixtures.Add(source, InventoryFixtures.Bandage, 5);

            var key = new ItemStackKey(InventoryFixtures.Bandage, 1, 0L);
            source.ReservationViewOwnerKey = 1L;
            Assert.IsTrue(source.TryReserve(key, 0L, 5, 1L, out var reservationId));
            source.ReservationViewOwnerKey = 2L;
            var sourceVersion = source.Version;
            var targetVersion = target.Version;

            var tx = new ItemTransaction().Add(source, target, key, 2);
            var result = ItemTransactions.TryApply(tx, out var failedLine);

            Assert.AreEqual(ItemTransactionResult.Reserved, result);
            Assert.AreEqual(0, failedLine);
            Assert.AreEqual(0, source.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(0, target.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(sourceVersion, source.Version);
            Assert.AreEqual(targetVersion, target.Version);

            source.ReservationViewOwnerKey = 1L;
            Assert.AreEqual(5, source.Count(InventoryFixtures.Bandage));
            source.Release(reservationId);
            Assert.AreEqual(5, source.Count(InventoryFixtures.Bandage));
        }

        private static ItemContainer Bag(
            string id,
            ItemInstanceIdAllocator ids,
            ItemCatalog catalog)
        {
            return InventoryFixtures.NewWeightBag(
                id,
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);
        }

        private static bool HasInstance(ItemContainer bag, long instanceId)
        {
            var contents = bag.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (contents[i].InstanceId == instanceId)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
