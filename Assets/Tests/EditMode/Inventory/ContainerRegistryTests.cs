using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class ContainerRegistryTests
    {
        [Test]
        public void ContainerQuery_SortsNearbyByDistance()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var registry = new ContainerRegistry();
            registry.Register(Record(catalog, ids, "far", 9f));
            registry.Register(Record(catalog, ids, "near", 2f));
            registry.Register(Record(catalog, ids, "middle", 5f));
            var results = new List<ContainerCandidate>();
            var count = ContainerQuery.StoresNear(
                registry,
                new WorldPoint(0f, 0f, 0f),
                10f,
                null,
                results);
            Assert.AreEqual(3, count);
            Assert.AreEqual("near", results[0].ContainerId);
            Assert.AreEqual("middle", results[1].ContainerId);
            Assert.AreEqual("far", results[2].ContainerId);
        }

        [Test]
        public void BaseStorageNetwork_ReturnsBagFirst_ThenBaseByDistance_AndRespectsRadius()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var registry = new ContainerRegistry();
            registry.RegisterBase(7, new WorldPoint(0f, 0f, 0f));
            registry.Register(Record(catalog, ids, "base-far", 10f, 7));
            registry.Register(Record(catalog, ids, "base-near", 5f, 7));
            registry.Register(Record(catalog, ids, "base-out", 30f, 7));
            var network = new BaseStorageNetwork(registry);
            var bag = ContainerFixtures.Bag(catalog, ids);
            var buffer = new List<IItemStore>();
            var set = network.SetFor(7, bag, 15f, buffer);
            Assert.AreEqual(3, set.Stores.Count);
            Assert.AreSame(bag, set.Stores[0]);
            Assert.AreEqual("base-near", set.Stores[1].StoreId);
            Assert.AreEqual("base-far", set.Stores[2].StoreId);

            var candidates = new List<ContainerCandidate>();
            Assert.AreEqual(2, network.StoresNear(7, 15f, candidates));
            Assert.AreEqual("base-near", candidates[0].ContainerId);
            Assert.AreEqual("base-far", candidates[1].ContainerId);
        }

        [Test]
        public void RegistryDestroy_UntouchedDropsNothing_TouchedDropsContents()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var registry = new ContainerRegistry();
            var untouched = Record(catalog, ids, "untouched", 1f);
            registry.Register(untouched);
            var drops = new List<ItemInstance>();
            Assert.IsTrue(registry.Destroy("untouched", true, drops));
            Assert.AreEqual(0, drops.Count);
            Assert.IsFalse(untouched.Touched);

            var touched = Record(catalog, ids, "touched", 2f);
            ContainerFixtures.Add((ItemContainer)touched.Store, ContainerFixtures.Wood, 2);
            registry.Register(touched);
            Assert.IsTrue(registry.Destroy("touched", true, drops));
            Assert.AreEqual(1, drops.Count);
            Assert.AreEqual(2, drops[0].Quantity);
            Assert.IsFalse(registry.TryGet("touched", out _));
        }

        [Test]
        public void Registry_DuplicateIdThrows_AndUnregisterRemovesSpatialEntry()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var registry = new ContainerRegistry();
            var record = Record(catalog, ids, "one", 1f);
            registry.Register(record);
            Assert.Throws<System.InvalidOperationException>(() => registry.Register(record));
            registry.Unregister("one");
            var results = new List<ContainerCandidate>();
            Assert.AreEqual(0, ContainerQuery.StoresNear(
                registry,
                new WorldPoint(0f, 0f, 0f),
                10f,
                null,
                results));
        }

        private static ContainerRecord Record(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            string id,
            float x,
            int baseId = 0)
        {
            return ContainerFixtures.Record(
                id,
                ContainerKind.Crate,
                ItemOwner.None,
                300f,
                System.Array.Empty<string>(),
                catalog,
                ids,
                x,
                0f,
                baseId);
        }
    }
}
