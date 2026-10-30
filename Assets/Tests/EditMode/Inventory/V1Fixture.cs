using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    /// The three v1 documents the migration test needs, read from one fixture file whose keys and
    /// field names are the live v1 DTO names (inventory/itemIds/quantities/itemInstances and
    /// equipment/slot/itemId/lootGenerated/position).
    /// </summary>
    internal sealed class V1Fixture
    {
        public InventorySaveDataV1 inventory = new InventorySaveDataV1();
        public List<EquipmentSaveDataV1> equipment = new List<EquipmentSaveDataV1>();
        public LootContainerSaveDataV1 lootContainer;

        public static V1Fixture Read(string json)
        {
            var root = SaveJson.AsObject(SaveJson.Parse(json));
            var fixture = new V1Fixture();
            ReadInventory(fixture, SaveJson.AsObject(SaveJson.Get(root, "inventory")));
            ReadEquipment(fixture, SaveJson.AsArray(SaveJson.Get(root, "equipment")));
            ReadLootContainer(fixture, SaveJson.AsObject(SaveJson.Get(root, "lootContainer")));
            return fixture;
        }

        private static void ReadInventory(V1Fixture fixture, Dictionary<string, object> data)
        {
            if (data == null)
            {
                return;
            }

            fixture.inventory.currentWeight = SaveJson.AsFloat(SaveJson.Get(data, "currentWeight"));
            ReadStrings(fixture.inventory.itemIds, SaveJson.AsArray(SaveJson.Get(data, "itemIds")));
            ReadInts(fixture.inventory.quantities, SaveJson.AsArray(SaveJson.Get(data, "quantities")));
            var instances = SaveJson.AsArray(SaveJson.Get(data, "itemInstances"));
            if (instances == null)
            {
                return;
            }

            for (var i = 0; i < instances.Count; i++)
            {
                var entry = SaveJson.AsObject(instances[i]);
                if (entry == null)
                {
                    continue;
                }

                fixture.inventory.itemInstances.Add(new ItemInstanceSaveDataV1
                {
                    instanceId = SaveJson.AsString(SaveJson.Get(entry, "instanceId")),
                    itemId = SaveJson.AsString(SaveJson.Get(entry, "itemId")),
                    quantity = SaveJson.AsInt(SaveJson.Get(entry, "quantity")),
                    durability = SaveJson.AsFloat(SaveJson.Get(entry, "durability")),
                    customDataJson = SaveJson.AsString(SaveJson.Get(entry, "customDataJson"))
                });
            }
        }

        private static void ReadEquipment(V1Fixture fixture, List<object> data)
        {
            if (data == null)
            {
                return;
            }

            for (var i = 0; i < data.Count; i++)
            {
                var entry = SaveJson.AsObject(data[i]);
                if (entry == null)
                {
                    continue;
                }

                fixture.equipment.Add(new EquipmentSaveDataV1
                {
                    slot = SaveJson.AsInt(SaveJson.Get(entry, "slot")),
                    itemInstanceId = SaveJson.AsString(SaveJson.Get(entry, "itemInstanceId")),
                    itemId = SaveJson.AsString(SaveJson.Get(entry, "itemId"))
                });
            }
        }

        private static void ReadLootContainer(V1Fixture fixture, Dictionary<string, object> data)
        {
            if (data == null)
            {
                return;
            }

            var loot = new LootContainerSaveDataV1
            {
                containerId = SaveJson.AsString(SaveJson.Get(data, "containerId")),
                lootGenerated = SaveJson.AsBool(SaveJson.Get(data, "lootGenerated"))
            };
            ReadStrings(loot.itemIds, SaveJson.AsArray(SaveJson.Get(data, "itemIds")));
            ReadInts(loot.quantities, SaveJson.AsArray(SaveJson.Get(data, "quantities")));
            var position = SaveJson.AsObject(SaveJson.Get(data, "position"));
            if (position != null)
            {
                loot.position = new V1Position
                {
                    x = SaveJson.AsFloat(SaveJson.Get(position, "x")),
                    y = SaveJson.AsFloat(SaveJson.Get(position, "y")),
                    z = SaveJson.AsFloat(SaveJson.Get(position, "z"))
                };
            }

            fixture.lootContainer = loot;
        }

        private static void ReadStrings(List<string> target, List<object> values)
        {
            if (values == null)
            {
                return;
            }

            for (var i = 0; i < values.Count; i++)
            {
                target.Add(SaveJson.AsString(values[i]));
            }
        }

        private static void ReadInts(List<int> target, List<object> values)
        {
            if (values == null)
            {
                return;
            }

            for (var i = 0; i < values.Count; i++)
            {
                target.Add(SaveJson.AsInt(values[i]));
            }
        }
    }
}
