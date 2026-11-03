using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.Systems;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    /// Unity-only EditMode coverage for the I3 adapters. The offline lab excludes this folder; the
    /// pure rules it depends on are covered by <see cref="AdapterRulesTests" />.
    /// </summary>
    public sealed class InventoryAdapterTests
    {
        private const string RegistryPath = "Assets/02_Shared/ScriptableObjects/Items/ItemSaveRegistry.asset";
        private const string TShirtPath =
            "Assets/01_Game/03_Characters/Clothing/Chest/T-Shirt/Data/T-shirt.asset";

        private readonly List<GameObject> _objects = new();

        [SetUp]
        public void SetUp()
        {
            InventoryRuntime.ResetForTests();
            AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(RegistryPath);
        }

        [TearDown]
        public void TearDown()
        {
            for (var i = 0; i < _objects.Count; i++)
            {
                if (_objects[i] != null) UnityEngine.Object.DestroyImmediate(_objects[i]);
            }

            _objects.Clear();
            InventoryRuntime.ResetForTests();
        }

        [Test]
        public void RealCatalog_ResolvesAllFiftyFourAndTheMissingTShirt()
        {
            var assets = LoadAllItemDefinitions();
            var catalog = ItemCatalogProvider.Build(assets, out var definitions);

            Assert.GreaterOrEqual(catalog.Count, 54);
            Assert.IsTrue(catalog.TryGet("clothes_chest_t_shirt", out var tshirt));
            Assert.IsTrue(definitions.ContainsKey("clothes_chest_t_shirt"));
            var tshirtAsset = AssetDatabase.LoadAssetAtPath<ItemDefinition>(TShirtPath);
            Assert.IsNotNull(tshirtAsset);
            Assert.AreEqual(tshirtAsset.economyValue, tshirt.EconomyValue);
        }

        [Test]
        public void DuplicateItemId_IsAClearBootError()
        {
            var first = ScriptableObject.CreateInstance<ItemDefinition>();
            var second = ScriptableObject.CreateInstance<ItemDefinition>();
            first.itemId = "duplicate_test";
            second.itemId = "duplicate_test";

            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                    ItemCatalogProvider.Build(new[] { first, second }, out _));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        [Test]
        public void NewItemDefinition_StartsAtTheDefaultPrice()
        {
            var item = ScriptableObject.CreateInstance<ItemDefinition>();

            try
            {
                Assert.AreEqual(ItemDefinition.DefaultEconomyValue, item.economyValue);
                Assert.AreEqual(200, ItemDefinition.DefaultEconomyValue);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(item);
            }
        }

        [Test]
        public void RegistryBootValidation_AddsTheTShirtOnce()
        {
            var registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(RegistryPath);
            Assert.IsNotNull(registry);
            AssetDatabase.LoadAssetAtPath<ItemDefinition>(TShirtPath);
            ItemSaveRegistry.ResetBootValidationForTests();

            registry.Initialize();

            Assert.IsNotNull(registry.GetItem("clothes_chest_t_shirt"));
        }

        [Test]
        public void BagAdapter_AddRemoveQuantityAndItemsStayInOrder()
        {
            var inventory = NewInventory();
            var glock = InventoryRuntime.GetDefinition("weapon_glock");
            var shirt = InventoryRuntime.GetDefinition("clothes_chest_shirt_white");

            Assert.IsTrue(inventory.AddItem(glock, 1));
            Assert.IsTrue(inventory.AddItem(shirt, 1));
            Assert.AreEqual(2, inventory.Items.Count);
            Assert.AreSame(glock, inventory.Items[0].item);
            Assert.AreSame(shirt, inventory.Items[1].item);

            Assert.IsTrue(inventory.RemoveItem(glock, 1));
            Assert.AreEqual(0, inventory.GetQuantity(glock));
            Assert.AreEqual(1, inventory.Items.Count);
            Assert.AreSame(shirt, inventory.Items[0].item);
        }

        [Test]
        public void EquipMovesTheInstanceOutOfTheBagAndUnequipReturnsIt()
        {
            var go = NewObject("equip-unit");
            var inventory = go.AddComponent<UnitInventory>();
            var equipment = go.AddComponent<EquipmentSystem>();
            var glock = InventoryRuntime.GetDefinition("weapon_glock");

            Assert.IsTrue(inventory.AddItem(glock, 1));
            Assert.IsTrue(equipment.Equip(EquipmentSlot.LeftHand, glock));
            Assert.AreEqual(0, inventory.GetQuantity(glock));
            Assert.IsTrue(equipment.CoreEquipment.TryGet(EquipSlot.Primary, out var equipped));
            Assert.AreEqual("weapon_glock", equipped.DefId);

            Assert.IsTrue(equipment.Unequip(EquipmentSlot.LeftHand));
            Assert.AreEqual(1, inventory.GetQuantity(glock));
            Assert.AreEqual(0, equipment.CoreEquipment.Count);
        }

        [Test]
        public void EquipWithoutABagCopy_KeepsTheLegacyRestorePathWorking()
        {
            var go = NewObject("restore-unit");
            var inventory = go.AddComponent<UnitInventory>();
            var equipment = go.AddComponent<EquipmentSystem>();
            var glock = InventoryRuntime.GetDefinition("weapon_glock");

            Assert.IsTrue(equipment.Equip(EquipmentSlot.LeftHand, glock));
            Assert.AreEqual(0, inventory.GetQuantity(glock));
            Assert.IsTrue(equipment.CoreEquipment.TryGet(EquipSlot.Primary, out var equipped));
            Assert.AreEqual("weapon_glock", equipped.DefId);
        }

        [Test]
        public void DeathDrops_MovesTheBagIntoACorpseContainer()
        {
            var go = NewObject("dead-unit");
            var inventory = go.AddComponent<UnitInventory>();
            var drops = go.AddComponent<DeathDropsBehaviour>();
            var glock = InventoryRuntime.GetDefinition("weapon_glock");
            Assert.IsTrue(inventory.AddItem(glock, 1));

            drops.OnUnitDied();

            var corpse = FindCorpse();
            Assert.IsTrue(corpse.HasValue);
            Assert.AreEqual(1, corpse.Value.Store.Count("weapon_glock"));
            Assert.AreEqual(0, inventory.GetQuantity(glock));
        }

        [Test]
        public void SaveProvider_RoundTripsThroughTheV2Sentinel()
        {
            var go = NewObject("save-unit");
            var inventory = go.AddComponent<UnitInventory>();
            var equipment = go.AddComponent<EquipmentSystem>();
            var provider = go.AddComponent<InventorySaveProvider>();
            var glock = InventoryRuntime.GetDefinition("weapon_glock");
            var shirt = InventoryRuntime.GetDefinition("clothes_chest_shirt_white");
            Assert.IsTrue(inventory.AddItem(glock, 1));
            Assert.IsTrue(inventory.AddItem(shirt, 1));
            Assert.IsTrue(equipment.Equip(EquipmentSlot.LeftHand, glock));

            var saveData = new GameSaveData();
            provider.OnSave(saveData);
            Assert.IsTrue(HasSentinel(saveData));

            inventory.ClearInventory();
            provider.OnLoad(saveData);
            Assert.AreEqual(1, inventory.GetQuantity(shirt));
            Assert.IsTrue(equipment.CoreEquipment.TryGet(EquipSlot.Primary, out var restored));
            Assert.AreEqual("weapon_glock", restored.DefId);
            Assert.AreSame(glock, equipment.GetEquippedItem(EquipmentSlot.LeftHand));
        }

        private UnitInventory NewInventory()
        {
            return NewObject("inventory").AddComponent<UnitInventory>();
        }

        private GameObject NewObject(string name)
        {
            var go = new GameObject(name);
            _objects.Add(go);
            return go;
        }

        private static ContainerRecord? FindCorpse()
        {
            foreach (var record in InventoryRuntime.Registry.All)
            {
                if (record.ContainerId.StartsWith("corpse:", StringComparison.Ordinal))
                {
                    return record;
                }
            }

            return null;
        }

        private static bool HasSentinel(GameSaveData saveData)
        {
            var entries = saveData.inventory.itemInstances;
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i].itemId == "__inventory_v2__" && !string.IsNullOrEmpty(entries[i].customDataJson))
                {
                    return true;
                }
            }

            return false;
        }

        private static List<ItemDefinition> LoadAllItemDefinitions()
        {
            var guids = AssetDatabase.FindAssets("t:ItemDefinition");
            var assets = new List<ItemDefinition>(guids.Length);
            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var asset = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
                if (asset != null) assets.Add(asset);
            }

            return assets;
        }
    }
}
