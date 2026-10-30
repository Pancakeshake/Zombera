using System.IO;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class SaveMigrationTests
    {
        [Test]
        public void Migration_V1JsonFixture_MapsBagEquipmentAndUnknownIds()
        {
            var path = SaveFixtures.FixturePath("inventory-v1-player.json");
            Assert.IsTrue(File.Exists(path), "missing v1 fixture: " + path);
            var fixture = V1Fixture.Read(File.ReadAllText(path));
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator(100L);

            var unit = InventorySaveMigration.FromV1(
                "unit:old",
                fixture.inventory,
                fixture.equipment,
                catalog,
                ids,
                out var skipped);

            Assert.AreEqual(2, skipped);
            Assert.AreEqual("unit:old", unit.unitSaveId);
            Assert.AreEqual(2, unit.bag.Length);
            Assert.AreEqual(InventoryFixtures.Bandage, unit.bag[0].defId);
            Assert.AreEqual(2, unit.bag[0].qty);
            Assert.AreEqual(InventoryFixtures.Cash, unit.bag[1].defId);
            Assert.AreEqual(50, unit.bag[1].qty);
            Assert.AreEqual(2, unit.equipped.Length);

            var backpack = Find(unit, EquipSlot.Cape);
            Assert.AreEqual(InventoryFixtures.Backpack, backpack.defId);
            Assert.Greater(backpack.id, 0L);
            var sword = Find(unit, EquipSlot.Primary);
            Assert.AreEqual(InventoryFixtures.Sword, sword.defId);
            Assert.AreEqual(1, sword.qty);

            var backpackCount = 0;
            for (var i = 0; i < unit.bag.Length; i++)
            {
                if (unit.bag[i].defId == InventoryFixtures.Backpack)
                {
                    backpackCount++;
                }
            }

            Assert.AreEqual(0, backpackCount, "the equipped backpack must not be duplicated in the bag");
        }

        [Test]
        public void Migration_ItemInstancesWinOverParallelLists()
        {
            var legacy = new InventorySaveDataV1();
            legacy.itemIds.Add(InventoryFixtures.Bandage);
            legacy.quantities.Add(9);
            legacy.itemInstances.Add(new ItemInstanceSaveDataV1
            {
                itemId = InventoryFixtures.Sword,
                quantity = 1,
                durability = 0.5f
            });
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();

            var unit = InventorySaveMigration.FromV1(legacy, catalog, ids);

            Assert.AreEqual(1, unit.bag.Length);
            Assert.AreEqual(InventoryFixtures.Sword, unit.bag[0].defId);
            Assert.AreEqual(0.5f, unit.bag[0].condition);
            Assert.AreEqual(1f, unit.bag[0].maxCondition);
            Assert.AreEqual((byte)ItemQuality.Common, unit.bag[0].quality);
        }

        [Test]
        public void Migration_ContainerFromV1_UntouchedStaysNull_GeneratedKeepsRecord()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var untouched = new LootContainerSaveDataV1
            {
                containerId = "house:old:untouched",
                lootGenerated = false
            };
            Assert.IsNull(InventorySaveMigration.ContainerFromV1(untouched, catalog, ids));

            var generated = new LootContainerSaveDataV1
            {
                containerId = "house:old:generated",
                lootGenerated = true,
                position = new V1Position { x = 4.5f, y = 0f, z = -1.5f }
            };
            generated.itemIds.Add(InventoryFixtures.Food);
            generated.quantities.Add(3);
            generated.itemIds.Add("ghost_item");
            generated.quantities.Add(1);

            var container = InventorySaveMigration.ContainerFromV1(
                generated,
                catalog,
                ids,
                out var skipped);

            Assert.IsNotNull(container);
            Assert.IsTrue(container.hasGeneration);
            Assert.AreEqual(1, container.items.Length);
            Assert.AreEqual(3, container.items[0].qty);
            Assert.AreEqual(1, skipped);
            Assert.AreEqual(4.5f, container.x);
            Assert.AreEqual(-1.5f, container.z);
        }

        private static ItemInstanceSaveDataV2 Find(UnitInventorySaveData unit, EquipSlot slot)
        {
            for (var i = 0; i < unit.equipped.Length; i++)
            {
                if (unit.equipped[i].slot == (int)slot)
                {
                    return unit.equipped[i].item;
                }
            }

            Assert.Fail("equipped slot not found: " + slot);
            return null;
        }
    }
}
