using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class ReservationTests
    {
        [Test]
        public void TryReserveDefId_TakesCleanStacksBeforeStolenOnes()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 3, ItemQuality.Common, 42L);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 5);

            Assert.IsTrue(bag.TryReserve(InventoryFixtures.Bandage, 5, 1L, out var reservationId));
            Assert.Greater(reservationId, 0L);

            bag.ReservationViewOwnerKey = 2L;
            Assert.AreEqual(3, bag.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(3, bag.CountStolen(InventoryFixtures.Bandage));

            var taken = new List<ItemInstance>();
            Assert.IsFalse(bag.TryRemove(InventoryFixtures.Bandage, 4, taken));

            bag.Release(reservationId);
            Assert.AreEqual(8, bag.Count(InventoryFixtures.Bandage));
        }

        [Test]
        public void TryReserveDefId_SortsCleanStacksByQualityAscending()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 2, ItemQuality.Good);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 4, ItemQuality.Common);

            Assert.IsTrue(bag.TryReserve(InventoryFixtures.Bandage, 4, 1L, out var reservationId));
            bag.ReservationViewOwnerKey = 2L;

            Assert.AreEqual(2, bag.Count(InventoryFixtures.Bandage));
            var taken = new List<ItemInstance>();
            Assert.IsTrue(bag.TryRemove(InventoryFixtures.Bandage, 2, taken));
            Assert.AreEqual(1, taken.Count);
            Assert.AreEqual(ItemQuality.Good, taken[0].Quality);

            bag.Release(reservationId);
            Assert.AreEqual(4, bag.Count(InventoryFixtures.Bandage));
        }

        [Test]
        public void TryReserveDefId_SpansStacksAndReleaseFreesEveryPart()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 2);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 1, ItemQuality.Common, 77L);

            Assert.IsTrue(bag.TryReserve(InventoryFixtures.Bandage, 3, 1L, out var reservationId));
            bag.ReservationViewOwnerKey = 2L;
            Assert.AreEqual(0, bag.Count(InventoryFixtures.Bandage));
            Assert.IsFalse(bag.TryRemove(InventoryFixtures.Bandage, 1, new List<ItemInstance>()));

            bag.Release(reservationId);
            Assert.AreEqual(3, bag.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(1, bag.CountStolen(InventoryFixtures.Bandage));
        }

        [Test]
        public void TryReserveDefId_AllOrNothingLeavesStoreUnreserved()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 2);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 1, ItemQuality.Common, 77L);
            var version = bag.Version;

            Assert.IsFalse(bag.TryReserve(InventoryFixtures.Bandage, 4, 1L, out var reservationId));
            Assert.AreEqual(0L, reservationId);
            Assert.AreEqual(version, bag.Version);

            bag.ReservationViewOwnerKey = 2L;
            Assert.AreEqual(3, bag.Count(InventoryFixtures.Bandage));
        }

        [Test]
        public void TryReserveDefId_RejectsInvalidQuantityOrDefId()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 1);

            Assert.IsFalse(bag.TryReserve(InventoryFixtures.Bandage, 0, 1L, out _));
            Assert.IsFalse(bag.TryReserve(string.Empty, 1, 1L, out _));
            Assert.IsFalse(bag.TryReserve(InventoryFixtures.Sword, 1, 1L, out _));
        }

        [Test]
        public void IItemStore_DefIdReserveDefaultsToFalseAndContainerStillOverrides()
        {
            IItemStore dataOnly = new DataOnlyStore();
            Assert.IsFalse(dataOnly.TryReserve(InventoryFixtures.Bandage, 1, 1L, out var defaultedId));
            Assert.AreEqual(0L, defaultedId);

            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(catalog, ids);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 2);
            IItemStore store = bag;

            Assert.IsTrue(store.TryReserve(InventoryFixtures.Bandage, 2, 1L, out var reservationId));
            Assert.Greater(reservationId, 0L);

            store.ReservationViewOwnerKey = 2L;
            Assert.AreEqual(0, store.Count(InventoryFixtures.Bandage));

            store.Release(reservationId);
            Assert.AreEqual(2, store.Count(InventoryFixtures.Bandage));
        }

        private sealed class DataOnlyStore : IItemStore
        {
            public string StoreId => "data-only";
            public ItemOwner Owner => ItemOwner.Player;
            public int Version => 0;
            public long ReservationViewOwnerKey { get; set; }

            public int Count(string defId) => 0;
            public int Count(in ItemStackKey key) => 0;
            public int CountTag(string tag) => 0;
            public int CountStolen(string defId) => 0;

            public bool CanAdd(in ItemStackKey key, int qty) => false;
            public bool TryAdd(in ItemStackKey key, int qty) => false;
            public bool CanAdd(string defId, int quantity) => false;
            public bool CanAdd(ItemInstance instance, int quantity) => false;

            public bool TryAdd(ItemInstance instance, out ItemInstance stored)
            {
                stored = null;
                return false;
            }

            public bool TryAdd(
                string defId,
                int quantity,
                ItemQuality quality = ItemQuality.Common,
                long stolenFromOwnerKey = 0L) => false;

            public bool TryRemove(in ItemStackKey key, int qty, List<ItemInstance> takenOrNull) => false;
            public bool TryRemove(string defId, int quantity, List<ItemInstance> taken) => false;
            public bool TryRemoveTag(string tag, int quantity, List<ItemInstance> taken) => false;
            public bool TryRemoveInstance(long instanceId, int quantity, List<ItemInstance> taken) => false;

            public bool TryReserve(
                in ItemStackKey key,
                long instanceId,
                int qty,
                long ownerKey,
                out long reservationId)
            {
                reservationId = 0L;
                return false;
            }

            public void Release(long reservationId)
            {
            }

            public int RemoveAll(List<ItemInstance> taken) => 0;
            public IReadOnlyList<ItemInstance> Contents => new ItemInstance[0];
            public void CopyInstances(List<ItemInstance> buffer) { }
            public int CopyInstances(ItemInstance[] buffer, int offset) => 0;
        }

        private static ItemContainer Bag(ItemCatalog catalog, ItemInstanceIdAllocator ids)
        {
            return InventoryFixtures.NewWeightBag(
                "bag",
                ItemOwner.Player,
                () => 1000f,
                ids,
                catalog);
        }
    }
}
