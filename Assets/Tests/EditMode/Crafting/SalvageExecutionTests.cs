// C6 item-salvage proof: the table roll destroys the chosen instance, yields match SalvageRules and the
// XP is 50% of the equivalent craft. Also covers the shipped-table JSON loader and the per-line cap.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class SalvageExecutionTests
    {
        private const string BatRecipe =
            "{\"id\":\"weapon_spiked_bat\",\"displayName\":\"Spiked Bat\",\"category\":\"Weapons\"," +
            "\"inputs\":[{\"tag\":\"wood\",\"qty\":3},{\"tag\":\"nails\",\"qty\":6}]," +
            "\"tools\":[],\"station\":{\"typeId\":\"none\",\"minTier\":1}," +
            "\"workMinutes\":30,\"minLevel\":0,\"outputs\":[{\"defId\":\"weapon_spiked_bat\",\"qty\":1}]," +
            "\"qualityMode\":\"None\",\"discovery\":\"Starter\"}";

        [Test]
        public void SalvageDestroysTheInstanceAndAddsTheRolledYield()
        {
            var table = new SalvageTable();
            table.AddDef(
                "weapon_spiked_bat",
                SalvageLine.Create("mat_wood", 1, 1),
                SalvageLine.Create("mat_nails", 2, 2));

            var stores = new FakeItemInstanceStores();
            var item = stores.Seed("weapon_spiked_bat", 1, 1, 1f, 1f);
            var buffer = new SalvageYield[8];

            SalvageOutcome outcome;
            Assert.That(SalvageExecutor.TryExecute(
                stores, stores, table, item.Id, null, null, 1f, new FixedRandomSource(0f),
                null, buffer, out outcome), Is.True);

            Assert.That(stores.Contains(item.Id), Is.False, "the salvaged item is destroyed");
            Assert.That(stores.Count("mat_wood"), Is.EqualTo(1));
            Assert.That(stores.Count("mat_nails"), Is.EqualTo(1));
            Assert.That(outcome.TotalQuantity, Is.EqualTo(2));
            Assert.That(outcome.LineCount, Is.EqualTo(2));
        }

        [Test]
        public void SalvageXpIsHalfTheEquivalentCraft()
        {
            var catalog = Parse(BatRecipe);
            RecipeDef recipe;
            Assert.That(catalog.TryGet("weapon_spiked_bat", out recipe), Is.True);

            var expected = 0.5f * CraftRules.XpForCraft(recipe, 25f, 1f);
            Assert.That(CraftingSalvage.XpForSalvage(catalog, "weapon_spiked_bat", 25f),
                Is.EqualTo(expected).Within(1e-5f));
            Assert.That(CraftingSalvage.XpForSalvage(catalog, "unknown", 25f), Is.EqualTo(0f));
        }

        [Test]
        public void YieldIsCappedByTheSourceRecipeInputRequirement()
        {
            var table = new SalvageTable();
            table.AddDef("weapon_spiked_bat", SalvageLine.Create("mat_wood", 9, 9));
            var buffer = new SalvageYield[4];

            var result = SalvageRules.Roll(
                table, "weapon_spiked_bat", null, null, 1f, 100f, new FixedRandomSource(0f),
                defId => defId == "mat_wood" ? 3 : 0, buffer);

            Assert.That(result.TotalQuantity, Is.EqualTo(3));
        }

        [Test]
        public void ShippedTableJsonParsesDefTagAndRoleSections()
        {
            const string json =
                "{\"version\":1,\"byDefId\":[{\"defId\":\"mat_rope\",\"lines\":[{\"defId\":\"mat_cloth\",\"min\":1,\"max\":2}]}]," +
                "\"byTag\":[{\"tag\":\"garment\",\"lines\":[{\"defId\":\"mat_cloth\",\"min\":1,\"max\":1}]}]," +
                "\"byRole\":[{\"role\":\"Seating\",\"workMinutes\":20,\"noiseRadius\":12,\"tools\":[\"tool_hammer\"]," +
                "\"lines\":[{\"defId\":\"mat_wood\",\"min\":1,\"max\":2}]}]}";

            List<string> errors;
            var table = SalvageTable.Parse(json, out errors);

            Assert.That(errors, Is.Empty, string.Join("\n", errors));
            Assert.That(table.DefEntryCount, Is.EqualTo(1));
            Assert.That(table.TagEntryCount, Is.EqualTo(1));
            Assert.That(table.RoleEntryCount, Is.EqualTo(1));

            List<SalvageLine> lines;
            Assert.That(table.TryResolve("mat_rope", null, null, out _, out lines), Is.True);
            Assert.That(lines[0].OutputDefId, Is.EqualTo("mat_cloth"));
            Assert.That(table.TryResolve("nope", null, "Seating", out _, out lines), Is.True);
            Assert.That(lines[0].Max, Is.EqualTo(2));
        }

        private static RecipeCatalog Parse(params string[] recipes)
        {
            List<string> errors;
            var catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(recipes), out errors);
            Assert.That(errors, Is.Empty, string.Join("\n", errors));
            return catalog;
        }
    }
}
