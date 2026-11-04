// C5 presenter tests: rows/locked hints, Medical, hidden outputs, quality previews, station picker,
// bills, per-recipe skill keys, and the Salvage/Repair previews that C6 will execute.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Core;
using Zombera.Crafting;
using Vector3 = System.Numerics.Vector3;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class CraftingTabPresenterTests
    {
        private const string ClothTag = "cloth";

        [Test]
        public void LockedHintIsCorrectForEveryDiscoveryKind()
        {
            var catalog = Parse(
                CatalogTestData.Recipe(id: "starter", displayName: "Starter"),
                CatalogTestData.Recipe(id: "book", displayName: "Book", discovery: "Book:book_metalwork"),
                CatalogTestData.Recipe(id: "teach", displayName: "Teach", discovery: "Teach:blacksmith"),
                CatalogTestData.Recipe(id: "experiment", displayName: "Experiment", discovery: "Experiment"),
                CatalogTestData.Recipe(
                    id: "level", displayName: "Level", discovery: "Level", minLevel: "25"));
            var book = new RecipeBook();
            book.LearnStarters(catalog);
            var presenter = Create(catalog, book);

            var rows = presenter.BuildRecipeRows(null, null);

            Assert.That(Find(rows, "starter").Known, Is.True);
            Assert.That(Find(rows, "book").LockedHint, Is.EqualTo("Book: book_metalwork"));
            Assert.That(Find(rows, "teach").LockedHint, Is.EqualTo("Teach: blacksmith"));
            Assert.That(Find(rows, "experiment").LockedHint, Is.EqualTo("Experiment"));
            Assert.That(Find(rows, "level").LockedHint, Is.EqualTo("Level 25"));
        }

        [Test]
        public void MedicalRowsAreTheirOwnBucket()
        {
            var catalog = Parse(
                CatalogTestData.Recipe(id: "bandage", displayName: "Bandage", category: "Medical"),
                CatalogTestData.Recipe(id: "spear", displayName: "Spear", category: "Weapons"));
            var presenter = Create(catalog, new RecipeBook());

            var medical = presenter.BuildRecipeRows(CraftCategory.Medical, null);

            Assert.That(medical.Count, Is.EqualTo(1));
            Assert.That(medical[0].RecipeId, Is.EqualTo("bandage"));
            Assert.That(medical[0].Category, Is.EqualTo(CraftCategory.Medical));
        }

        [Test]
        public void HiddenOutputRecipeIsAbsent()
        {
            var catalog = Parse(
                CatalogTestData.Recipe(id: "visible", displayName: "Visible"),
                CatalogTestData.Recipe(
                    id: "hidden", displayName: "Hidden",
                    outputs: "[{\"defId\":\"def_missing\",\"qty\":1}]"));
            var presenter = Create(
                catalog, new RecipeBook(), outputExists: defId => defId != "def_missing");

            var rows = presenter.BuildRecipeRows(null, null);

            Assert.That(Find(rows, "visible").RecipeId, Is.EqualTo("visible"));
            Assert.That(rows.Exists(row => row.RecipeId == "hidden"), Is.False);
        }

        [Test]
        public void QualityPreviewSumsToOneAndMatchesCraftRulesAtEachLevel()
        {
            var catalog = Parse(CatalogTestData.Recipe(id: "rolled", displayName: "Rolled"));
            var presenter = Create(catalog, new RecipeBook());
            var levels = new[] { 0f, 25f, 50f, 100f };

            for (var i = 0; i < levels.Length; i++)
            {
                var level = levels[i];
                var preview = presenter.BuildQualityPreviewAtLevel("rolled", level, 2, 1, 1f);
                Assert.That(preview.HasPreview, Is.True);
                Assert.That(preview.Probabilities.Length, Is.EqualTo(5));

                var sum = 0f;
                for (var tier = 0; tier < preview.Probabilities.Length; tier++)
                {
                    Assert.That(preview.Probabilities[tier], Is.GreaterThanOrEqualTo(0f));
                    sum += preview.Probabilities[tier];
                }

                Assert.That(sum, Is.EqualTo(1f).Within(1e-5f), "level " + level);

                var sampled = SampleTiers(level, 2, 1, 1f, catalog, "rolled");
                for (var tier = 0; tier < 5; tier++)
                {
                    Assert.That(
                        preview.Probabilities[tier], Is.EqualTo(sampled[tier]).Within(0.01f),
                        "level " + level + " tier " + tier);
                }
            }
        }

        [Test]
        public void QualityModeNoneHasNoPreview()
        {
            var catalog = Parse(CatalogTestData.Recipe(
                id: "fixed", displayName: "Fixed", qualityMode: "None"));
            var presenter = Create(catalog, new RecipeBook());

            var preview = presenter.BuildQualityPreview("fixed", 1, 0);

            Assert.That(preview.HasPreview, Is.False);
            Assert.That(preview.Probabilities, Is.Empty);
        }

        [Test]
        public void StationPickerOrdersByDistanceAndFiltersByTier()
        {
            var catalog = Parse(CatalogTestData.Recipe(
                id: "bench", displayName: "Bench", stationType: "workbench", stationTier: 2));
            var stations = new StationRegistry();
            stations.Register("far2", "workbench", 2, new Vector3(35f, 0f, 0f), null);
            stations.Register("near1", "workbench", 1, new Vector3(5f, 0f, 0f), null);
            stations.Register("near2", "workbench", 2, new Vector3(20f, 0f, 0f), null);
            stations.Register("forge", "forge", 3, new Vector3(10f, 0f, 0f), null);
            var presenter = Create(catalog, new RecipeBook(), stations: stations);

            var picker = presenter.BuildStationPicker("bench", Vector3.Zero);

            Assert.That(picker.Options.Count, Is.EqualTo(2));
            Assert.That(picker.Options[0].StationId, Is.EqualTo("near2"));
            Assert.That(picker.Options[0].IsDefault, Is.True);
            Assert.That(picker.Options[1].StationId, Is.EqualTo("far2"));
            Assert.That(picker.SelectedStationId, Is.EqualTo("near2"));
            Assert.That(picker.Hint, Is.Null);
        }

        [Test]
        public void StationPickerEmptyCaseSaysNeedsType()
        {
            var catalog = Parse(CatalogTestData.Recipe(
                id: "bench", displayName: "Bench", stationType: "workbench", stationTier: 2));
            var stations = new StationRegistry();
            stations.Register("near1", "workbench", 1, new Vector3(5f, 0f, 0f), null);
            var presenter = Create(catalog, new RecipeBook(), stations: stations);

            var picker = presenter.BuildStationPicker("bench", Vector3.Zero);

            Assert.That(picker.Options, Is.Empty);
            Assert.That(picker.SelectedIndex, Is.EqualTo(-1));
            Assert.That(picker.Hint, Is.EqualTo("needs workbench"));
        }

        [Test]
        public void HandRecipeHasNoStationOptions()
        {
            var catalog = Parse(CatalogTestData.Recipe(id: "hand", displayName: "Hand"));
            var presenter = Create(catalog, new RecipeBook());

            var picker = presenter.BuildStationPicker("hand", Vector3.Zero);

            Assert.That(picker.HandCraft, Is.True);
            Assert.That(picker.Options, Is.Empty);
            Assert.That(picker.Hint, Is.Null);
        }

        [Test]
        public void BillsListShowsEveryOpenBillAndDropsClosed()
        {
            var catalog = Parse(
                CatalogTestData.Recipe(id: "plank", displayName: "Plank", inputs: "[{\"defId\":\"wood\",\"qty\":1}]"),
                CatalogTestData.Recipe(id: "splint", displayName: "Splint", inputs: "[{\"defId\":\"wood\",\"qty\":1}]"));
            var ledger = new BillLedger();
            var board = new Zombera.Jobs.JobBoard();
            var bills = new CraftBillBook(catalog, ledger, new StationRegistry(), board);
            var first = bills.AddBill("plank", "", CraftBillMode.Count, 2);
            var second = bills.AddBill("splint", "", CraftBillMode.Forever, 0);
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            var presenter = Create(catalog, new RecipeBook(), bills: bills);

            var rows = presenter.BuildBillRows();

            Assert.That(rows.Count, Is.EqualTo(2));
            Assert.That(rows[0].RecipeName, Is.EqualTo("Plank"));
            Assert.That(rows[0].CancelActionId, Is.EqualTo("cancel:" + first.BillId));
            Assert.That(rows[0].StationLabel, Is.EqualTo("Hand"));
            Assert.That(rows[1].Mode, Is.EqualTo(CraftBillMode.Forever));

            first.Closed = true;
            rows = presenter.BuildBillRows();

            Assert.That(rows.Count, Is.EqualTo(1));
            Assert.That(rows[0].BillId, Is.EqualTo(second.BillId));
        }

        [Test]
        public void MechanicsRecipeShowsItsOwnSkillNameAndLevel()
        {
            var catalog = Parse(CatalogTestData.Recipe(
                id: "gear", displayName: "Gear", skillKey: "mechanics", minLevel: "10"));
            var presenter = Create(
                catalog, new RecipeBook(),
                level: key => key == "mechanics" ? 37f : 3f);

            var detail = presenter.BuildDetail("gear");

            Assert.That(detail.SkillKey, Is.EqualTo("mechanics"));
            Assert.That(detail.SkillName, Is.EqualTo("Mechanics"));
            Assert.That(detail.SkillLevel, Is.EqualTo(37f));
            Assert.That(detail.MinLevel, Is.EqualTo(10));
            Assert.That(detail.MeetsLevel, Is.True);
        }

        [Test]
        public void WorkMinutesUseTheUnitsSkillLevel()
        {
            var catalog = Parse(CatalogTestData.Recipe(
                id: "long", displayName: "Long", workMinutes: "30"));
            var slow = Create(catalog, new RecipeBook(), level: _ => 0f);
            var fast = Create(catalog, new RecipeBook(), level: _ => 100f);

            Assert.That(slow.BuildDetail("long").WorkMinutes, Is.EqualTo(30f).Within(1e-4f));
            Assert.That(fast.BuildDetail("long").WorkMinutes, Is.EqualTo(15f).Within(1e-4f));
        }

        [Test]
        public void SalvagePreviewMatchesSalvageRulesAndNeedsABagItem()
        {
            var catalog = Parse(CatalogTestData.Recipe(id: "plank", displayName: "Plank"));
            var salvage = new SalvageTable();
            salvage.AddDef("plank", SalvageLine.Create("wood", 2, 3), SalvageLine.Create("nails", 0, 1));
            var stores = new FakeCraftStores();
            stores.Seed("plank", 1, 1);
            var presenter = Create(
                catalog, new RecipeBook(), stores: stores, salvage: salvage,
                random: new FixedRandomSource(0.5f));

            var detail = presenter.BuildSalvageDetail("plank", 0.75f);

            var expectedBuffer = new SalvageYield[CraftingTabPresenter.SalvageLineLimit];
            var expected = SalvageRules.Roll(
                salvage, "plank", null, null, 0.75f, 0f, new FixedRandomSource(0.5f), null, expectedBuffer);

            Assert.That(detail.Found, Is.True);
            Assert.That(detail.Lines.Count, Is.EqualTo(expected.LineCount));
            for (var i = 0; i < expected.LineCount; i++)
            {
                Assert.That(detail.Lines[i].DefId, Is.EqualTo(expectedBuffer[i].DefId));
                Assert.That(detail.Lines[i].Qty, Is.EqualTo(expectedBuffer[i].Qty));
            }

            Assert.That(detail.TotalQuantity, Is.EqualTo(expected.TotalQuantity));
            Assert.That(detail.ActionEnabled, Is.True);
            Assert.That(detail.DisabledReason, Is.Null);
        }

        [Test]
        public void RepairPreviewMatchesRepairRulesAndNeedsAMatchingBagItem()
        {
            var catalog = Parse(CatalogTestData.Recipe(
                id: "repair_blade", displayName: "Repair Blade", category: "Misc",
                inputs: "[{\"tag\":\"blade\",\"qty\":1}]", outputs: "[]",
                extra: ",\"repairOf\":[\"blade\"]"));
            var stores = new FakeCraftStores();
            stores.Seed("weapon_katana", 1, 1, "blade");
            var presenter = Create(
                catalog, new RecipeBook(), stores: stores, level: key => key == "crafting" ? 50f : 0f);

            var detail = presenter.BuildRepairDetail("repair_blade", 0.4f, 0.8f);
            var expected = RepairRules.Apply(0.4f, 0.8f, 50f);

            Assert.That(detail.Found, Is.True);
            Assert.That(detail.ConditionAfter, Is.EqualTo(expected.Condition).Within(1e-5f));
            Assert.That(detail.MaxConditionAfter, Is.EqualTo(expected.MaxCondition).Within(1e-5f));
            Assert.That(detail.ActionEnabled, Is.True);
            Assert.That(detail.DisabledReason, Is.Null);
        }

        [Test]
        public void SubModeExecutionFollowsTheConfiguredSeams()
        {
            var salvage = new SalvageTable();
            salvage.AddDef("plank", SalvageLine.Create("wood", 1, 1));
            var repairCatalog = Parse(CatalogTestData.Recipe(
                id: "repair_blade", displayName: "Repair Blade", category: "Misc",
                inputs: "[{\"tag\":\"blade\",\"qty\":1}]", outputs: "[]",
                extra: ",\"repairOf\":[\"blade\"]"));
            var stores = new FakeCraftStores();
            stores.Seed("plank", 1, 1);
            stores.Seed("weapon_katana", 1, 1, "blade");
            var presenter = Create(repairCatalog, new RecipeBook(), stores: stores, salvage: salvage);

            var craft = presenter.BuildSubMode(CraftingSubMode.Craft);
            var salvageMode = presenter.BuildSubMode(CraftingSubMode.Salvage);
            var repair = presenter.BuildSubMode(CraftingSubMode.Repair);

            Assert.That(craft.ActionEnabled, Is.True);
            Assert.That(salvageMode.ActionEnabled, Is.True);
            Assert.That(salvageMode.DisabledReason, Is.Null);
            Assert.That(repair.ActionEnabled, Is.True);
            Assert.That(repair.DisabledReason, Is.Null);
        }

        private static float[] SampleTiers(
            float level,
            int stationTier,
            int toolTier,
            float avgInputTier,
            RecipeCatalog catalog,
            string recipeId)
        {
            const int samples = 20001;
            var counts = new float[5];
            RecipeDef recipe;
            Assert.That(catalog.TryGet(recipeId, out recipe), Is.True);
            for (var i = 0; i < samples; i++)
            {
                var noise = -0.12f + (0.24f * i / (samples - 1f));
                var score = CraftRules.QualityScore(
                    level, avgInputTier, stationTier, toolTier, recipe.MinLevel, noise);
                counts[CraftRules.TierForScore(score, level)] += 1f;
            }

            for (var tier = 0; tier < counts.Length; tier++)
            {
                counts[tier] /= samples;
            }

            return counts;
        }

        private static CraftingRecipeRowState Find(
            List<CraftingRecipeRowState> rows,
            string recipeId)
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (string.Equals(rows[i].RecipeId, recipeId, StringComparison.Ordinal))
                {
                    return rows[i];
                }
            }

            Assert.Fail("row not found: " + recipeId);
            return default;
        }

        private static RecipeCatalog Parse(params string[] recipes)
        {
            List<string> errors;
            var catalog = RecipeCatalog.Parse(CatalogTestData.Catalog(recipes), out errors);
            Assert.That(errors, Is.Empty, "test catalog must parse");
            return catalog;
        }

        private static CraftingTabPresenter Create(
            RecipeCatalog catalog,
            RecipeBook book,
            FakeCraftStores stores = null,
            StationRegistry stations = null,
            Func<string, float> level = null,
            Func<string, bool> outputExists = null,
            CraftBillBook bills = null,
            SalvageTable salvage = null,
            IRandomSource random = null,
            Func<string, int> salvageCap = null)
        {
            stores = stores ?? new FakeCraftStores();
            stores.Seed("wood", 10, 1, "wood");
            stores.Seed("cloth", 10, 1, ClothTag);
            return new CraftingTabPresenter(
                catalog,
                book,
                stations ?? new StationRegistry(),
                stores,
                null,
                level ?? (_ => 0f),
                outputExists,
                bills,
                salvage,
                random,
                salvageCap);
        }
    }
}
