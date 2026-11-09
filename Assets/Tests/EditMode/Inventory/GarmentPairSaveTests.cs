using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    /// In-memory EditMode coverage for garment-pair canonical ids, save restore and v1 migration.
    /// Nothing here touches files, PlayerPrefs or the Saves folder.
    /// </summary>
    public sealed class GarmentPairSaveTests
    {
        private const string MaleId = "clothes_helmet_camo_hat_m";
        private const string FemaleId = "clothes_helmet_camo_hat_f";
        private const string UnsuffixedId = "clothes_helmet_camo_hat";
        private const string ControlId = "clothes_shoulders_backpack";
        private const string ContainerId = "fixture-container";

        private readonly List<UnityEngine.Object> _objects = new();
        private ItemDefinition _male;
        private ItemDefinition _female;
        private ItemDefinition _unsuffixed;
        private ItemDefinition _control;
        private ItemCatalog _catalog;

        [SetUp]
        public void SetUp()
        {
            InventoryRuntime.ResetForTests();

            _male = NewItem(MaleId, "Camo_Hat_M");
            _female = NewItem(FemaleId, "Camo_Hat_F");
            _unsuffixed = NewItem(UnsuffixedId, "Camo_Hat");
            _control = NewItem(ControlId, "Backpack");
            _catalog = ItemCatalogProvider.Build(
                new[] { _male, _female, _unsuffixed, _control }, out _);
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
        public void Build_HidesAliases_AndResolvesThemToTheMaleDef()
        {
            Assert.AreEqual(2, _catalog.Count);

            Assert.IsTrue(_catalog.TryGet(FemaleId, out var female));
            Assert.AreEqual(MaleId, female.Id);
            Assert.IsTrue(_catalog.TryGet(UnsuffixedId, out var unsuffixed));
            Assert.AreEqual(MaleId, unsuffixed.Id);
            Assert.IsTrue(_catalog.TryGet(ControlId, out var control));
            Assert.AreEqual(ControlId, control.Id);
        }

        [Test]
        public void ApplyRestore_CanonicalizesOldIds_AndKeepsEveryInstance()
        {
            var data = SaveWithRows();
            var registry = new ContainerRegistry();
            var context = new InventoryRestoreContext(
                _catalog, new ItemInstanceIdAllocator(), registry);

            var restored = InventorySaveRestore.Apply(data, context);

            // Four saved rows (the female row is the stack of two) and five item quantities.
            Assert.AreEqual(4, restored);
            Assert.AreEqual(0, context.SkippedItems);
            Assert.IsTrue(registry.TryGet(ContainerId, out var record));
            var container = record.Store as ItemContainer;
            Assert.IsNotNull(container);

            var maleQuantity = 0;
            var controlQuantity = 0;
            var totalQuantity = 0;
            for (var i = 0; i < container.Contents.Count; i++)
            {
                var instance = container.Contents[i];
                totalQuantity += instance.Quantity;
                if (instance.DefId == MaleId) maleQuantity += instance.Quantity;
                else if (instance.DefId == ControlId) controlQuantity += instance.Quantity;
                else Assert.Fail("Unexpected def id after restore: " + instance.DefId);
            }

            Assert.AreEqual(5, totalQuantity);
            Assert.AreEqual(4, maleQuantity);
            Assert.AreEqual(1, controlQuantity);
            Assert.AreEqual(2, container.Contents.Count);
        }

        [Test]
        public void FromV1_CanonicalizesOldIds_WithoutSkippingRows()
        {
            var legacy = new InventorySaveDataV1
            {
                itemIds = new List<string> { FemaleId, UnsuffixedId, MaleId, ControlId },
                quantities = new List<int> { 2, 1, 1, 1 }
            };

            var migrated = InventorySaveMigration.FromV1(
                "fixture-unit", legacy, null, _catalog, new ItemInstanceIdAllocator(), out var skipped);

            Assert.AreEqual(0, skipped);
            Assert.AreEqual(4, migrated.bag.Length);

            var maleQuantity = 0;
            var controlQuantity = 0;
            for (var i = 0; i < migrated.bag.Length; i++)
            {
                var row = migrated.bag[i];
                if (row.defId == MaleId) maleQuantity += row.qty;
                else if (row.defId == ControlId) controlQuantity += row.qty;
                else Assert.Fail("Unexpected def id after migration: " + row.defId);
            }

            Assert.AreEqual(4, maleQuantity);
            Assert.AreEqual(1, controlQuantity);
        }

        [Test]
        public void ItemDisplayNames_CleansGarments_AndFallsBackToTheId()
        {
            Assert.AreEqual("Camo Hat", ItemDisplayNames.For(_male));

            var emptyName = NewItem("clothes_helmet_camo_hat", string.Empty);
            Assert.AreEqual("Clothes Helmet Camo Hat", ItemDisplayNames.For(emptyName));

            var nonGarment = NewItem("ammo_rifle", "Rifle Ammo");
            Assert.AreEqual("Rifle Ammo", ItemDisplayNames.For(nonGarment));
            Assert.AreEqual(null, ItemDisplayNames.For(null));
        }

        private InventorySaveDataV2 SaveWithRows()
        {
            return new InventorySaveDataV2
            {
                nextInstanceId = 106L,
                containers = new[]
                {
                    new ContainerSaveData
                    {
                        containerId = ContainerId,
                        items = new[]
                        {
                            Row(101L, FemaleId, 2),
                            Row(102L, UnsuffixedId, 1),
                            Row(103L, MaleId, 1),
                            Row(104L, ControlId, 1)
                        }
                    }
                }
            };
        }

        private static ItemInstanceSaveDataV2 Row(long id, string defId, int quantity)
        {
            return new ItemInstanceSaveDataV2
            {
                id = id,
                defId = defId,
                qty = quantity,
                condition = 1f,
                maxCondition = 1f
            };
        }

        private ItemDefinition NewItem(string itemId, string displayName)
        {
            var item = ScriptableObject.CreateInstance<ItemDefinition>();
            item.itemId = itemId;
            item.displayName = displayName;
            item.stackable = true;
            item.maxStack = 99;
            _objects.Add(item);
            return item;
        }
    }
}
