using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class SaveRoundTripTests
    {
        [Test]
        public void SaveV2_RoundTrip_PreservesEveryInstanceField()
        {
            var original = SaveFixtures.DocumentWithEveryField();
            var rig = SaveFixtures.NewRig();
            var context = rig.Context();

            var restored = InventorySaveRestore.Apply(original, context);
            Assert.AreEqual(7, restored);
            Assert.AreEqual(0, context.SkippedItems);
            Assert.AreEqual(3, rig.Bag.Contents.Count);
            Assert.AreEqual(2, rig.Equipment.Count);
            Assert.AreEqual(EquipSlot.Primary, rig.Equipment.ActiveSlot);

            var captured = Capture(rig);
            Assert.AreEqual(original.version, captured.version);
            Assert.AreEqual(original.nextInstanceId, captured.nextInstanceId);
            AssertUnit(original.units[0], captured.units[0]);
            AssertContainer(original.containers[0], captured.containers[0]);
        }

        [Test]
        public void SaveV2_UntouchedIsAbsent_TouchedEmptyKeepsItsRecord()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var untouched = Container(catalog, ids, "house:untouched:1");
            Assert.IsNull(InventorySaveRestore.CaptureContainer(untouched));

            var generated = Container(catalog, ids, "house:touched:1");
            var generation = Generate(ContainerOf(generated), "house:touched:1", OutbreakStage.Outbreak);
            var document = InventorySaveRestore.Capture(
                ids,
                new[] { untouched, generated },
                null);
            Assert.AreEqual(1, document.containers.Length);
            var touchedEmpty = InventorySaveRestore.CaptureContainer(generated);
            Assert.IsNotNull(touchedEmpty);
            Assert.IsTrue(touchedEmpty.hasGeneration);
            Assert.AreEqual(0, touchedEmpty.items.Length);

            var registry = new ContainerRegistry();
            var context = new InventoryRestoreContext(catalog, ids, registry);
            InventorySaveRestore.Apply(new InventorySaveDataV2
            {
                containers = new[] { touchedEmpty }
            }, context);
            Assert.IsTrue(registry.TryGet("house:touched:1", out var restored));
            Assert.IsTrue(restored.Touched);
            Assert.AreEqual(generation.Seed, restored.Generation.Seed);
            Assert.AreEqual(generation.Stage, restored.Generation.Stage);
            Assert.AreEqual(generation.WealthTier, restored.Generation.WealthTier);
            Assert.AreEqual(generation.TableId, restored.Generation.TableId);
            Assert.AreEqual(generation.TableVersion, restored.Generation.TableVersion);

            var emptied = Container(catalog, ids, "house:emptied:1");
            Assert.IsTrue(ContainerOf(emptied).TryAdd("bandage", 1));
            ContainerOf(emptied).RemoveAll(null);
            var touchedNoRecord = InventorySaveRestore.CaptureContainer(emptied);
            Assert.IsNotNull(touchedNoRecord);
            Assert.IsFalse(touchedNoRecord.hasGeneration);
            Assert.AreEqual(0, touchedNoRecord.items.Length);

            var secondRegistry = new ContainerRegistry();
            var secondContext = new InventoryRestoreContext(catalog, ids, secondRegistry);
            InventorySaveRestore.Apply(new InventorySaveDataV2
            {
                containers = new[] { touchedNoRecord }
            }, secondContext);
            Assert.IsTrue(secondRegistry.TryGet("house:emptied:1", out var emptiedRecord));
            Assert.IsTrue(emptiedRecord.Touched);
            Assert.IsNotNull(InventorySaveRestore.CaptureContainer(emptiedRecord));
        }

        [Test]
        public void SaveV2_AllocatorNeverReissuesAcrossTwoSaveLoadCycles()
        {
            var original = SaveFixtures.DocumentWithEveryField();
            var first = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(original, first.Context());
            var firstAllocated = first.Ids.Allocate();
            Assert.GreaterOrEqual(firstAllocated, original.nextInstanceId);

            var savedOnce = Capture(first);
            var second = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(savedOnce, second.Context());
            var secondAllocated = second.Ids.Allocate();
            Assert.Greater(secondAllocated, firstAllocated);
            Assert.GreaterOrEqual(secondAllocated, savedOnce.nextInstanceId);

            var savedTwice = Capture(second);
            Assert.Greater(savedTwice.nextInstanceId, savedOnce.nextInstanceId);
            AssertEveryIdIsBelow(savedTwice, savedTwice.nextInstanceId);
        }

        [Test]
        public void SaveV2_CorpseAndDropContainersRoundTrip()
        {
            var corpse = SaveFixtures.Container(
                ContainerIds.Corpse(3),
                ContainerKind.Corpse,
                ItemOwner.None,
                new[] { SaveFixtures.Item(20, InventoryFixtures.Bandage, 1, ItemQuality.Common, 1f, 1f, 0, 0L, 0) });
            var drop = SaveFixtures.Container(
                ContainerIds.Drop(7),
                ContainerKind.Crate,
                ItemOwner.Player,
                new[] { SaveFixtures.Item(21, InventoryFixtures.Sword, 1, ItemQuality.Good, 0.4f, 1f, 0, 0L, 0) });
            var document = new InventorySaveDataV2
            {
                nextInstanceId = 100L,
                containers = new[] { corpse, drop }
            };

            var rig = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(document, rig.Context());
            var captured = InventorySaveRestore.Capture(
                rig.Ids,
                new[] { Record(rig, ContainerIds.Corpse(3)), Record(rig, ContainerIds.Drop(7)) },
                null);

            Assert.AreEqual(2, captured.containers.Length);
            AssertContainer(corpse, captured.containers[0]);
            AssertContainer(drop, captured.containers[1]);
            Assert.AreEqual(ContainerKind.Corpse, (ContainerKind)captured.containers[0].kind);
            Assert.AreEqual(OwnerKind.Player, (OwnerKind)captured.containers[1].ownerKind);
        }

        [Test]
        public void SaveV2_StolenAndCashKeysSurvive()
        {
            var unit = new UnitInventorySaveData
            {
                unitSaveId = SaveFixtures.UnitId,
                bag = new[]
                {
                    SaveFixtures.Item(2, InventoryFixtures.Bandage, 1, ItemQuality.Common, 1f, 1f, 0, 99L, 0),
                    SaveFixtures.Item(3, InventoryFixtures.Cash, 10, ItemQuality.Common, 1f, 1f, 0, 0L, 0)
                }
            };
            var container = SaveFixtures.Container(
                SaveFixtures.ContainerId,
                ContainerKind.Crate,
                ItemOwner.Household("house-golden"),
                new[]
                {
                    SaveFixtures.Item(10, InventoryFixtures.Bandage, 1, ItemQuality.Common, 1f, 1f, 0, 55L, 0),
                    SaveFixtures.Item(11, InventoryFixtures.Cash, 5, ItemQuality.Common, 1f, 1f, 0, 999L, 0)
                });
            var document = new InventorySaveDataV2
            {
                nextInstanceId = 100L,
                units = new[] { unit },
                containers = new[] { container }
            };

            var rig = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(document, rig.Context());
            var captured = Capture(rig);

            Assert.AreEqual(99L, captured.units[0].bag[0].stolenFrom);
            Assert.AreEqual(0L, captured.units[0].bag[1].stolenFrom);
            Assert.AreEqual(55L, captured.containers[0].items[0].stolenFrom);
            Assert.AreEqual(0L, captured.containers[0].items[1].stolenFrom);
        }

        [Test]
        public void SaveV2_ReservationsAreNeverSaved()
        {
            var rig = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(SaveFixtures.DocumentWithEveryField(), rig.Context());
            var container = (ItemContainer)Record(rig, SaveFixtures.ContainerId).Store;
            var key = new ItemStackKey(InventoryFixtures.Food, (byte)ItemQuality.Common, 0L);
            Assert.IsTrue(container.TryReserve(in key, 0L, 1, 777L, out _));
            container.ReservationViewOwnerKey = 888L;
            Assert.AreEqual(1, container.Count(key));

            var captured = Capture(rig);
            var fresh = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(captured, fresh.Context());
            var restored = (ItemContainer)Record(fresh, SaveFixtures.ContainerId).Store;
            restored.ReservationViewOwnerKey = 888L;
            Assert.AreEqual(2, restored.Count(key));
        }

        [Test]
        public void SaveV2_GenerationRecordSurvivesAndPreventsRegeneration()
        {
            var original = SaveFixtures.DocumentWithEveryField();
            var rig = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(original, rig.Context());
            var record = Record(rig, SaveFixtures.ContainerId);
            var before = Signature(record.Store as ItemContainer);
            var generation = record.Generation;
            Assert.IsNotNull(generation);
            Assert.AreEqual(OutbreakStage.Outbreak, generation.Stage);

            var context = new LootRollContext(
                SaveFixtures.ContainerId,
                ContainerKind.Crate,
                "Kitchen",
                "Loot",
                "lab",
                OutbreakStage.Collapse,
                0,
                999u);
            var tables = ContainerFixtures.TableSet(
                ContainerKind.Crate,
                ContainerFixtures.FoodTable("would_add", 3));
            var factory = new ItemFactory(rig.Catalog, rig.Ids);
            var regenerated = ContainerLootGenerator.Generate(
                record.Store as ItemContainer,
                in context,
                tables,
                factory,
                null);

            Assert.AreSame(generation, regenerated);
            Assert.AreEqual(OutbreakStage.Outbreak, regenerated.Stage);
            Assert.AreEqual(before, Signature(record.Store as ItemContainer));
        }

        [Test]
        public void SaveV2_GoldenJson_MatchesFixture()
        {
            var original = SaveFixtures.DocumentWithEveryField();
            var rig = SaveFixtures.NewRig();
            InventorySaveRestore.Apply(original, rig.Context());
            var json = SaveJson.Write(Capture(rig));
            Assert.IsNotNull(SaveJson.Parse(json), "the written golden JSON must parse");

            var path = SaveFixtures.FixturePath("inventory-v2-golden.json");
            if (!File.Exists(path))
            {
                File.WriteAllText(path, json, new UTF8Encoding(false));
            }

            Assert.AreEqual(Normalize(File.ReadAllText(path)), Normalize(json));
        }

        [Test]
        public void SaveV2_UnknownDefsAreSkippedNotThrown()
        {
            var unit = new UnitInventorySaveData
            {
                unitSaveId = SaveFixtures.UnitId,
                bag = new[]
                {
                    SaveFixtures.Item(2, "ghost_item", 1, ItemQuality.Common, 1f, 1f, 0, 0L, 0),
                    SaveFixtures.Item(3, InventoryFixtures.Bandage, 1, ItemQuality.Common, 1f, 1f, 0, 0L, 0)
                }
            };
            var container = SaveFixtures.Container(
                SaveFixtures.ContainerId,
                ContainerKind.Crate,
                ItemOwner.None,
                new[]
                {
                    SaveFixtures.Item(10, "ghost_item", 1, ItemQuality.Common, 1f, 1f, 0, 0L, 0),
                    SaveFixtures.Item(11, InventoryFixtures.Food, 1, ItemQuality.Common, 1f, 1f, 0, 0L, 0)
                });
            var rig = SaveFixtures.NewRig();
            var context = rig.Context();
            var restored = InventorySaveRestore.Apply(new InventorySaveDataV2
            {
                nextInstanceId = 100L,
                units = new[] { unit },
                containers = new[] { container }
            }, context);

            Assert.AreEqual(2, restored);
            Assert.AreEqual(2, context.SkippedItems);
            Assert.AreEqual(1, rig.Bag.Contents.Count);
            Assert.AreEqual(InventoryFixtures.Bandage, rig.Bag.Contents[0].DefId);
        }

        private static InventorySaveDataV2 Capture(SaveRig rig)
        {
            return InventorySaveRestore.Capture(
                rig.Ids,
                new[] { Record(rig, SaveFixtures.ContainerId) },
                new[] { new InventorySaveSource(SaveFixtures.UnitId, rig.Bag, rig.Equipment) });
        }

        private static ContainerRecord Record(SaveRig rig, string containerId)
        {
            Assert.IsTrue(rig.Registry.TryGet(containerId, out var record));
            return record;
        }

        private static ContainerRecord Container(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            string id)
        {
            var container = new ItemContainer(
                id,
                ItemOwner.None,
                new VolumeCapacity(300f, Array.Empty<string>()),
                ids,
                catalog);
            return new ContainerRecord(
                id,
                ContainerKind.Crate,
                ItemOwner.None,
                new WorldPoint(1.5f, 2.5f, -7.5f),
                0,
                container,
                "Storage",
                "Loot",
                "lab",
                42u);
        }

        private static ItemContainer ContainerOf(ContainerRecord record)
        {
            return record.Store as ItemContainer;
        }

        private static ContainerGenerationRecord Generate(
            ItemContainer container,
            string id,
            OutbreakStage stage)
        {
            var context = new LootRollContext(
                id,
                ContainerKind.Crate,
                "Storage",
                "Loot",
                "lab",
                stage,
                1,
                42u);
            return ContainerLootGenerator.Generate(container, in context, null, null, null);
        }

        private static void AssertUnit(UnitInventorySaveData expected, UnitInventorySaveData actual)
        {
            Assert.AreEqual(expected.unitSaveId, actual.unitSaveId);
            Assert.AreEqual(expected.activeSlot, actual.activeSlot);
            Assert.AreEqual(expected.bag.Length, actual.bag.Length);
            for (var i = 0; i < expected.bag.Length; i++)
            {
                AssertItem(expected.bag[i], actual.bag[i]);
            }

            Assert.AreEqual(expected.equipped.Length, actual.equipped.Length);
            for (var i = 0; i < expected.equipped.Length; i++)
            {
                Assert.AreEqual(expected.equipped[i].slot, actual.equipped[i].slot);
                AssertItem(expected.equipped[i].item, actual.equipped[i].item);
            }
        }

        private static void AssertContainer(ContainerSaveData expected, ContainerSaveData actual)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.containerId, actual.containerId);
            Assert.AreEqual(expected.kind, actual.kind);
            Assert.AreEqual(expected.ownerKind, actual.ownerKind);
            Assert.AreEqual(expected.ownerKey, actual.ownerKey);
            Assert.AreEqual(expected.ownerPersonId, actual.ownerPersonId);
            Assert.AreEqual(expected.x, actual.x);
            Assert.AreEqual(expected.y, actual.y);
            Assert.AreEqual(expected.z, actual.z);
            Assert.AreEqual(expected.baseId, actual.baseId);
            Assert.AreEqual(expected.hasGeneration, actual.hasGeneration);
            Assert.AreEqual(expected.generationSeed, actual.generationSeed);
            Assert.AreEqual(expected.generationStage, actual.generationStage);
            Assert.AreEqual(expected.generationWealthTier, actual.generationWealthTier);
            Assert.AreEqual(expected.generationTableId, actual.generationTableId);
            Assert.AreEqual(expected.generationTableVersion, actual.generationTableVersion);
            Assert.AreEqual(expected.items.Length, actual.items.Length);
            for (var i = 0; i < expected.items.Length; i++)
            {
                AssertItem(expected.items[i], actual.items[i]);
            }
        }

        private static void AssertItem(ItemInstanceSaveDataV2 expected, ItemInstanceSaveDataV2 actual)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.id, actual.id);
            Assert.AreEqual(expected.defId, actual.defId);
            Assert.AreEqual(expected.qty, actual.qty);
            Assert.AreEqual(expected.quality, actual.quality);
            Assert.AreEqual(expected.condition, actual.condition);
            Assert.AreEqual(expected.maxCondition, actual.maxCondition);
            Assert.AreEqual(expected.loadedRounds, actual.loadedRounds);
            Assert.AreEqual(expected.stolenFrom, actual.stolenFrom);
            Assert.AreEqual(expected.flags, actual.flags);
        }

        private static void AssertEveryIdIsBelow(InventorySaveDataV2 data, long nextId)
        {
            for (var i = 0; i < data.units.Length; i++)
            {
                var unit = data.units[i];
                for (var j = 0; j < unit.bag.Length; j++)
                {
                    Assert.Less(unit.bag[j].id, nextId);
                }

                for (var j = 0; j < unit.equipped.Length; j++)
                {
                    Assert.Less(unit.equipped[j].item.id, nextId);
                }
            }

            for (var i = 0; i < data.containers.Length; i++)
            {
                var container = data.containers[i];
                for (var j = 0; j < container.items.Length; j++)
                {
                    Assert.Less(container.items[j].id, nextId);
                }
            }
        }

        private static string Signature(ItemContainer container)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < container.Contents.Count; i++)
            {
                var item = container.Contents[i];
                if (i > 0)
                {
                    builder.Append('|');
                }

                builder.Append(item.InstanceId).Append(':')
                    .Append(item.DefId).Append(':')
                    .Append(item.Quantity).Append(':')
                    .Append((byte)item.Quality);
            }

            return builder.ToString();
        }

        private static string Normalize(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n");
        }
    }
}
