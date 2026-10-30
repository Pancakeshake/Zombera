using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class CapacityTests
    {
        [Test]
        public void WeightCapacity_RefusesAtLimit_AcceptsEqualWeightSwap()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = InventoryFixtures.NewWeightBag(
                "bag",
                ItemOwner.Player,
                () => 10f,
                ids,
                catalog);

            Assert.IsTrue(bag.TryAdd(InventoryFixtures.HeavyPlate, 1));
            Assert.IsTrue(bag.TryAdd(InventoryFixtures.HeavyPlate, 1));
            Assert.AreEqual(10f, bag.UsedWeightKg, 0.001f);
            Assert.AreEqual(1f, bag.CapacityRatio, 0.001f);
            Assert.IsFalse(bag.CanAdd(InventoryFixtures.HeavyPlate, 1));
            Assert.IsFalse(bag.TryAdd(InventoryFixtures.HeavyPlate, 1));
            Assert.AreEqual(2, bag.Contents.Count);

            var first = bag.Contents[0];
            Assert.IsTrue(bag.TryRemoveInstance(
                first.InstanceId,
                1,
                new List<ItemInstance>()));
            Assert.AreEqual(5f, bag.UsedWeightKg, 0.001f);
            Assert.AreEqual(0.5f, bag.CapacityRatio, 0.001f);
            Assert.IsTrue(bag.CanAdd(InventoryFixtures.HeavyPlate, 1));
            Assert.IsTrue(bag.TryAdd(InventoryFixtures.HeavyPlate, 1));
            Assert.AreEqual(2, bag.Contents.Count);
            Assert.AreEqual(10f, bag.UsedWeightKg, 0.001f);
        }

        [Test]
        public void VolumeCapacity_RefusesOverVolume_AcceptsDenserItem_RespectsFilterTags()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = InventoryFixtures.NewVolumeBag(
                "volume-bag",
                ItemOwner.Player,
                10f,
                null,
                ids,
                catalog);

            InventoryFixtures.Add(bag, InventoryFixtures.Dense, 5);
            Assert.AreEqual(5f, bag.UsedVolumeL, 0.001f);
            Assert.IsFalse(bag.CanAdd(InventoryFixtures.Bulky, 1));
            Assert.IsFalse(bag.TryAdd(InventoryFixtures.Bulky, 1));
            Assert.IsTrue(bag.TryAdd(InventoryFixtures.Dense, 1));
            Assert.AreEqual(6f, bag.UsedVolumeL, 0.001f);

            var filterBag = InventoryFixtures.NewVolumeBag(
                "filter-bag",
                ItemOwner.Player,
                100f,
                new[] { "bulk" },
                new ItemInstanceIdAllocator(),
                catalog);
            Assert.IsTrue(filterBag.TryAdd(InventoryFixtures.Dirt, 1));
            Assert.IsFalse(filterBag.CanAdd(InventoryFixtures.Wood, 1));
            var accepted = filterBag.Capacity.CanAccept(
                catalog.Get(InventoryFixtures.Wood),
                1,
                0,
                out var reason);
            Assert.IsFalse(accepted);
            Assert.IsFalse(string.IsNullOrEmpty(reason));
        }
        [Test]
        public void CompositeCapacity_EnforcesBothWeightAndVolume()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = InventoryFixtures.NewCompositeBag(
                "composite",
                ItemOwner.Player,
                () => 100f,
                5f,
                ids,
                catalog);

            InventoryFixtures.Add(bag, InventoryFixtures.Wood, 2);
            Assert.AreEqual(4f, bag.UsedVolumeL, 0.001f);
            Assert.IsFalse(bag.CanAdd(InventoryFixtures.Wood, 1));
            Assert.IsTrue(bag.CanAdd(InventoryFixtures.Dense, 1));
            Assert.IsTrue(bag.TryAdd(InventoryFixtures.Dense, 1));
            Assert.AreEqual(5f, bag.UsedVolumeL, 0.001f);
            Assert.AreEqual(3f, bag.UsedWeightKg, 0.001f);
            Assert.AreEqual(1f, bag.CapacityRatio, 0.001f);
            Assert.IsFalse(bag.CanAdd(InventoryFixtures.Dense, 1));
        }

        [Test]
        public void StackableAdd_SplitsAcrossMaxStack()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = InventoryFixtures.NewWeightBag(
                "split-bag",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);

            InventoryFixtures.Add(bag, InventoryFixtures.Ammo, 130);

            Assert.AreEqual(130, bag.Count(InventoryFixtures.Ammo));
            Assert.AreEqual(3, bag.Contents.Count);
            Assert.AreEqual(60, bag.Contents[0].Quantity);
            Assert.AreEqual(60, bag.Contents[1].Quantity);
            Assert.AreEqual(10, bag.Contents[2].Quantity);

            var taken = new List<ItemInstance>();
            Assert.IsTrue(bag.TryRemove(InventoryFixtures.Ammo, 125, taken));
            Assert.AreEqual(125, SumQuantity(taken));
            Assert.AreEqual(5, bag.Count(InventoryFixtures.Ammo));
        }

        private static int SumQuantity(List<ItemInstance> items)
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
