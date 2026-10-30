using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    /// Pure rules used by the Unity adapters: the legacy-slot bridge and the corpse garment
    /// planner. These run in the offline lab as well as in Unity.
    /// </summary>
    public sealed class AdapterRulesTests
    {
        [Test]
        public void LegacyMapping_MapsTheDocumentedSlotTable()
        {
            Assert.AreEqual(EquipSlot.Primary, EquipSlotMapping.FromLegacy(0, null));
            Assert.AreEqual(EquipSlot.Secondary, EquipSlotMapping.FromLegacy(1, null));
            Assert.AreEqual(EquipSlot.Helmet, EquipSlotMapping.FromLegacy(2, null));
            Assert.AreEqual(EquipSlot.Chest, EquipSlotMapping.FromLegacy(3, null));
            Assert.AreEqual(EquipSlot.Tool, EquipSlotMapping.FromLegacy(4, null));
            Assert.AreEqual(EquipSlot.None, EquipSlotMapping.FromLegacy(5, null));
            Assert.AreEqual(EquipSlot.Legs, EquipSlotMapping.FromLegacy(7, null));
            Assert.AreEqual(EquipSlot.Feet, EquipSlotMapping.FromLegacy(8, null));
            Assert.AreEqual(EquipSlot.Holster, EquipSlotMapping.FromLegacy(9, null));
        }

        [Test]
        public void LegacyBack_SplitsShouldersAndCapeByWardrobeSlot()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            Assert.AreEqual(EquipSlot.Cape,
                EquipSlotMapping.FromLegacy(6, catalog.Get(InventoryFixtures.Backpack)));
            Assert.AreEqual(EquipSlot.Shoulders,
                EquipSlotMapping.FromLegacy(6, catalog.Get(InventoryFixtures.Straps)));
        }

        [Test]
        public void LegacyRoundTrip_IsStableForRepresentableSlots()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var backpack = catalog.Get(InventoryFixtures.Backpack);
            Assert.AreEqual(0, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(0, backpack)));
            Assert.AreEqual(1, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(1, backpack)));
            Assert.AreEqual(2, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(2, backpack)));
            Assert.AreEqual(3, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(3, backpack)));
            Assert.AreEqual(4, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(4, backpack)));
            Assert.AreEqual(6, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(6, backpack)));
            Assert.AreEqual(7, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(7, backpack)));
            Assert.AreEqual(8, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(8, backpack)));
            Assert.AreEqual(9, EquipSlotMapping.ToLegacy(EquipSlotMapping.FromLegacy(9, backpack)));
            Assert.AreEqual(-1, EquipSlotMapping.ToLegacy(EquipSlot.None));
        }

        [Test]
        public void HintFor_PrefersAuthoredThenFallsBackToLegacyMeaning()
        {
            Assert.AreEqual(EquipSlotHint.Melee,
                EquipSlotMapping.HintFor(0, false, EquipSlotHint.Melee));
            Assert.AreEqual(EquipSlotHint.Garment,
                EquipSlotMapping.HintFor(0, true, EquipSlotHint.None));
            Assert.AreEqual(EquipSlotHint.Primary,
                EquipSlotMapping.HintFor(0, false, EquipSlotHint.None));
            Assert.AreEqual(EquipSlotHint.Secondary,
                EquipSlotMapping.HintFor(1, false, EquipSlotHint.None));
            Assert.AreEqual(EquipSlotHint.Holster,
                EquipSlotMapping.HintFor(9, false, EquipSlotHint.None));
            Assert.AreEqual(EquipSlotHint.Tool,
                EquipSlotMapping.HintFor(4, false, EquipSlotHint.None));
            Assert.AreEqual(EquipSlotHint.Melee,
                EquipSlotMapping.HintFor(7, false, EquipSlotHint.None));
        }

        [Test]
        public void CorpsePlanner_ResolvesRecipeBaseAndSlot()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var outfit = new List<CorpseOutfitSlot>
            {
                new("Cape", "Backpack_Recipe", "Backpack"),
                new("Shoulders", "Backpack_Straps_M_Recipe", string.Empty)
            };
            var into = new List<string>();

            CorpseLootPlanner.CopyGarmentDefIds(catalog, outfit, null, into);

            CollectionAssert.Contains(into, InventoryFixtures.Backpack);
            CollectionAssert.Contains(into, InventoryFixtures.Straps);
        }

        [Test]
        public void CorpsePlanner_SkipsItemsAlreadyCarriedAndDuplicates()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = InventoryFixtures.NewWeightBag("b", ItemOwner.None, () => 100f, ids, catalog);
            InventoryFixtures.Add(bag, InventoryFixtures.Backpack, 1);
            var already = new List<ItemInstance> { InventoryFixtures.Single(bag, InventoryFixtures.Backpack) };

            var outfit = new List<CorpseOutfitSlot>
            {
                new("Cape", "Backpack_Recipe", "Backpack"),
                new("Cape", "Backpack_Recipe", "Backpack")
            };
            var into = new List<string>();

            CorpseLootPlanner.CopyGarmentDefIds(catalog, outfit, already, into);

            CollectionAssert.DoesNotContain(into, InventoryFixtures.Backpack);
            Assert.AreEqual(0, into.Count);
        }

        [Test]
        public void StripRecipeSuffix_HandlesBothRacesAndTheNeutralForm()
        {
            Assert.AreEqual("Camo_Boots", CorpseLootPlanner.StripRecipeSuffix("Camo_Boots_M_Recipe"));
            Assert.AreEqual("Camo_Boots", CorpseLootPlanner.StripRecipeSuffix("Camo_Boots_F_Recipe"));
            Assert.AreEqual("Backpack", CorpseLootPlanner.StripRecipeSuffix("Backpack_Recipe"));
            Assert.AreEqual(string.Empty, CorpseLootPlanner.StripRecipeSuffix(null));
        }

        [Test]
        public void ContainerRegistry_All_ExposesOnlyRegisteredContainers()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var registry = new ContainerRegistry();
            var store = new ItemContainer(
                "corpse:1",
                ItemOwner.None,
                new VolumeCapacity(float.PositiveInfinity, new string[0]),
                new ItemInstanceIdAllocator(),
                catalog);

            registry.Register(new ContainerRecord(
                "corpse:1",
                ContainerKind.Corpse,
                ItemOwner.None,
                new WorldPoint(1f, 2f, 3f),
                0,
                store,
                string.Empty,
                string.Empty,
                string.Empty,
                0u));

            var ids = new List<string>();
            foreach (var record in registry.All)
            {
                ids.Add(record.ContainerId);
            }

            CollectionAssert.AreEqual(new[] { "corpse:1" }, ids);
        }
    }
}
