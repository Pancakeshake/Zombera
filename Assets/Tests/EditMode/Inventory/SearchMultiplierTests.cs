using System;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class SearchMultiplierTests
    {
        [Test]
        public void BeginDurationMultiplier_ScalesDurationAndClamps()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var container = Container(catalog, ids, "search:multiplier");
            var registry = new ContainerRegistry();
            registry.Register(container);
            var search = NewSearch(catalog, ids, registry, null);

            Assert.IsTrue(search.Begin(1, container.ContainerId, 1f));
            var normal = search.DurationSeconds(1);
            search.Cancel();

            Assert.IsTrue(search.Begin(1, container.ContainerId, 2f));
            Assert.AreEqual(normal * 2f, search.DurationSeconds(1), 0.001f);
            search.Cancel();

            Assert.IsTrue(search.Begin(1, container.ContainerId, 0.01f));
            Assert.AreEqual(normal * 0.1f, search.DurationSeconds(1), 0.001f);
            search.Cancel();

            Assert.IsTrue(search.Begin(1, container.ContainerId, 50f));
            Assert.AreEqual(normal * 10f, search.DurationSeconds(1), 0.001f);
            search.Cancel();

            Assert.IsTrue(search.Begin(1, container.ContainerId, -3f));
            Assert.AreEqual(normal, search.DurationSeconds(1), 0.001f);
            search.Cancel();

            Assert.IsTrue(search.Begin(1, container.ContainerId, float.NaN));
            Assert.AreEqual(normal, search.DurationSeconds(1), 0.001f);
            search.Cancel();
        }

        [Test]
        public void BeginDurationMultiplier_ScalesNoiseEmissionCount()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var container = Container(catalog, ids, "search:noise");
            var registry = new ContainerRegistry();
            registry.Register(container);
            var slowSink = new TestNoiseSink();
            var slow = NewSearch(catalog, ids, registry, slowSink);
            var fastSink = new TestNoiseSink();
            var fast = NewSearch(catalog, ids, registry, fastSink);

            Assert.IsTrue(slow.Begin(1, container.ContainerId, 2f));
            Tick(slow, 0.1f);
            Assert.IsTrue(fast.Begin(1, container.ContainerId, 0.5f));
            Tick(fast, 0.1f);

            Assert.Greater(slowSink.Count, fastSink.Count);
        }

        [Test]
        public void BeginDurationMultiplier_DoesNotChangeTheLootRoll()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var tables = ContainerFixtures.TableSet(
                ContainerKind.Crate,
                ContainerFixtures.FoodTable("crate_food", 6));

            var normalContainer = Container(catalog, ids, "search:loot");
            var normalRegistry = new ContainerRegistry();
            normalRegistry.Register(normalContainer);
            var normal = NewSearch(catalog, ids, normalRegistry, null, tables);
            Assert.IsTrue(normal.Begin(1, normalContainer.ContainerId, 1f));

            var fastContainer = Container(catalog, ids, "search:loot");
            var fastRegistry = new ContainerRegistry();
            fastRegistry.Register(fastContainer);
            var fast = NewSearch(catalog, ids, fastRegistry, null, tables);
            Assert.IsTrue(fast.Begin(1, fastContainer.ContainerId, 5f));

            Assert.AreEqual(
                ContainerFixtures.Signature((ItemContainer)normalContainer.Store),
                ContainerFixtures.Signature((ItemContainer)fastContainer.Store));
        }

        private static ContainerSearch NewSearch(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            IContainerRegistry registry,
            ISearchNoiseSink sink)
        {
            return NewSearch(
                catalog,
                ids,
                registry,
                sink,
                new LootTableSet(Array.Empty<LootTableDef>()));
        }

        private static ContainerSearch NewSearch(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            IContainerRegistry registry,
            ISearchNoiseSink sink,
            LootTableSet tables)
        {
            return new ContainerSearch(
                registry,
                ContainerFixtures.Kinds(),
                tables,
                new ItemFactory(catalog, ids),
                null,
                null,
                sink);
        }

        private static ContainerRecord Container(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            string id)
        {
            return ContainerFixtures.Record(
                id,
                ContainerKind.Crate,
                ItemOwner.None,
                300f,
                Array.Empty<string>(),
                catalog,
                ids,
                0f,
                0f);
        }

        private static float Tick(ContainerSearch search, float dt)
        {
            var elapsed = 0f;
            var guard = 0;
            while (search.Tick(dt, out _) && guard++ < 100000)
            {
                elapsed += dt;
            }

            return elapsed;
        }
    }
}
