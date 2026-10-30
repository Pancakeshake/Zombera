using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class EquipmentTests
    {
        [Test]
        public void Equip_Unequip_SetActiveSlot_KeepsBothEquipped_AndRaisesEvents()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(ids, catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.Sword, 1);
            InventoryFixtures.Add(bag, InventoryFixtures.Knife, 1);

            var equipment = new UnitEquipment(1, catalog);
            var equipped = 0;
            var unequipped = 0;
            var activeChanges = 0;
            equipment.OnEquipped += (_, __, ___) => equipped++;
            equipment.OnUnequipped += (_, __) => unequipped++;
            equipment.OnActiveSlotChanged += (_, __, ___) => activeChanges++;

            var sword = InventoryFixtures.Single(bag, InventoryFixtures.Sword);
            Assert.AreEqual(EquipResult.Ok, equipment.Equip(
                EquipSlot.Primary,
                sword,
                bag));
            Assert.AreEqual(0, bag.Count(InventoryFixtures.Sword));
            Assert.IsTrue(equipment.TryGet(EquipSlot.Primary, out var heldSword));
            Assert.AreSame(sword, heldSword);
            Assert.AreEqual(1, equipped);

            var knife = InventoryFixtures.Single(bag, InventoryFixtures.Knife);
            Assert.AreEqual(EquipResult.Ok, equipment.Equip(EquipSlot.Melee, knife, bag));
            Assert.AreEqual(2, equipment.Count);

            var equippedBuffer = new List<KeyValuePair<EquipSlot, ItemInstance>>();
            equipment.CopyEquipped(equippedBuffer);
            Assert.AreEqual(2, equippedBuffer.Count);
            Assert.AreEqual(1.9f, equipment.TotalWeightKg(catalog), 0.001f);

            Assert.IsTrue(equipment.SetActiveSlot(EquipSlot.Primary));
            Assert.AreEqual(EquipSlot.Primary, equipment.ActiveSlot);
            Assert.AreEqual(2, equipment.Count);
            Assert.AreEqual(1, activeChanges);
            Assert.IsTrue(equipment.TryGet(EquipSlot.Melee, out _));

            Assert.AreEqual(EquipResult.Ok, equipment.Unequip(EquipSlot.Primary, bag));
            Assert.AreEqual(1, bag.Count(InventoryFixtures.Sword));
            Assert.AreEqual(1, equipment.Count);
            Assert.AreEqual(EquipSlot.None, equipment.ActiveSlot);
            Assert.AreEqual(2, activeChanges);
            Assert.AreEqual(1, unequipped);

            Assert.AreEqual(EquipResult.Ok, equipment.Unequip(EquipSlot.Melee, bag));
            Assert.AreEqual(1, bag.Count(InventoryFixtures.Knife));
            Assert.AreEqual(0, equipment.Count);
            Assert.AreEqual(2, unequipped);
        }

        [Test]
        public void Equip_RejectsWrongHintBusyNotInBagAndFullBag()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(ids, catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.Knife, 1);
            InventoryFixtures.Add(bag, InventoryFixtures.Sword, 1);
            InventoryFixtures.Add(bag, InventoryFixtures.Sword, 1);

            var equipment = new UnitEquipment(2, catalog);
            var knife = InventoryFixtures.Single(bag, InventoryFixtures.Knife);
            Assert.AreEqual(EquipResult.WrongSlotHint, equipment.Equip(
                EquipSlot.Primary,
                knife,
                bag));
            Assert.AreEqual(1, bag.Count(InventoryFixtures.Knife));

            var firstSword = InventoryFixtures.Single(bag, InventoryFixtures.Sword);
            Assert.AreEqual(EquipResult.Ok, equipment.Equip(
                EquipSlot.Primary,
                firstSword,
                bag));
            Assert.AreEqual(EquipResult.SlotBusy, equipment.Equip(
                EquipSlot.Primary,
                firstSword,
                bag));

            var orphanEquipment = new UnitEquipment(3, catalog);
            var orphan = new ItemFactory(catalog, ids).Create(InventoryFixtures.Sword);
            Assert.AreEqual(EquipResult.NotInBag, orphanEquipment.Equip(
                EquipSlot.Primary,
                orphan,
                bag));

            var fullBag = InventoryFixtures.NewWeightBag(
                "full",
                ItemOwner.Player,
                () => 100f,
                new ItemInstanceIdAllocator(),
                catalog);
            InventoryFixtures.Add(fullBag, InventoryFixtures.Sword, 1);
            var fullEquipment = new UnitEquipment(4, catalog);
            var fullSword = InventoryFixtures.Single(fullBag, InventoryFixtures.Sword);
            Assert.AreEqual(EquipResult.Ok, fullEquipment.Equip(
                EquipSlot.Primary,
                fullSword,
                fullBag));
            var tight = InventoryFixtures.NewWeightBag(
                "tight",
                ItemOwner.Player,
                () => 0f,
                new ItemInstanceIdAllocator(),
                catalog);
            Assert.AreEqual(EquipResult.BagRejected, fullEquipment.Unequip(
                EquipSlot.Primary,
                tight));
            Assert.AreEqual(1, fullEquipment.Count);
        }

        [Test]
        public void Equip_WeaponSlot_NoneHint_IsPermissive()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(ids, catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.HeavyPlate, 1);
            var equipment = new UnitEquipment(8, catalog);
            var item = InventoryFixtures.Single(bag, InventoryFixtures.HeavyPlate);

            Assert.AreEqual(EquipResult.Ok, equipment.Equip(EquipSlot.Primary, item, bag));
            Assert.AreEqual(0, bag.Count(InventoryFixtures.HeavyPlate));
        }

        [Test]
        public void Equip_DeniesBackpackWithStraps_BothDirections()
        {
            Assert.Greater(EquipRules.BakedDenyList.Count, 0);

            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(ids, catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.Backpack, 1);
            InventoryFixtures.Add(bag, InventoryFixtures.Straps, 1);

            var equipment = new UnitEquipment(5, catalog);
            var backpack = InventoryFixtures.Single(bag, InventoryFixtures.Backpack);
            Assert.AreEqual(EquipResult.Ok, equipment.Equip(
                EquipSlot.Cape,
                backpack,
                bag));
            var straps = InventoryFixtures.Single(bag, InventoryFixtures.Straps);
            Assert.AreEqual(EquipResult.DeniedByRule, equipment.Equip(
                EquipSlot.Shoulders,
                straps,
                bag));
            Assert.AreEqual(1, equipment.Count);
            Assert.AreEqual(1, bag.Count(InventoryFixtures.Straps));

            var reverseBag = Bag(new ItemInstanceIdAllocator(), catalog);
            InventoryFixtures.Add(reverseBag, InventoryFixtures.Backpack, 1);
            InventoryFixtures.Add(reverseBag, InventoryFixtures.Straps, 1);
            var reverse = new UnitEquipment(6, catalog);
            var reverseStraps = InventoryFixtures.Single(
                reverseBag,
                InventoryFixtures.Straps);
            Assert.AreEqual(EquipResult.Ok, reverse.Equip(
                EquipSlot.Shoulders,
                reverseStraps,
                reverseBag));
            var reverseBackpack = InventoryFixtures.Single(
                reverseBag,
                InventoryFixtures.Backpack);
            Assert.AreEqual(EquipResult.DeniedByRule, reverse.Equip(
                EquipSlot.Cape,
                reverseBackpack,
                reverseBag));
        }

        [Test]
        public void Equip_WithoutCatalogCtor_UsesBagCatalogForHints()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = Bag(ids, catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.Knife, 1);
            InventoryFixtures.Add(bag, InventoryFixtures.Sword, 1);

            var equipment = new UnitEquipment(7);
            var knife = InventoryFixtures.Single(bag, InventoryFixtures.Knife);
            Assert.AreEqual(EquipResult.WrongSlotHint, equipment.Equip(
                EquipSlot.Primary,
                knife,
                bag));

            var sword = InventoryFixtures.Single(bag, InventoryFixtures.Sword);
            Assert.AreEqual(EquipResult.Ok, equipment.Equip(
                EquipSlot.Primary,
                sword,
                bag));
            Assert.AreEqual(1, equipment.Count);
            Assert.AreEqual(1, bag.Count(InventoryFixtures.Knife));
        }

        private static ItemContainer Bag(
            ItemInstanceIdAllocator ids,
            ItemCatalog catalog)
        {
            return InventoryFixtures.NewWeightBag(
                "bag",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);
        }
    }
}
