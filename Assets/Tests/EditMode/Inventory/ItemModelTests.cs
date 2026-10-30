using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class ItemModelTests
    {
        [Test]
        public void Catalog_Validate_IsClean_NoDuplicates_AllCategories()
        {
            var catalog = InventoryFixtures.BuildCatalog();

            Assert.AreEqual(0, catalog.Validate().Count);
            Assert.GreaterOrEqual(catalog.Count, 12);

            var ordinal = new HashSet<string>(StringComparer.Ordinal);
            var ignoreCase = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var def in catalog.All)
            {
                Assert.IsTrue(ordinal.Add(def.Id), "duplicate ordinal id: " + def.Id);
                Assert.IsTrue(ignoreCase.Add(def.Id), "duplicate case-insensitive id: " + def.Id);
            }

            foreach (ItemCategory category in Enum.GetValues(typeof(ItemCategory)))
            {
                Assert.IsTrue(HasCategory(catalog, category), "missing category: " + category);
            }

            Assert.Greater(catalog.ByTag("material").Count, 0);
            Assert.AreSame(catalog.ByTag("material"), catalog.ByTag("material"));
            Assert.Throws<KeyNotFoundException>(() => catalog.Get("does_not_exist"));
        }

        [Test]
        public void Catalog_Add_ExactDuplicate_Throws_And_CaseOnlyScanDetects()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var duplicate = catalog.Get(InventoryFixtures.Generic);
            Assert.Throws<InvalidOperationException>(() => catalog.Add(duplicate));

            var caseCatalog = new ItemCatalog(new[]
            {
                Def("Thing", ItemCategory.Generic),
                Def("thing", ItemCategory.Generic)
            });
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var foundDuplicate = false;
            foreach (var def in caseCatalog.All)
            {
                if (!seen.Add(def.Id))
                {
                    foundDuplicate = true;
                }
            }

            Assert.IsTrue(foundDuplicate);
        }

        [Test]
        public void Catalog_Validate_ReportsBadDefs()
        {
            var catalog = new ItemCatalog(new[]
            {
                Def(string.Empty, ItemCategory.Generic),
                new ItemDef(
                    "bad_stack",
                    "bad_stack",
                    ItemCategory.Generic,
                    new[] { "ok", string.Empty },
                    1f,
                    1f,
                    true,
                    1,
                    0,
                    0,
                    0,
                    "Nope",
                    string.Empty,
                    0f,
                    EquipSlotHint.None)
            });

            var problems = catalog.Validate();
            Assert.GreaterOrEqual(problems.Count, 4);
        }

        [Test]
        public void StackKey_MergesOnDefQualityAndStolen_CashAlwaysCleanAndMerged()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var bag = InventoryFixtures.NewWeightBag(
                "bag",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);

            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 3);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 2, ItemQuality.Good);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 2, ItemQuality.Common, 42L);
            InventoryFixtures.Add(bag, InventoryFixtures.Bandage, 1);

            Assert.AreEqual(4, bag.Count(InventoryFixtures.Key(InventoryFixtures.Bandage)));
            Assert.AreEqual(2, bag.Count(InventoryFixtures.Key(
                InventoryFixtures.Bandage,
                ItemQuality.Good)));
            Assert.AreEqual(2, bag.Count(InventoryFixtures.Key(
                InventoryFixtures.Bandage,
                ItemQuality.Common,
                42L)));
            Assert.AreEqual(0, bag.Count(InventoryFixtures.Key(
                InventoryFixtures.Bandage,
                ItemQuality.Good,
                42L)));
            Assert.AreEqual(3, bag.Contents.Count);

            InventoryFixtures.Add(bag, InventoryFixtures.Cash, 5, ItemQuality.Common, 99L);
            InventoryFixtures.Add(bag, InventoryFixtures.Cash, 5, ItemQuality.Common, 123L);

            Assert.AreEqual(10, bag.Count(InventoryFixtures.Cash));
            Assert.AreEqual(0, bag.CountStolen(InventoryFixtures.Cash));
            var cash = InventoryFixtures.Single(bag, InventoryFixtures.Cash);
            Assert.AreEqual(10, cash.Quantity);
            Assert.AreEqual(0L, cash.StolenFromOwnerKey);
        }

        [Test]
        public void IdAllocator_Monotonic_ObserveNeverRewinds_CloneAllocates()
        {
            var ids = new ItemInstanceIdAllocator(10);
            Assert.AreEqual(10L, ids.NextId);
            Assert.AreEqual(10L, ids.Allocate());
            Assert.AreEqual(11L, ids.NextId);

            ids.Observe(50L);
            Assert.AreEqual(51L, ids.NextId);
            ids.Observe(20L);
            Assert.AreEqual(51L, ids.NextId);

            var catalog = InventoryFixtures.BuildCatalog();
            var factory = new ItemFactory(catalog, ids);
            var item = factory.Create(InventoryFixtures.Bandage, 3, ItemQuality.Good);
            var clone = item.CloneWithNewId(ids);

            Assert.AreNotEqual(item.InstanceId, clone.InstanceId);
            Assert.AreEqual(item.Quantity, clone.Quantity);
            Assert.AreEqual(item.Quality, clone.Quality);
            Assert.Greater(clone.InstanceId, item.InstanceId);

            var journal = item.CloneForJournal();
            Assert.AreEqual(item.InstanceId, journal.InstanceId);
            Assert.AreEqual(item.Quantity, journal.Quantity);

            var stolen = factory.CreateStack(
                InventoryFixtures.Bandage,
                4,
                ItemQuality.Good,
                777L);
            Assert.AreEqual(4, stolen.Quantity);
            Assert.AreEqual(ItemQuality.Good, stolen.Quality);
            Assert.AreEqual(777L, stolen.StolenFromOwnerKey);
            var cash = factory.CreateStack(
                InventoryFixtures.Cash,
                10,
                ItemQuality.Common,
                999L);
            Assert.AreEqual(10, cash.Quantity);
            Assert.AreEqual(0L, cash.StolenFromOwnerKey);

            var restored = new ItemInstanceIdAllocator();
            restored.Observe(item.InstanceId);
            restored.Observe(clone.InstanceId);
            Assert.Greater(restored.NextId, clone.InstanceId);
        }

        [Test]
        public void Durability_120UseBlade_WearsToOneNineteenAndBreaksOnce()
        {
            var catalog = InventoryFixtures.BuildCatalog();
            var ids = new ItemInstanceIdAllocator();
            var factory = new ItemFactory(catalog, ids);
            var bag = InventoryFixtures.NewWeightBag(
                "bag",
                ItemOwner.Player,
                () => 100f,
                ids,
                catalog);
            var instance = factory.Create(InventoryFixtures.Blade120);
            Assert.IsTrue(bag.TryAdd(instance, out var stored));

            var brokenCount = 0;
            Action<ItemInstance> handler = _ => brokenCount++;
            ItemDurability.ItemBroken += handler;
            try
            {
                var first = ItemDurability.ApplyWear(
                    stored,
                    catalog.Get(InventoryFixtures.Blade120),
                    1);
                Assert.IsTrue(first.Applied);
                Assert.IsFalse(first.Broke);
                Assert.AreEqual(119f / 120f, first.Condition, 0.0001f);

                var second = ItemDurability.ApplyWear(
                    stored,
                    catalog.Get(InventoryFixtures.Blade120),
                    119);
                Assert.IsTrue(second.Broke);
                Assert.AreEqual(0f, second.Condition, 0.0001f);
                Assert.AreEqual(1, brokenCount);
                Assert.AreEqual(1, bag.Contents.Count);

                var third = ItemDurability.ApplyWear(
                    stored,
                    catalog.Get(InventoryFixtures.Blade120),
                    1);
                Assert.IsFalse(third.Broke);
                Assert.AreEqual(0f, third.Condition, 0.0001f);
                Assert.AreEqual(1, brokenCount);
                Assert.AreEqual(1, bag.Contents.Count);
            }
            finally
            {
                ItemDurability.ItemBroken -= handler;
            }
        }

        private static bool HasCategory(ItemCatalog catalog, ItemCategory category)
        {
            foreach (var def in catalog.All)
            {
                if (def.Category == category)
                {
                    return true;
                }
            }

            return false;
        }

        private static ItemDef Def(string id, ItemCategory category)
        {
            return new ItemDef(
                id,
                id,
                category,
                Array.Empty<string>(),
                1f,
                1f,
                true,
                10,
                0,
                0,
                1,
                string.Empty,
                string.Empty,
                0f,
                EquipSlotHint.None);
        }
    }
}
