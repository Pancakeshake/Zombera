using System;
using System.Collections.Generic;
using System.Text;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    internal static class ContainerFixtures
    {
        public const string Food = "food_can";
        public const string Medical = "med_bandage";
        public const string Knife = "tool_knife";
        public const string Cash = "currency_cash";
        public const string Wood = "mat_wood";
        public const string Scrap = "mat_scrap_metal";
        public const string Dirt = "mat_dirt";
        public const string Rag = "rag";
        public const string Shirt = "shirt";
        public const string Ammo = "ammo_9mm";
        public const string Valuable = "valuable_watch";

        public static ItemCatalog BuildCatalog()
        {
            return new ItemCatalog(new[]
            {
                Def(Food, ItemCategory.Food, Tags("food", "consumable"), 0.4f, 0.4f, true, 10),
                Def(Medical, ItemCategory.Medical, Tags("medical", "consumable"), 0.1f, 0.1f, true, 10),
                Def(Knife, ItemCategory.Weapon, Tags("weapon"), 1f, 1f, false, 1),
                Def(Cash, ItemCategory.Currency, Tags("currency"), 0f, 0f, true, 1000000),
                Def(Wood, ItemCategory.Material, Tags("material"), 1f, 2f, true, 20),
                Def(Scrap, ItemCategory.Material, Tags("material", "scrap"), 0.5f, 0.4f, true, 100),
                Def(Dirt, ItemCategory.Material, Tags("material", "bulk"), 2f, 100f, true, 20),
                Def(Rag, ItemCategory.Generic, Tags("junk"), 0.05f, 0.1f, true, 20),
                Def(Shirt, ItemCategory.Generic, Tags("clothing"), 0.2f, 2f, false, 1),
                Def(Ammo, ItemCategory.Ammo, Tags("ammo"), 0.01f, 0.02f, true, 100),
                Def(Valuable, ItemCategory.Generic, Tags("valuable"), 0.1f, 0.1f, false, 1)
            });
        }

        public static ContainerKindCatalog Kinds()
        {
            return ContainerKindCatalog.CreateDefault();
        }

        public static ContainerRecord Record(
            string id,
            ContainerKind kind,
            ItemOwner owner,
            float volumeL,
            string[] filters,
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            float x,
            float z,
            int baseId = 0)
        {
            var container = new ItemContainer(
                id,
                owner,
                new VolumeCapacity(volumeL, filters),
                ids,
                catalog);
            return new ContainerRecord(
                id,
                kind,
                owner,
                new WorldPoint(x, 0f, z),
                baseId,
                container,
                "Storage",
                "Loot",
                "lab",
                42u);
        }

        public static ItemContainer Bag(ItemCatalog catalog, ItemInstanceIdAllocator ids)
        {
            return new ItemContainer(
                "bag",
                ItemOwner.Player,
                new VolumeCapacity(2000f, Array.Empty<string>()),
                ids,
                catalog);
        }

        public static LootTableDef FoodTable(string id, int rolls)
        {
            return new LootTableDef(
                id,
                new[]
                {
                    new LootEntry(Food, string.Empty, 100, 1, 1, 1f,
                        ItemQuality.Common, ItemQuality.Common)
                },
                Array.Empty<LootRuleModifier>(),
                rolls,
                1,
                ContainerKind.Crate,
                string.Empty,
                string.Empty);
        }

        public static LootTableDef StageTable(string id, int rolls)
        {
            return new LootTableDef(
                id,
                new[]
                {
                    new LootEntry(Food, string.Empty, 60, 1, 1, 1f,
                        ItemQuality.Common, ItemQuality.Common),
                    new LootEntry(Medical, string.Empty, 25, 1, 1, 1f,
                        ItemQuality.Common, ItemQuality.Common),
                    new LootEntry(Rag, string.Empty, 15, 1, 1, 1f,
                        ItemQuality.Common, ItemQuality.Common)
                },
                new[]
                {
                    new LootRuleModifier(OutbreakStage.Outbreak, null, "consumable", 0.55f, 1f, 0),
                    new LootRuleModifier(OutbreakStage.Collapse, null, "medical", 0.5f, 0.8f, 0),
                    new LootRuleModifier(OutbreakStage.Collapse, null, "consumable", 0.3f, 0.7f, 0),
                    new LootRuleModifier(OutbreakStage.Collapse, null, "junk", 1.2f, 0.6f, 0)
                },
                rolls,
                1,
                ContainerKind.Crate,
                string.Empty,
                string.Empty);
        }

        public static LootTableSet TableSet(ContainerKind kind, LootTableDef table)
        {
            return new LootTableSet(new[]
            {
                new LootTableDef(
                    table.Id,
                    table.Entries,
                    table.Modifiers,
                    table.Rolls,
                    table.Version,
                    kind,
                    table.RoomType,
                    table.ArchetypeKey)
            });
        }

        public static LootRollContext Context(string id, ContainerKind kind, OutbreakStage stage)
        {
            return new LootRollContext(
                id,
                kind,
                "Storage",
                "Loot",
                "lab",
                stage,
                1,
                42u);
        }

        public static string Signature(ItemContainer container)
        {
            var builder = new StringBuilder();
            var contents = container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append('|');
                }

                builder.Append(contents[i].DefId).Append(':')
                    .Append(contents[i].Quantity).Append(':')
                    .Append((byte)contents[i].Quality);
            }

            return builder.ToString();
        }

        public static ItemInstance Find(ItemContainer container, string defId)
        {
            var contents = container.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (contents[i].DefId == defId)
                {
                    return contents[i];
                }
            }

            return null;
        }

        public static void Add(ItemContainer container, string defId, int quantity, long stolen = 0L)
        {
            if (!container.TryAdd(
                    new ItemStackKey(defId, (byte)ItemQuality.Common, stolen),
                    quantity))
            {
                throw new InvalidOperationException("Fixture add failed: " + defId);
            }
        }

        private static ItemDef Def(
            string id,
            ItemCategory category,
            string[] tags,
            float weightKg,
            float volumeL,
            bool stackable,
            int maxStack)
        {
            return new ItemDef(
                id,
                id,
                category,
                tags,
                weightKg,
                volumeL,
                stackable,
                maxStack,
                0,
                0,
                1,
                string.Empty,
                string.Empty,
                0f,
                EquipSlotHint.None);
        }

        private static string[] Tags(params string[] tags)
        {
            return tags;
        }
    }

    internal sealed class TestNoiseSink : ISearchNoiseSink
    {
        public int Count { get; private set; }
        public float LastRadiusM { get; private set; }

        public void Publish(WorldPoint p, float radiusM, object source)
        {
            Count++;
            LastRadiusM = radiusM;
        }
    }
}
