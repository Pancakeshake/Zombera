using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class StoreSetTests
    {
        [Test]
        public void TryTakeAll_UnsatisfiableTagLine_TakesNothing()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var a = Bag("a", ids, catalog);
            var b = Bag("b", ids, catalog);
            InventoryFixtures.Add(a, InventoryFixtures.Wood, 2);
            InventoryFixtures.Add(b, InventoryFixtures.Food, 1);
            var set = new ItemStoreSet(new IItemStore[] { a, b });

            var taken = new List<ItemInstance>();
            var requests = new[]
            {
                new ItemRequest(InventoryFixtures.Wood, 1),
                ItemRequest.ByTag("food", 5)
            };

            Assert.IsFalse(set.TryTakeAll(requests, taken));
            Assert.AreEqual(0, taken.Count);
            Assert.AreEqual(2, a.Count(InventoryFixtures.Wood));
            Assert.AreEqual(1, b.Count(InventoryFixtures.Food));
            Assert.IsFalse(set.CanTake(ItemRequest.ByTag("food", 5)));
            Assert.IsTrue(set.CanTake(ItemRequest.ByTag("food", 1)));
        }

        [Test]
        public void TryTakeAll_Success_ReportsEveryInstance_AndTryTakeSpansStores()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var a = Bag("a", ids, catalog);
            var b = Bag("b", ids, catalog);
            var c = Bag("c", ids, catalog);
            InventoryFixtures.Add(a, InventoryFixtures.Wood, 2);
            InventoryFixtures.Add(b, InventoryFixtures.Food, 1);
            InventoryFixtures.Add(c, InventoryFixtures.Ammo, 2);
            var set = new ItemStoreSet(new IItemStore[] { a, b, c });

            var taken = new List<ItemInstance>();
            var requests = new[]
            {
                new ItemRequest(InventoryFixtures.Wood, 2),
                ItemRequest.ByTag("food", 1),
                ItemRequest.ByTag("ammo", 2)
            };

            Assert.IsTrue(set.TryTakeAll(requests, taken));
            Assert.AreEqual(3, taken.Count);
            Assert.AreEqual(5, TotalQuantity(taken));
            Assert.AreEqual(0, a.Count(InventoryFixtures.Wood));
            Assert.AreEqual(0, b.Count(InventoryFixtures.Food));
            Assert.AreEqual(0, c.Count(InventoryFixtures.Ammo));

            var d = Bag("d", ids, catalog);
            var e = Bag("e", ids, catalog);
            InventoryFixtures.Add(d, InventoryFixtures.Wood, 2);
            InventoryFixtures.Add(e, InventoryFixtures.Wood, 1);
            var span = new ItemStoreSet(new IItemStore[] { d, e });
            var spanTaken = new List<ItemInstance>();
            Assert.IsTrue(span.TryTake(InventoryFixtures.Wood, 3, spanTaken));
            Assert.AreEqual(3, TotalQuantity(spanTaken));
            Assert.AreEqual(0, d.Count(InventoryFixtures.Wood));
            Assert.AreEqual(0, e.Count(InventoryFixtures.Wood));
        }

        [Test]
        public void TryAdd_GoesToFirstAcceptingStore()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var a = Bag("a", ids, catalog);
            var b = Bag("b", ids, catalog);
            var set = new ItemStoreSet(new IItemStore[] { a, b });

            Assert.IsTrue(set.TryAdd(InventoryFixtures.Wood, 2));
            Assert.AreEqual(2, a.Count(InventoryFixtures.Wood));
            Assert.AreEqual(0, b.Count(InventoryFixtures.Wood));
            Assert.IsTrue(set.CanTake(InventoryFixtures.Wood, 2));
            Assert.IsFalse(set.CanTake(InventoryFixtures.Wood, 3));
        }

        [Test]
        public void Reservations_RoundTripAndHideFromOtherOwners()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag("bag", ids, catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 10);
            var key = new ItemStackKey(InventoryFixtures.Bandage, 1, 0L);

            bag.ReservationViewOwnerKey = 1L;
            Assert.IsTrue(bag.TryReserve(key, 0L, 4, 1L, out var reservationId));
            Assert.Greater(reservationId, 0L);
            Assert.AreEqual(10, bag.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(10, bag.Count(key));

            bag.ReservationViewOwnerKey = 2L;
            Assert.AreEqual(6, bag.Count(InventoryFixtures.Bandage));
            Assert.AreEqual(6, bag.Count(key));
            Assert.AreEqual(6, bag.CountTag("medical"));
            var set = new ItemStoreSet(new IItemStore[] { bag });
            Assert.IsTrue(set.CanTake(new ItemRequest(InventoryFixtures.Bandage, 6)));
            Assert.IsFalse(set.CanTake(new ItemRequest(InventoryFixtures.Bandage, 7)));

            bag.ReservationViewOwnerKey = 1L;
            var taken = new List<ItemInstance>();
            Assert.IsTrue(bag.TryRemove(key, 7, taken));
            Assert.AreEqual(7, TotalQuantity(taken));
            Assert.AreEqual(3, bag.Count(InventoryFixtures.Bandage));
            bag.ReservationViewOwnerKey = 2L;
            Assert.AreEqual(3, bag.Count(InventoryFixtures.Bandage));

            var second = Bag("second", ids, catalog);
            InventoryFixtures.Add(second, InventoryFixtures.Bandage, 10);
            second.ReservationViewOwnerKey = 1L;
            Assert.IsTrue(second.TryReserve(key, 0L, 4, 1L, out var firstId));
            Assert.IsTrue(second.TryReserve(key, 0L, 2, 1L, out var secondId));
            Assert.AreNotEqual(firstId, secondId);
            second.ReservationViewOwnerKey = 2L;
            Assert.AreEqual(4, second.Count(InventoryFixtures.Bandage));
            second.Release(firstId);
            Assert.AreEqual(8, second.Count(InventoryFixtures.Bandage));
            second.Release(secondId);
            Assert.AreEqual(10, second.Count(InventoryFixtures.Bandage));
        }

        [Test]
        public void TwoHaulers_OneStack_HaulerSkipsReservedStoreAndTakesNext()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var a = Bag("a", ids, catalog);
            var b = Bag("b", ids, catalog);
            InventoryFixtures.Add(a, InventoryFixtures.Bandage, 5);
            InventoryFixtures.Add(b, InventoryFixtures.Bandage, 5);
            var key = new ItemStackKey(InventoryFixtures.Bandage, 1, 0L);

            a.ReservationViewOwnerKey = 10L;
            Assert.IsTrue(a.TryReserve(key, 0L, 5, 10L, out _));

            a.ReservationViewOwnerKey = 20L;
            b.ReservationViewOwnerKey = 20L;
            var set = new ItemStoreSet(new IItemStore[] { a, b });
            Assert.AreEqual(5, set.Count(InventoryFixtures.Bandage));

            var taken = new List<ItemInstance>();
            Assert.IsTrue(set.TryTakeAll(
                new[] { new ItemRequest(InventoryFixtures.Bandage, 5) },
                taken));
            Assert.AreEqual(5, TotalQuantity(taken));
            Assert.AreEqual(0, b.Count(InventoryFixtures.Bandage));

            a.ReservationViewOwnerKey = 10L;
            Assert.AreEqual(5, a.Count(InventoryFixtures.Bandage));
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

        private static int TotalQuantity(List<ItemInstance> items)
        {
            var total = 0;
            for (var i = 0; i < items.Count; i++)
            {
                total += items[i].Quantity;
            }

            return total;
        }
    }
}
