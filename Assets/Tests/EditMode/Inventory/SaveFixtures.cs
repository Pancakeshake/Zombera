using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    internal sealed class SaveRig
    {
        public SaveRig(
            ItemCatalog catalog,
            ItemInstanceIdAllocator ids,
            ContainerRegistry registry,
            ItemContainer bag,
            UnitEquipment equipment)
        {
            Catalog = catalog;
            Ids = ids;
            Registry = registry;
            Bag = bag;
            Equipment = equipment;
        }

        public ItemCatalog Catalog { get; }
        public ItemInstanceIdAllocator Ids { get; }
        public ContainerRegistry Registry { get; }
        public ItemContainer Bag { get; }
        public UnitEquipment Equipment { get; }

        public InventoryRestoreContext Context()
        {
            return new InventoryRestoreContext(
                Catalog,
                Ids,
                Registry,
                _ => Bag,
                _ => Equipment,
                null);
        }
    }

    internal static class SaveFixtures
    {
        public const string UnitId = "unit:player";
        public const string ContainerId = "house:golden:1";

        public static SaveRig NewRig()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var registry = new ContainerRegistry();
            var bag = new ItemContainer(
                UnitId,
                ItemOwner.Player,
                new VolumeCapacity(1000f, Array.Empty<string>()),
                ids,
                catalog);
            var equipment = new UnitEquipment(1, catalog);
            return new SaveRig(catalog, ids, registry, bag, equipment);
        }

        /// <summary>A document that fills every v2 field with a non-default value.</summary>
        public static InventorySaveDataV2 DocumentWithEveryField()
        {
            var unit = new UnitInventorySaveData
            {
                unitSaveId = UnitId,
                bag = new[]
                {
                    Item(2, InventoryFixtures.Bandage, 2, ItemQuality.Good, 0.75f, 1f, 0, 123L,
                        (int)ItemFlags.QuestLocked),
                    Item(3, InventoryFixtures.Cash, 50, ItemQuality.Common, 1f, 1f, 0, 0L, 0),
                    Item(4, InventoryFixtures.Wood, 3, ItemQuality.Excellent, 1f, 1f, 0, 0L, 0)
                },
                equipped = new[]
                {
                    new EquippedSaveData
                    {
                        slot = (int)EquipSlot.Primary,
                        item = Item(5, InventoryFixtures.Sword, 1, ItemQuality.Masterwork, 0.6f,
                            0.9f, 0, 0L, (int)ItemFlags.Confiscated)
                    },
                    new EquippedSaveData
                    {
                        slot = (int)EquipSlot.Cape,
                        item = Item(6, InventoryFixtures.Backpack, 1, ItemQuality.Common, 1f, 1f,
                            0, 0L, 0)
                    }
                },
                activeSlot = (int)EquipSlot.Primary
            };

            var container = new ContainerSaveData
            {
                containerId = ContainerId,
                kind = (int)ContainerKind.Crate,
                ownerKind = (int)OwnerKind.Household,
                ownerKey = "house-golden",
                ownerPersonId = 0,
                x = 12.5f,
                y = 0f,
                z = -3.25f,
                baseId = 7,
                hasGeneration = true,
                generationSeed = 1234567890123UL,
                generationStage = (int)OutbreakStage.Outbreak,
                generationWealthTier = 2,
                generationTableId = "crate_general",
                generationTableVersion = 1,
                items = new[]
                {
                    Item(10, InventoryFixtures.Food, 2, ItemQuality.Common, 1f, 1f, 0, 0L, 0),
                    Item(11, InventoryFixtures.Bandage, 1, ItemQuality.Poor, 0.25f, 1f, 9, 77L,
                        (int)ItemFlags.Confiscated)
                }
            };

            return new InventorySaveDataV2
            {
                version = 2,
                nextInstanceId = 1000L,
                units = new[] { unit },
                containers = new[] { container }
            };
        }

        public static ItemInstanceSaveDataV2 Item(
            long id,
            string defId,
            int qty,
            ItemQuality quality,
            float condition,
            float maxCondition,
            int loadedRounds,
            long stolenFrom,
            int flags)
        {
            return new ItemInstanceSaveDataV2
            {
                id = id,
                defId = defId,
                qty = qty,
                quality = (byte)quality,
                condition = condition,
                maxCondition = maxCondition,
                loadedRounds = loadedRounds,
                stolenFrom = stolenFrom,
                flags = flags
            };
        }

        public static ContainerSaveData Container(
            string id,
            ContainerKind kind,
            ItemOwner owner,
            ItemInstanceSaveDataV2[] items)
        {
            return new ContainerSaveData
            {
                containerId = id,
                kind = (int)kind,
                ownerKind = (int)owner.Kind,
                ownerKey = owner.Key,
                ownerPersonId = owner.PersonId,
                x = 1.5f,
                y = 2.5f,
                z = -7.5f,
                items = items
            };
        }

        public static string FixturePath(string name)
        {
            return Path.Combine(FixtureDir(), name);
        }

        public static string FixtureDir()
        {
            var root = FindRoot();
            var directory = Path.Combine(root, "Assets", "Tests", "EditMode", "Inventory", "Fixtures");
            Directory.CreateDirectory(directory);
            return directory;
        }

        private static string FindRoot()
        {
            var starts = new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory };
            for (var i = 0; i < starts.Length; i++)
            {
                var directory = new DirectoryInfo(starts[i]);
                while (directory != null)
                {
                    if (Directory.Exists(Path.Combine(directory.FullName, "Assets")))
                    {
                        return directory.FullName;
                    }

                    directory = directory.Parent;
                }
            }

            throw new DirectoryNotFoundException("could not locate the worktree root");
        }
    }
}
