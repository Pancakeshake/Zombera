// C3 legacy queue import: Queued/Active become Count bills, finished rows are dropped, unknown ids
// are reported (never thrown) and the mapped bandage id only survives when recipes.json has it.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class LegacyQueueImportTests
    {
        [Test]
        public void Import_QueuedAndActiveBecomeCountBills_FinishedAndUnknownDropped()
        {
            var catalog = ParseCatalog();
            var rows = new List<LegacyQueueRow>
            {
                Row("recipe_bandage", 2, LegacyQueueImport.QueuedStatus),
                Row("weapon_spear", 1, LegacyQueueImport.ActiveStatus),
                Row("recipe_bandage", 0, LegacyQueueImport.QueuedStatus), // malformed; nothing owed
                Row("recipe_bandage", 1, 5), // Cancelled
                Row("weapon_spear", 1, 3), // Complete
                Row("recipe_sledgehammer", 3, LegacyQueueImport.QueuedStatus),
                Row("weapon_spear", 1, 4) // Failed
            };

            var result = LegacyQueueImport.Import(rows, catalog, 12.5f, -7.5f);

            Assert.That(result.UnknownRecipeIds, Is.EqualTo(new[] { "recipe_sledgehammer" }));
            Assert.That(result.State.bills.Bills, Has.Count.EqualTo(2));
            Assert.That(result.State.nextOwnerId, Is.EqualTo(3L));

            var bandage = result.State.bills.Bills[0];
            Assert.That(bandage.RecipeId, Is.EqualTo("med_bandage"), "recipe_bandage maps only to the real bandage row");
            Assert.That(bandage.Count, Is.EqualTo(2));
            Assert.That(bandage.Done, Is.Zero);
            Assert.That(bandage.ProgressMinutes, Is.Zero);
            Assert.That(bandage.Mode, Is.EqualTo(CraftBillMode.Count));
            Assert.That(bandage.StationId, Is.Empty, "legacy rows import as hand crafts");
            Assert.That(bandage.JobType, Is.EqualTo("craft"));
            Assert.That(bandage.PositionX, Is.EqualTo(12.5f));
            Assert.That(bandage.PositionZ, Is.EqualTo(-7.5f));

            var spear = result.State.bills.Bills[1];
            Assert.That(spear.RecipeId, Is.EqualTo("weapon_spear"));
            Assert.That(spear.Count, Is.EqualTo(1));
            Assert.That(result.State.knownRecipes, Does.Contain("med_bandage"));
            Assert.That(result.State.knownRecipes, Does.Contain("weapon_spear"),
                "an imported non-starter bill keeps its recipe known");
        }

        [Test]
        public void ResolveRecipeId_ReturnsNullWhenNoReplacementExists()
        {
            var catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(
                CatalogTestData.Recipe(id: "med_bandage")), out _);

            Assert.That(LegacyQueueImport.ResolveRecipeId("recipe_bandage", catalog), Is.EqualTo("med_bandage"));
            Assert.That(LegacyQueueImport.ResolveRecipeId("recipe_sledgehammer", catalog), Is.Null);
            Assert.That(LegacyQueueImport.ResolveRecipeId("nothing_here", catalog), Is.Null);
        }

        private static LegacyQueueRow Row(string recipeId, int quantity, int status)
        {
            return new LegacyQueueRow
            {
                RecipeId = recipeId,
                QuantityRemaining = quantity,
                Status = status
            };
        }

        private static RecipeCatalog ParseCatalog()
        {
            var catalog = RecipeCatalog.Parse(
                CatalogTestData.Catalog(
                    CatalogTestData.Recipe(id: "med_bandage", displayName: "Bandage", category: "Medical"),
                    CatalogTestData.Recipe(
                        id: "weapon_spear",
                        displayName: "Spear",
                        category: "Weapons",
                        inputs: "[{\"defId\":\"wood\",\"qty\":1}]",
                        outputs: "[{\"defId\":\"weapon_spear\",\"qty\":1}]",
                        qualityMode: "None",
                        discovery: "Book: spear_book")),
                out var errors);
            Assert.That(errors, Is.Empty, "legacy test catalog must parse");
            return catalog;
        }
    }
}
