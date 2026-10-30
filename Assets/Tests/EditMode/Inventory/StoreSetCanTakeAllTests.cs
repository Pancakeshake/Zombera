using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class StoreSetCanTakeAllTests
    {
        [Test]
        public void CanTakeAll_IsOverlapAware_ForDefAndTagOnOneStack()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var store = Bag("overlap", ids, catalog);
            ContainerFixtures.Add(store, ContainerFixtures.Scrap, 2);
            var set = new ItemStoreSet(new IItemStore[] { store });
            var requests = new[]
            {
                new ItemRequest(ContainerFixtures.Scrap, 1),
                ItemRequest.ByTag("scrap", 2)
            };

            Assert.IsFalse(set.CanTakeAll(requests));
            var taken = new List<ItemInstance>();
            Assert.IsFalse(set.TryTakeAll(requests, taken));
            Assert.AreEqual(2, store.Count(ContainerFixtures.Scrap));

            ContainerFixtures.Add(store, ContainerFixtures.Scrap, 1);
            Assert.IsTrue(set.CanTakeAll(requests));
            Assert.IsTrue(set.TryTakeAll(requests, taken));
            Assert.AreEqual(3, TotalQuantity(taken));
            Assert.AreEqual(0, store.Count(ContainerFixtures.Scrap));
        }

        [Test]
        public void CanTakeAll_LeavesVersionsCountsAndReservationsUnchanged()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var first = Bag("first", ids, catalog);
            var second = Bag("second", ids, catalog);
            ContainerFixtures.Add(first, ContainerFixtures.Scrap, 5);
            ContainerFixtures.Add(second, ContainerFixtures.Scrap, 4);
            var key = new ItemStackKey(
                ContainerFixtures.Scrap,
                (byte)ItemQuality.Common,
                0L);
            Assert.IsTrue(first.TryReserve(key, 0L, 2, 7L, out _));
            first.ReservationViewOwnerKey = 99L;
            second.ReservationViewOwnerKey = 99L;
            var set = new ItemStoreSet(new IItemStore[] { first, second });
            var firstVersion = first.Version;
            var secondVersion = second.Version;

            var requests = new[] { new ItemRequest(ContainerFixtures.Scrap, 7) };
            Assert.IsTrue(set.CanTakeAll(requests));
            Assert.AreEqual(firstVersion, first.Version);
            Assert.AreEqual(secondVersion, second.Version);
            Assert.AreEqual(3, first.Count(ContainerFixtures.Scrap));
            Assert.AreEqual(4, second.Count(ContainerFixtures.Scrap));
            Assert.AreEqual(99L, first.ReservationViewOwnerKey);

            first.ReservationViewOwnerKey = 7L;
            Assert.AreEqual(5, first.Count(ContainerFixtures.Scrap));
        }

        [Test]
        public void CanTakeAll_MatchesTryTakeAll_OnTwoHundredRandomSets()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var rng = new InventoryRandom(0xC0FFEEUL);
            for (var iteration = 0; iteration < 200; iteration++)
            {
                var specs = BuildSpecs(rng);
                var requests = BuildRequests(rng);
                var setA = Materialize(catalog, specs);
                var setB = Materialize(catalog, specs);
                var canTake = setA.CanTakeAll(requests);
                var taken = new List<ItemInstance>();
                var didTake = setB.TryTakeAll(requests, taken);
                Assert.AreEqual(canTake, didTake,
                    "iteration " + iteration + " requests=" + Describe(requests));
            }
        }

        private static List<StoreSpec> BuildSpecs(InventoryRandom rng)
        {
            var specs = new List<StoreSpec>();
            var storeCount = Next(rng, 1, 4);
            for (var s = 0; s < storeCount; s++)
            {
                var spec = new StoreSpec();
                var lineCount = Next(rng, 1, 3);
                for (var line = 0; line < lineCount; line++)
                {
                    spec.Items.Add(new ItemSpec
                    {
                        DefId = RandomDef(rng),
                        Quantity = Next(rng, 1, 6)
                    });
                }

                if (rng.NextFloat01() < 0.5f)
                {
                    spec.ReserveDefId = spec.Items[0].DefId;
                    spec.ReserveQuantity = Next(rng, 1, 3);
                    spec.ReservationOwner = 7L;
                    spec.ViewOwner = 99L;
                }

                specs.Add(spec);
            }

            return specs;
        }

        private static ItemStoreSet Materialize(ItemCatalog catalog, List<StoreSpec> specs)
        {
            var ids = new ItemInstanceIdAllocator();
            var stores = new List<IItemStore>();
            for (var s = 0; s < specs.Count; s++)
            {
                var spec = specs[s];
                var store = Bag("random-" + s, ids, catalog);
                for (var i = 0; i < spec.Items.Count; i++)
                {
                    ContainerFixtures.Add(
                        store,
                        spec.Items[i].DefId,
                        spec.Items[i].Quantity);
                }

                if (spec.ReservationOwner != 0L)
                {
                    var key = new ItemStackKey(
                        spec.ReserveDefId,
                        (byte)ItemQuality.Common,
                        0L);
                    var quantity = spec.ReserveQuantity;
                    if (store.Count(key) < quantity)
                    {
                        quantity = store.Count(key);
                    }

                    if (quantity > 0)
                    {
                        store.TryReserve(key, 0L, quantity, spec.ReservationOwner, out _);
                    }
                }

                store.ReservationViewOwnerKey = spec.ViewOwner;
                stores.Add(store);
            }

            return new ItemStoreSet(stores);
        }

        private static ItemRequest[] BuildRequests(InventoryRandom rng)
        {
            var count = Next(rng, 1, 5);
            var requests = new ItemRequest[count];
            for (var i = 0; i < count; i++)
            {
                var quantity = Next(rng, 0, 5);
                if (rng.NextFloat01() < 0.55f)
                {
                    requests[i] = new ItemRequest(RandomDef(rng), quantity);
                }
                else
                {
                    requests[i] = ItemRequest.ByTag(RandomTag(rng), quantity);
                }
            }

            return requests;
        }

        private static string RandomDef(InventoryRandom rng)
        {
            switch (Next(rng, 0, 5))
            {
                case 0:
                    return ContainerFixtures.Scrap;
                case 1:
                    return ContainerFixtures.Wood;
                case 2:
                    return ContainerFixtures.Food;
                case 3:
                    return ContainerFixtures.Medical;
                default:
                    return ContainerFixtures.Ammo;
            }
        }

        private static string RandomTag(InventoryRandom rng)
        {
            switch (Next(rng, 0, 3))
            {
                case 0:
                    return "scrap";
                case 1:
                    return "food";
                default:
                    return "medical";
            }
        }

        private static int Next(InventoryRandom rng, int minInclusive, int maxExclusive)
        {
            var span = maxExclusive - minInclusive;
            var value = minInclusive + (int)(rng.NextFloat01() * span);
            return value >= maxExclusive ? maxExclusive - 1 : value;
        }

        private static ItemContainer Bag(
            string id,
            ItemInstanceIdAllocator ids,
            ItemCatalog catalog)
        {
            return new ItemContainer(
                id,
                ItemOwner.Player,
                new VolumeCapacity(2000f, Array.Empty<string>()),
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

        private static string Describe(ItemRequest[] requests)
        {
            var parts = new string[requests.Length];
            for (var i = 0; i < requests.Length; i++)
            {
                parts[i] = requests[i].IsTag
                    ? "#" + requests[i].Tag + "x" + requests[i].Quantity
                    : requests[i].DefId + "x" + requests[i].Quantity;
            }

            return string.Join(",", parts);
        }

        private sealed class StoreSpec
        {
            public StoreSpec()
            {
                Items = new List<ItemSpec>();
            }

            public List<ItemSpec> Items { get; }
            public string ReserveDefId { get; set; }
            public int ReserveQuantity { get; set; }
            public long ReservationOwner { get; set; }
            public long ViewOwner { get; set; }
        }

        private sealed class ItemSpec
        {
            public string DefId { get; set; }
            public int Quantity { get; set; }
        }
    }
}
