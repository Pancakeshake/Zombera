using System;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class LootTests
    {
        [Test]
        public void SeedFor_IsStableAndIdSensitive()
        {
            Assert.AreEqual(
                ContainerLootGenerator.SeedFor(42, "house:a:1"),
                ContainerLootGenerator.SeedFor(42, "house:a:1"));
            Assert.AreNotEqual(
                ContainerLootGenerator.SeedFor(42, "house:a:1"),
                ContainerLootGenerator.SeedFor(42, "house:a:2"));
            Assert.AreNotEqual(0UL, ContainerLootGenerator.SeedFor(0, "house:a:1"));
        }

        [Test]
        public void Generation_SameSeedAndId_ProducesIdenticalItems_DifferentIdDiffers()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var table = ContainerFixtures.StageTable("mixed", 5);
            var tables = ContainerFixtures.TableSet(ContainerKind.Crate, table);
            var first = Generate(catalog, tables, "house:det:1", 7, OutbreakStage.Outbreak);
            var second = Generate(catalog, tables, "house:det:1", 7, OutbreakStage.Outbreak);
            var other = Generate(catalog, tables, "house:det:2", 7, OutbreakStage.Outbreak);
            var firstSignature = ContainerFixtures.Signature(first);
            Assert.AreEqual(firstSignature, ContainerFixtures.Signature(second));
            Assert.AreNotEqual(firstSignature, ContainerFixtures.Signature(other));
        }

        [Test]
        public void Generation_FreezesStageAndContents()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var tables = ContainerFixtures.TableSet(
                ContainerKind.Crate,
                ContainerFixtures.StageTable("mixed", 5));
            var container = ContainerFixtures.Record(
                "house:frozen",
                ContainerKind.Crate,
                ItemOwner.Household("h"),
                300f,
                Array.Empty<string>(),
                catalog,
                ids,
                0f,
                0f);
            Assert.IsNull(container.Generation);
            Assert.IsFalse(container.Touched);
            var factory = new ItemFactory(catalog, ids);
            var ctx = ContainerFixtures.Context("house:frozen", ContainerKind.Crate, OutbreakStage.Outbreak);
            var record = ContainerLootGenerator.Generate(
                (ItemContainer)container.Store,
                in ctx,
                tables,
                factory,
                new InventoryRandom(ContainerLootGenerator.SeedFor(42u, "house:frozen")));
            var before = ContainerFixtures.Signature((ItemContainer)container.Store);
            Assert.AreEqual(OutbreakStage.Outbreak, record.Stage);
            Assert.IsTrue(container.Touched);

            var changed = ContainerFixtures.Context("house:frozen", ContainerKind.Crate, OutbreakStage.Collapse);
            var again = ContainerLootGenerator.Generate(
                (ItemContainer)container.Store,
                in changed,
                tables,
                factory,
                new InventoryRandom(99UL));
            Assert.AreSame(record, again);
            Assert.AreEqual(OutbreakStage.Outbreak, again.Stage);
            Assert.AreEqual(before, ContainerFixtures.Signature((ItemContainer)container.Store));
        }

        [Test]
        public void LootTableSet_FallsBackKindThenRoomThenArchetype_AndMissingIsEmpty()
        {
            var tables = new LootTableSet(new[]
            {
                Table("exact", ContainerKind.Fridge, "Kitchen", "wealthy"),
                Table("kind-room", ContainerKind.Fridge, "Kitchen", string.Empty),
                Table("kind", ContainerKind.Fridge, string.Empty, string.Empty),
                Table("room", ContainerKind.None, "Kitchen", string.Empty),
                Table("arch", ContainerKind.None, string.Empty, "wealthy")
            });

            Assert.AreEqual("exact", tables.For(ContainerKind.Fridge, "Kitchen", "wealthy",
                OutbreakStage.PreOutbreak, 0).Id);
            Assert.AreEqual("kind-room", tables.For(ContainerKind.Fridge, "Kitchen", "other",
                OutbreakStage.PreOutbreak, 0).Id);
            Assert.AreEqual("kind", tables.For(ContainerKind.Fridge, "Bathroom", "other",
                OutbreakStage.PreOutbreak, 0).Id);
            Assert.AreEqual("room", tables.For(ContainerKind.Crate, "Kitchen", "other",
                OutbreakStage.PreOutbreak, 0).Id);
            Assert.AreEqual("arch", tables.For(ContainerKind.Crate, "Bathroom", "wealthy",
                OutbreakStage.PreOutbreak, 0).Id);
            var missing = tables.For(ContainerKind.Crate, "Bathroom", "other",
                OutbreakStage.PreOutbreak, 0);
            Assert.AreEqual("empty", missing.Id);
            Assert.AreEqual(0, missing.Roll(
                ContainerFixtures.Context("missing", ContainerKind.Crate, OutbreakStage.Outbreak),
                new InventoryRandom(1UL),
                new System.Collections.Generic.List<ItemInstance>(),
                new ItemFactory(ContainerFixtures.BuildCatalog(), new ItemInstanceIdAllocator())));
        }

        [Test]
        public void StageDistribution_FallsPreToCollapse()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var tables = ContainerFixtures.TableSet(
                ContainerKind.Crate,
                ContainerFixtures.StageTable("mixed", 5));
            var pre = MeanCount(catalog, tables, OutbreakStage.PreOutbreak);
            var outbreak = MeanCount(catalog, tables, OutbreakStage.Outbreak);
            var collapse = MeanCount(catalog, tables, OutbreakStage.Collapse);
            Assert.Greater(pre, outbreak);
            Assert.Greater(outbreak, collapse);
        }

        [Test]
        public void Generation_RespectsVolume_AndBulkAcceptsOnlyBulkTag()
        {
            var catalog = ContainerFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var factory = new ItemFactory(catalog, ids);
            var entry = new LootEntry(
                ContainerFixtures.Wood, string.Empty, 100, 1, 1, 1f,
                ItemQuality.Common, ItemQuality.Common);
            var table = new LootTableDef(
                "wood",
                new[] { entry },
                Array.Empty<LootRuleModifier>(),
                20,
                1,
                ContainerKind.Crate,
                string.Empty,
                string.Empty);
            var tables = ContainerFixtures.TableSet(ContainerKind.Crate, table);
            var record = ContainerFixtures.Record(
                "volume",
                ContainerKind.Crate,
                ItemOwner.None,
                5f,
                Array.Empty<string>(),
                catalog,
                ids,
                0f,
                0f);
            var container = (ItemContainer)record.Store;
            ContainerLootGenerator.Generate(
                container,
                ContainerFixtures.Context("volume", ContainerKind.Crate, OutbreakStage.PreOutbreak),
                tables,
                factory,
                new InventoryRandom(5UL));
            Assert.LessOrEqual(container.UsedVolumeL, 5.001f);
            Assert.AreEqual(2, container.Count(ContainerFixtures.Wood));

            var bulkIds = new ItemInstanceIdAllocator();
            var bulk = ContainerFixtures.Record(
                "bulk",
                ContainerKind.Bulk,
                ItemOwner.None,
                2000f,
                new[] { "bulk" },
                catalog,
                bulkIds,
                0f,
                0f);
            var bulkStore = (IItemStore)bulk.Store;
            Assert.IsTrue(bulkStore.TryAdd(ContainerFixtures.Dirt, 1));
            Assert.IsFalse(bulkStore.TryAdd(ContainerFixtures.Wood, 1));
        }

        private static ItemContainer Generate(
            ItemCatalog catalog,
            LootTableSet tables,
            string id,
            int seed,
            OutbreakStage stage)
        {
            var ids = new ItemInstanceIdAllocator();
            var record = ContainerFixtures.Record(
                id,
                ContainerKind.Crate,
                ItemOwner.None,
                300f,
                Array.Empty<string>(),
                catalog,
                ids,
                0f,
                0f);
            var container = (ItemContainer)record.Store;
            var ctx = ContainerFixtures.Context(id, ContainerKind.Crate, stage);
            ContainerLootGenerator.Generate(
                container,
                in ctx,
                tables,
                new ItemFactory(catalog, ids),
                new InventoryRandom(ContainerLootGenerator.SeedFor((uint)seed, id)));
            return container;
        }

        private static double MeanCount(
            ItemCatalog catalog,
            LootTableSet tables,
            OutbreakStage stage)
        {
            var total = 0;
            for (var seed = 1; seed <= 10; seed++)
            {
                var container = Generate(catalog, tables, "mean:" + stage + ":" + seed, seed, stage);
                var contents = container.Contents;
                for (var i = 0; i < contents.Count; i++)
                {
                    total += contents[i].Quantity;
                }
            }

            return total / 10.0;
        }

        private static LootTableDef Table(
            string id,
            ContainerKind kind,
            string room,
            string archetype)
        {
            return new LootTableDef(
                id,
                new[]
                {
                    new LootEntry(ContainerFixtures.Food, string.Empty, 1, 1, 1, 1f,
                        ItemQuality.Common, ItemQuality.Common)
                },
                Array.Empty<LootRuleModifier>(),
                1,
                1,
                kind,
                room,
                archetype);
        }
    }
}
