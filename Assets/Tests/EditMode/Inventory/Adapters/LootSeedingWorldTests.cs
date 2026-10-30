using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Data;
using Zombera.Interiors;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    ///     Unity-only coverage for live-a3: the authored loot data installs real core tables, a legacy
    ///     container seeds its LEGACY table on the first access by any path, and a table-less legacy
    ///     container falls back to the core tables.
    /// </summary>
    public sealed class LootSeedingWorldTests
    {
        private const string RegistryPath =
            "Assets/02_Shared/ScriptableObjects/Items/ItemSaveRegistry.asset";

        private readonly List<GameObject> _objects = new();
        private readonly List<Component> _lifecycle = new();
        private readonly List<ScriptableObject> _scriptables = new();
        private int _houseId;

        [SetUp]
        public void SetUp()
        {
            InventoryWorld.Reset();
            InventoryRuntime.ResetForTests();
            InventoryLootData.ResetForTests();
            HouseRegistry.ResetForNewSession();
            ContainerIdAllocator.ResetForTests();
            InventorySeams.ResetForTests();
            ContainerInteractionProvider.EnsureRegistered();
            AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(RegistryPath);
            _houseId = RegisterHouse(new Vector3(200f, 0f, 200f));
        }

        [TearDown]
        public void TearDown()
        {
            InventoryWorld.Reset();
            ContainerInteractionProvider.Unregister();
            HouseRegistry.ResetForNewSession();
            InventorySeams.ResetForTests();
            ContainerIdAllocator.ResetForTests();
            InventoryLootData.ResetForTests();
            for (var i = 0; i < _lifecycle.Count; i++)
                EditModeLifecycle.Stop(_lifecycle[i]);

            _lifecycle.Clear();
            for (var i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null) UnityEngine.Object.DestroyImmediate(_objects[i]);
            }

            for (var i = 0; i < _scriptables.Count; i++)
            {
                if (_scriptables[i] != null) UnityEngine.Object.DestroyImmediate(_scriptables[i]);
            }

            _objects.Clear();
            _scriptables.Clear();
            InventoryRuntime.ResetForTests();
            InventoryWorld.InstallLootAssets(null, null);
        }

        [Test]
        public void AuthoredData_InstallsKindsAndTablesAndFiltersUnknownIds()
        {
            Assert.IsTrue(InventoryLootData.EnsureInstalled(), "the authored loot Resources did not load");
            Assert.IsTrue(InventoryLootData.IsInstalled);
            Assert.IsTrue(InventoryLootData.TryLoad(
                InventoryRuntime.Catalog,
                out var kinds,
                out var tables,
                out var report));
            Assert.AreEqual(21, kinds.All.Count, "container_kinds.json was not fully loaded");
            Assert.AreEqual(22, tables.Count, "loot_tables.json was not fully loaded");
            Assert.LessOrEqual(report.FirstDroppedIds.Count, 10);
            if (report.DroppedEntries > 0)
            {
                Assert.Greater(report.FirstDroppedIds.Count, 0, "the drop report carries no ids");
            }
        }

        [Test]
        public void InstalledHouseTable_RollsNonEmptyForAtLeastOneSeed()
        {
            InstallRealData();
            Assert.IsTrue(InventoryLootData.TryLoad(
                InventoryRuntime.Catalog,
                out _,
                out var tables,
                out _));

            var anyNonEmpty = false;
            var seeds = new[] { 1, 2, 3, 7, 42 };
            for (var i = 0; i < seeds.Length; i++)
            {
                var store = NewStore("house:seed-test:" + seeds[i]);
                var context = new LootRollContext(
                    store.StoreId,
                    ContainerKind.Wardrobe,
                    "Bedroom",
                    "Storage",
                    string.Empty,
                    OutbreakStage.PreOutbreak,
                    0,
                    unchecked((uint)seeds[i]));
                ContainerLootGenerator.Generate(
                    store,
                    in context,
                    tables,
                    InventoryRuntime.Factory,
                    new InventoryRandom(unchecked((ulong)seeds[i])));
                anyNonEmpty |= store.Contents.Count > 0;
            }

            Assert.IsTrue(anyNonEmpty, "no seed produced loot from an installed house table");
        }

        [Test]
        public void HouseContainer_SearchUsesInstalledCoreTables()
        {
            InstallRealData();
            var behaviour = CreateHouseContainer(11, new Vector3(200.4f, 0f, 200.4f), "Wardrobe");
            Assert.IsTrue(behaviour.IsRegistered, "the prop did not resolve its house");

            var unit = CreateUnit(new Vector3(200.1f, 0f, 200.1f));
            Assert.IsTrue(InventoryWorld.TryBeginSearch(unit, behaviour.ContainerId));
            Assert.Greater(behaviour.Store.Contents.Count, 0,
                "the house container searched empty with the real tables installed");
        }

        [Test]
        public void SearchFirst_AndOpenFirst_RollTheSameItemsForTheSameSeed()
        {
            var table = CreateLegacyTable("weapon_glock");
            var first = CreateLegacyContainer("legacy:same-seed", "Wardrobe", table);
            var seed = first.LegacySeed;
            var unit = CreateUnit(new Vector3(200.1f, 0f, 200.1f));
            Assert.IsTrue(InventoryWorld.TryBeginSearch(unit, first.ContainerId));
            InventoryWorld.Tick(10f);
            var searchFirst = CountBag(unit.GetComponent<UnitInventory>().Bag);
            Assert.Greater(Total(searchFirst), 0, "the search-first run rolled nothing");

            ResetWorldAndDestroy(first);
            var second = CreateLegacyContainer("legacy:same-seed", "Wardrobe", table);
            var openFirst = CountStacks(second.OpenContainer(seed));

            Assert.AreEqual(Total(searchFirst), Total(openFirst));
            AssertCountsEqual(searchFirst, openFirst);
        }

        [Test]
        public void SecondAccess_NeverRerolls_AcrossOpenTransferAndSearch()
        {
            var table = CreateLegacyTable("weapon_glock");
            var loot = CreateLegacyContainer("legacy:no-reroll", "Wardrobe", table);
            var first = CountStacks(loot.OpenContainer());
            Assert.Greater(Total(first), 0);

            var second = CountStacks(loot.OpenContainer());
            AssertCountsEqual(first, second);

            var unit = CreateUnit(new Vector3(200.1f, 0f, 200.1f));
            var bag = unit.GetComponent<UnitInventory>().Bag;
            Assert.IsTrue(loot.TransferAllTo(unit.GetComponent<UnitInventory>()));
            AssertCountsEqual(first, CountBag(bag));
            Assert.IsFalse(loot.TransferAllTo(unit.GetComponent<UnitInventory>()));

            Assert.IsTrue(InventoryWorld.TryBeginSearch(unit, loot.ContainerId));
            InventoryWorld.Tick(10f);
            AssertCountsEqual(first, CountBag(bag), "the timed search re-rolled an already-looted container");
        }

        [Test]
        public void RestoredLegacyState_IsNotToppedUpByTheSearch()
        {
            InstallRealData();
            var loot = CreateLegacyContainer("legacy:restored", "Wardrobe", CreateLegacyTable("weapon_glock"));
            loot.RestoreLootState(new[] { new ItemStack(InventoryRuntime.GetDefinition("weapon_glock"), 1) });
            var unit = CreateUnit(new Vector3(200.1f, 0f, 200.1f));

            Assert.IsTrue(InventoryWorld.TryBeginSearch(unit, loot.ContainerId));
            InventoryWorld.Tick(10f);

            var bag = CountBag(unit.GetComponent<UnitInventory>().Bag);
            Assert.AreEqual(1, Total(bag), "the search added core loot to a restored container");
            Assert.AreEqual(1, bag["weapon_glock"]);
            Assert.AreEqual(0, loot.GeneratedLoot.Count);
        }

        [Test]
        public void LegacyContainerWithoutTable_FallsBackToCoreTables()
        {
            InstallRealData();
            var loot = CreateLegacyContainer("legacy:core-fallback", "Wardrobe", null);
            var opened = loot.OpenContainer();
            Assert.Greater(opened.Count, 0, "the table-less legacy container rolled no core loot");
            Assert.IsTrue(loot.HasGeneratedLoot);
        }

        private void InstallRealData()
        {
            Assert.IsTrue(InventoryLootData.EnsureInstalled(), "the authored loot Resources did not load");
        }

        private static ItemContainer NewStore(string id)
        {
            return new ItemContainer(
                id,
                ItemOwner.None,
                new VolumeCapacity(float.PositiveInfinity, Array.Empty<string>()),
                InventoryRuntime.Ids,
                InventoryRuntime.Catalog);
        }

        private int RegisterHouse(Vector3 position)
        {
            var instance = new HouseInstance
            {
                Position = position,
                Rotation = Quaternion.identity,
                ArchetypeKey = "loot-seeding-test-house",
                FallbackFootprintXZ = new Rect(position.x - 4f, position.z - 4f, 8f, 8f),
                FallbackHeight = 6f
            };
            return HouseRegistry.Register(instance);
        }

        private ContainerBehaviour CreateHouseContainer(int propIndex, Vector3 position, string kind)
        {
            var prop = new GameObject("LootSeedingProp_" + propIndex);
            prop.transform.position = position;
            _objects.Add(prop);
            var tag = prop.AddComponent<HousePropTag>();
            tag.Configure(propIndex, 0, "Bedroom", HousePropRole.Storage, kind, 0f);
            var behaviour = prop.AddComponent<ContainerBehaviour>();
            TrackAndStart(behaviour);
            return behaviour;
        }

        private LootContainer CreateLegacyContainer(string id, string name, LootTable table)
        {
            var go = new GameObject(name);
            go.transform.position = new Vector3(200.3f, 0f, 200.3f);
            go.SetActive(false);
            _objects.Add(go);
            var loot = go.AddComponent<LootContainer>();
            loot.ConfigureLegacyLoot(id, LootLocationType.House, 3, table);
            go.SetActive(true);
            TrackAndStart(loot);
            return loot;
        }

        private void TrackAndStart(Component component)
        {
            _lifecycle.Add(component);
            EditModeLifecycle.Start(component);
        }

        private LootTable CreateLegacyTable(params string[] itemIds)
        {
            var host = new GameObject("LootSeedingTable");
            host.SetActive(false);
            _objects.Add(host);
            var table = host.AddComponent<LootTable>();

            var data = ScriptableObject.CreateInstance<LootTableData>();
            _scriptables.Add(data);
            data.entries = new List<LootTableEntryData>();
            for (var i = 0; i < itemIds.Length; i++)
            {
                data.entries.Add(new LootTableEntryData
                {
                    item = InventoryRuntime.GetDefinition(itemIds[i]),
                    weight = 1f,
                    minQuantity = 1,
                    maxQuantity = 1
                });
            }

            var locationTables = new List<LocationLootTable>
            {
                new LocationLootTable { locationType = LootLocationType.House, lootTable = data }
            };
            typeof(LootTable)
                .GetField("locationLootTables", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(table, locationTables);
            return table;
        }

        private Unit CreateUnit(Vector3 position)
        {
            var go = new GameObject("LootSeedingUnit");
            go.transform.position = position;
            _objects.Add(go);
            var unit = go.AddComponent<Unit>();
            go.AddComponent<UnitInventory>();
            return unit;
        }

        private void ResetWorldAndDestroy(LootContainer container)
        {
            InventoryWorld.Reset();
            EditModeLifecycle.Stop(container);
            _lifecycle.Remove(container);
            if (container != null && container.gameObject != null)
            {
                UnityEngine.Object.DestroyImmediate(container.gameObject);
            }
        }

        private static int Total(Dictionary<string, int> counts)
        {
            var total = 0;
            foreach (var pair in counts)
            {
                total += pair.Value;
            }

            return total;
        }

        private static Dictionary<string, int> CountStacks(IReadOnlyList<ItemStack> stacks)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < stacks.Count; i++)
            {
                var stack = stacks[i];
                if (stack.item == null || stack.quantity <= 0)
                {
                    continue;
                }

                counts.TryGetValue(stack.item.itemId, out var count);
                counts[stack.item.itemId] = count + stack.quantity;
            }

            return counts;
        }

        private static Dictionary<string, int> CountBag(ItemContainer bag)
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var contents = bag.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                var item = contents[i];
                counts.TryGetValue(item.DefId, out var count);
                counts[item.DefId] = count + item.Quantity;
            }

            return counts;
        }

        private static void AssertCountsEqual(
            Dictionary<string, int> expected,
            Dictionary<string, int> actual,
            string message = null)
        {
            Assert.AreEqual(expected.Count, actual.Count, message);
            foreach (var pair in expected)
            {
                Assert.IsTrue(actual.TryGetValue(pair.Key, out var count), message + " missing " + pair.Key);
                Assert.AreEqual(pair.Value, count, message + " quantity of " + pair.Key);
            }
        }
    }
}
