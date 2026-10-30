using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class ApiShapeTests
    {
        [Test]
        public void MoneyApiShape_CallsEveryIItemStoreMemberThroughTheInterface()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            IItemStore store = InventoryFixtures.NewWeightBag(
                "money-ledger",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);

            Assert.AreEqual("money-ledger", store.StoreId);
            Assert.AreEqual(ItemOwner.Player, store.Owner);
            var version = store.Version;
            store.ReservationViewOwnerKey = 7L;
            Assert.AreEqual(7L, store.ReservationViewOwnerKey);

            var key = new ItemStackKey(
                InventoryFixtures.Bandage,
                (byte)ItemQuality.Common,
                0L);
            Assert.IsTrue(store.CanAdd(key, 3));
            Assert.IsTrue(store.TryAdd(key, 3));
            Assert.AreEqual(3, store.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(3, store.Count(key));
            Assert.AreEqual(3, store.CountTag("medical"));
            Assert.AreEqual(0, store.CountStolen(InventoryFixtures.Bandage));

            Assert.IsTrue(store.CanAdd(InventoryFixtures.Bandage, 1));
            var instance = new ItemFactory(catalog, ids).Create(
                InventoryFixtures.Bandage,
                2);
            Assert.IsTrue(store.CanAdd(instance, 2));
            Assert.IsTrue(store.TryAdd(instance, out var stored));
            Assert.IsNotNull(stored);
            Assert.IsTrue(store.TryAdd(
                InventoryFixtures.Sword,
                1,
                ItemQuality.Good,
                0L));

            Assert.IsTrue(store.TryReserve(key, 0L, 1, 7L, out var reservationId));
            Assert.Greater(reservationId, 0L);
            store.Release(reservationId);

            var taken = new List<ItemInstance>();
            Assert.IsTrue(store.TryRemove(key, 1, taken));
            Assert.IsTrue(store.TryRemove(InventoryFixtures.Bandage, 1, taken));
            Assert.IsTrue(store.TryRemoveTag("medical", 1, taken));
            var instanceId = store.Contents[0].InstanceId;
            Assert.IsTrue(store.TryRemoveInstance(instanceId, 1, taken));

            var buffer = new List<ItemInstance>();
            store.CopyInstances(buffer);
            Assert.GreaterOrEqual(buffer.Count, 1);
            var array = new ItemInstance[8];
            Assert.GreaterOrEqual(store.CopyInstances(array, 0), 1);

            var removed = new List<ItemInstance>();
            store.RemoveAll(removed);
            Assert.AreEqual(0, store.Contents.Count);
            Assert.Greater(removed.Count, 0);
            Assert.Greater(store.Version, version);
        }

        [Test]
        [Category("ExpectFailControl")]
        public void ExpectFailControl_RollbackInvariantDetectsLossyStore()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var source = InventoryFixtures.NewWeightBag(
                "source",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);
            var sink = new LossyStore(InventoryFixtures.NewWeightBag(
                "sink",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog));
            InventoryFixtures.Add(source, InventoryFixtures.Bandage, 2);

            var tx = new ItemTransaction().Add(
                source,
                sink,
                new ItemStackKey(InventoryFixtures.Bandage, 1, 0L),
                1);
            var result = ItemTransactions.TryApply(tx, out var failedLine);

            Assert.AreEqual(ItemTransactionResult.Ok, result);
            Assert.AreEqual(-1, failedLine);
            var after = source.Count(InventoryFixtures.Bandage) +
                        sink.Count(InventoryFixtures.Bandage);
            var conservationBroken = after != 2;
            Assert.IsTrue(
                conservationBroken,
                "the control did not detect the deliberately lossy store");
        }
    }
}
