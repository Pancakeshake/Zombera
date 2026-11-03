// item-values.json schema: one row per id, every value positive.
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Tests.Economy
{
    public sealed class ItemValueJsonTests
    {
        private static ItemValueTable Load()
        {
            return ItemValueTable.Parse(File.ReadAllText(TestSupport.FindItemValuesJson()));
        }

        [Test]
        public void Json_ParsesWithOneHundredAndThirtyFiveUniqueIds()
        {
            var table = Load();
            var json = File.ReadAllText(TestSupport.FindItemValuesJson());
            var idTokens = Regex.Matches(json, "\"id\"\\s*:").Count;
            Assert.That(table.Count, Is.EqualTo(137));
            Assert.That(idTokens, Is.EqualTo(table.Count));
        }

        [Test]
        public void EveryItemValue_IsPositive()
        {
            var table = Load();
            for (var i = 0; i < table.Ids.Count; i++)
            {
                var item = table.Get(table.Ids[i]);
                Assert.That(item.Value, Is.GreaterThan(0.0), item.DefId);
            }
        }

        [Test]
        public void Cash_IsMaterialValueOneAndMaxStackOneMillion()
        {
            var table = Load();
            Assert.That(table.Contains(EconomyIds.CurrencyCash), Is.True);
            var cash = table.Get(EconomyIds.CurrencyCash);
            Assert.That(cash.Category, Is.EqualTo(ItemCategory.Material));
            Assert.That(cash.Value, Is.EqualTo(1.0));
            Assert.That(cash.Weight, Is.EqualTo(0.0));
            Assert.That(cash.MaxStack, Is.EqualTo(1000000));
            Assert.That(cash.IsNew, Is.True);
        }

        [TestCase("food_canned", ItemCategory.Food, 120.0, 0.4, 20)]
        [TestCase("food_water", ItemCategory.Food, 80.0, 1.0, 10)]
        [TestCase("food_energy_bar", ItemCategory.Food, 100.0, 0.1, 20)]
        [TestCase("med_bandage", ItemCategory.Medical, 200.0, 0.1, 20)]
        [TestCase("med_painkillers", ItemCategory.Medical, 500.0, 0.1, 20)]
        [TestCase("med_antibiotics", ItemCategory.Medical, 1200.0, 0.1, 10)]
        [TestCase("med_vitamins", ItemCategory.Vitamin, 300.0, 0.1, 20)]
        [TestCase("ammo_9mm", ItemCategory.Ammo, 40.0, 0.01, 500)]
        [TestCase("ammo_12_gauge", ItemCategory.Ammo, 60.0, 0.02, 100)]
        [TestCase("ammo_556", ItemCategory.Ammo, 60.0, 0.01, 500)]
        [TestCase("ammo_rocket", ItemCategory.Ammo, 3000.0, 2.6, 4)]
        [TestCase("mat_scrap_metal", ItemCategory.Material, 40.0, 0.5, 100)]
        [TestCase("mat_duct_tape", ItemCategory.Material, 160.0, 0.2, 20)]
        public void StarterConsumables_HavePlanMetadata(
            string defId,
            ItemCategory category,
            double value,
            double weight,
            int maxStack)
        {
            var item = Load().Get(defId);
            Assert.That(item.Category, Is.EqualTo(category));
            Assert.That(item.Value, Is.EqualTo(value));
            Assert.That(item.Weight, Is.EqualTo(weight).Within(1e-9));
            Assert.That(item.MaxStack, Is.EqualTo(maxStack));
            Assert.That(item.IsNew, Is.True);
        }

        [Test]
        public void ThereAreFiftySixBaseThirtyFiveNewAndFortySixCraftingRows()
        {
            var table = Load();
            var existing = 0;
            var fresh = 0;
            var crafting = 0;
            for (var i = 0; i < table.Ids.Count; i++)
            {
                var item = table.Get(table.Ids[i]);
                if (item.IsNew)
                {
                    fresh++;
                }
                else if (item.Source == "crafting")
                {
                    crafting++;
                }
                else
                {
                    existing++;
                }
            }

            Assert.That(existing, Is.EqualTo(56));
            Assert.That(fresh, Is.EqualTo(35));
            Assert.That(crafting, Is.EqualTo(46));
        }

        [TestCase("clothes_cape_backpack", 1200.0)]
        [TestCase("clothes_chest_t_shirt", 120.0)]
        [TestCase("weapon_glock", 5000.0)]
        [TestCase("weapon_lmg", 18000.0)]
        [TestCase("weapon_rocket_propelled_rifl", 24000.0)]
        public void ExistingItemValues_MatchPlanTable(string defId, double value)
        {
            Assert.That(Load().Get(defId).Value, Is.EqualTo(value));
        }

        [Test]
        public void CategoriesAreAllKnownEnumValues()
        {
            var table = Load();
            var counts = new Dictionary<ItemCategory, int>();
            for (var i = 0; i < table.Ids.Count; i++)
            {
                var category = table.Get(table.Ids[i]).Category;
                counts.TryGetValue(category, out var current);
                counts[category] = current + 1;
            }

            Assert.That(counts.ContainsKey(ItemCategory.Food), Is.True);
            Assert.That(counts.ContainsKey(ItemCategory.Vitamin), Is.True);
            Assert.That(counts.ContainsKey(ItemCategory.Medical), Is.True);
            Assert.That(counts.ContainsKey(ItemCategory.Weapon), Is.True);
            Assert.That(counts.ContainsKey(ItemCategory.Ammo), Is.True);
            Assert.That(counts.ContainsKey(ItemCategory.Material), Is.True);
            Assert.That(counts.ContainsKey(ItemCategory.Generic), Is.True);
        }
    }
}
