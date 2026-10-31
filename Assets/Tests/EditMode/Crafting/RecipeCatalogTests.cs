// PLAN.md §4: catalog parse, every required validation error, and the Money Trade export shape.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class RecipeCatalogTests
    {
        private static RecipeCatalog ParseOne(string recipe, out List<string> errors)
        {
            return RecipeCatalog.Parse(CatalogTestData.Catalog(recipe), out errors);
        }

        private static string FullRecipe()
        {
            return CatalogTestData.Recipe(
                id: "weapon_machete",
                displayName: "Machete",
                category: "Weapons",
                inputs: "[{\"tag\":\"scrap\",\"qty\":5},{\"defId\":\"mat_duct_tape\",\"qty\":1}]",
                tools: "[{\"tag\":\"tool_hammer\",\"minTier\":1}]",
                stationType: "forge",
                stationTier: 2,
                workMinutes: "50",
                minLevel: "10",
                outputs: "[{\"defId\":\"weapon_machete\",\"qty\":1}]",
                qualityMode: "Rolled",
                discovery: "Book:book_metalwork",
                extra: ",\"xpBase\":7.5,\"noiseRadius\":6");
        }

        [Test]
        public void ParsesAValidRecipeCompletely()
        {
            List<string> errors;
            var catalog = ParseOne(FullRecipe(), out errors);
            Assert.That(errors, Is.Empty);
            Assert.That(catalog.Count, Is.EqualTo(1));

            RecipeDef recipe;
            Assert.That(catalog.TryGet("weapon_machete", out recipe), Is.True);
            Assert.That(recipe.DisplayName, Is.EqualTo("Machete"));
            Assert.That(recipe.Category, Is.EqualTo(CraftCategory.Weapons));
            Assert.That(recipe.Inputs.Count, Is.EqualTo(2));
            Assert.That(recipe.Inputs[0].Tag, Is.EqualTo("scrap"));
            Assert.That(recipe.Inputs[0].Qty, Is.EqualTo(5));
            Assert.That(recipe.Inputs[1].DefId, Is.EqualTo("mat_duct_tape"));
            Assert.That(recipe.Tools.Count, Is.EqualTo(1));
            Assert.That(recipe.Tools[0].MinTier, Is.EqualTo(1));
            Assert.That(recipe.Station.TypeId, Is.EqualTo(StationTypes.Forge));
            Assert.That(recipe.Station.MinTier, Is.EqualTo(2));
            Assert.That(recipe.WorkMinutes, Is.EqualTo(50f).Within(1e-4f));
            Assert.That(recipe.MinLevel, Is.EqualTo(10));
            Assert.That(recipe.Outputs[0].DefId, Is.EqualTo("weapon_machete"));
            Assert.That(recipe.QualityMode, Is.EqualTo(QualityMode.Rolled));
            Assert.That(recipe.XpBase, Is.EqualTo(7.5f).Within(1e-4f));
            Assert.That(recipe.NoiseRadius, Is.EqualTo(6f).Within(1e-4f));
            Assert.That(recipe.Discovery.Kind, Is.EqualTo(DiscoveryKind.Book));
            Assert.That(recipe.Discovery.Arg, Is.EqualTo("book_metalwork"));
            Assert.That(recipe.JobType, Is.EqualTo("craft"));
            Assert.That(recipe.SkillKey, Is.EqualTo("crafting"), "absent skillKey keeps the old default");
        }

        [Test]
        public void ExplicitSkillKeyParses()
        {
            List<string> errors;
            var catalog = ParseOne(CatalogTestData.Recipe(skillKey: "mechanics"), out errors);
            Assert.That(errors, Is.Empty);
            RecipeDef recipe;
            catalog.TryGet("recipe_bandage", out recipe);
            Assert.That(recipe.SkillKey, Is.EqualTo("mechanics"));
        }

        [Test]
        public void EmptySkillKeyIsRejected()
        {
            AssertError(CatalogTestData.Recipe(skillKey: ""), "empty");
        }

        [Test]
        public void NonLowercaseSkillKeyIsRejected()
        {
            AssertError(CatalogTestData.Recipe(skillKey: "Mechanics"), "lowercase");
        }

        [Test]
        public void CookingStationsProduceCookJobs()
        {
            List<string> errors;
            var catalog = ParseOne(
                CatalogTestData.Recipe(stationType: StationTypes.Campfire, discovery: "Starter"),
                out errors);
            RecipeDef recipe;
            catalog.TryGet("recipe_bandage", out recipe);
            Assert.That(errors, Is.Empty);
            Assert.That(recipe.JobType, Is.EqualTo("cook"));
        }

        [Test]
        public void RepairRowsMayHaveNoOutputs()
        {
            List<string> errors;
            var catalog = ParseOne(
                CatalogTestData.Recipe(
                    id: "repair_blunt",
                    category: "Misc",
                    outputs: "[]",
                    qualityMode: "None",
                    extra: ",\"repairOf\":\"blunt|improvised\""),
                out errors);

            RecipeDef recipe;
            catalog.TryGet("repair_blunt", out recipe);
            Assert.That(errors, Is.Empty);
            Assert.That(recipe.IsRepair, Is.True);
            Assert.That(recipe.RepairOf, Is.EquivalentTo(new[] { "blunt", "improvised" }));
        }

        [Test]
        public void DuplicateIdIsRejected()
        {
            List<string> errors;
            var json = CatalogTestData.Catalog(
                CatalogTestData.Recipe(id: "dup"),
                CatalogTestData.Recipe(id: "dup"));
            var catalog = RecipeCatalog.Parse(json, out errors);
            Assert.That(catalog.Count, Is.EqualTo(1));
            Assert.That(HasError(errors, "duplicate"), Is.True);
        }

        [Test]
        public void EmptyInputsAreRejected()
        {
            AssertError(CatalogTestData.Recipe(inputs: "[]"), "inputs");
        }

        [Test]
        public void EmptyOutputsAreRejectedForNormalRecipes()
        {
            AssertError(CatalogTestData.Recipe(outputs: "[]"), "outputs");
        }

        [Test]
        public void BothDefAndTagAreRejected()
        {
            AssertError(CatalogTestData.Recipe(inputs: "[{\"defId\":\"a\",\"tag\":\"b\",\"qty\":1}]"), "both");
        }

        [Test]
        public void NeitherDefNorTagIsRejected()
        {
            AssertError(CatalogTestData.Recipe(inputs: "[{\"qty\":1}]"), "neither");
        }

        [Test]
        public void NonPositiveInputQtyIsRejected()
        {
            AssertError(CatalogTestData.Recipe(inputs: "[{\"tag\":\"cloth\",\"qty\":0}]"), "qty");
        }

        [Test]
        public void NonPositiveOutputQtyIsRejected()
        {
            AssertError(CatalogTestData.Recipe(outputs: "[{\"defId\":\"med_bandage\",\"qty\":-2}]"), "qty");
        }

        [Test]
        public void UnknownStationTypeIsRejected()
        {
            AssertError(CatalogTestData.Recipe(stationType: "anvil", stationTier: 1), "station");
        }

        [Test]
        public void StationTierZeroIsRejected()
        {
            AssertError(CatalogTestData.Recipe(stationType: StationTypes.Workbench, stationTier: 0), "minTier");
        }

        [Test]
        public void StationTierAboveThreeIsRejected()
        {
            AssertError(CatalogTestData.Recipe(stationType: StationTypes.Workbench, stationTier: 4), "minTier");
        }

        [Test]
        public void TierAboveOneIsRejectedForCampfire()
        {
            AssertError(CatalogTestData.Recipe(stationType: StationTypes.Campfire, stationTier: 2), "workbench/forge");
        }

        [Test]
        public void MinLevelAboveHundredIsRejected()
        {
            AssertError(CatalogTestData.Recipe(minLevel: "101"), "minLevel");
        }

        [Test]
        public void NegativeMinLevelIsRejected()
        {
            AssertError(CatalogTestData.Recipe(minLevel: "-1"), "minLevel");
        }

        [Test]
        public void ZeroWorkMinutesIsRejected()
        {
            AssertError(CatalogTestData.Recipe(workMinutes: "0"), "workMinutes");
        }

        [Test]
        public void UnknownCategoryIsRejected()
        {
            AssertError(CatalogTestData.Recipe(category: "Magic"), "category");
        }

        [Test]
        public void UnknownQualityModeIsRejected()
        {
            AssertError(CatalogTestData.Recipe(qualityMode: "Maybe"), "qualityMode");
        }

        [Test]
        public void UnknownDiscoveryIsRejected()
        {
            AssertError(CatalogTestData.Recipe(discovery: "Loot"), "discovery");
        }

        [Test]
        public void AllSevenCategoriesParse()
        {
            var names = new[] { "Tools", "Weapons", "Supplies", "Food", "Ammo", "Misc", "Medical" };
            for (var i = 0; i < names.Length; i++)
            {
                List<string> errors;
                var catalog = ParseOne(CatalogTestData.Recipe(id: "r" + i, category: names[i]), out errors);
                Assert.That(errors, Is.Empty, names[i]);
                RecipeDef recipe;
                catalog.TryGet("r" + i, out recipe);
                Assert.That(recipe.Category.ToString(), Is.EqualTo(names[i]));
            }
        }

        [Test]
        public void DiscoveryFormsParse()
        {
            AssertDiscovery("Starter", DiscoveryKind.Starter, "");
            AssertDiscovery("Experiment", DiscoveryKind.Experiment, "");
            AssertDiscovery("Level", DiscoveryKind.Level, "");
            AssertDiscovery("Teach:blacksmith", DiscoveryKind.Teach, "blacksmith");
            AssertDiscovery("Book:book_gunsmithing", DiscoveryKind.Book, "book_gunsmithing");
        }

        [Test]
        public void BrokenJsonReportsAnOffset()
        {
            List<string> errors;
            RecipeCatalog.Parse("{\"recipes\":[}", out errors);
            Assert.That(errors.Count, Is.GreaterThan(0));
            Assert.That(HasError(errors, "character"), Is.True);
        }

        [Test]
        public void MissingRecipesArrayIsRejected()
        {
            List<string> errors;
            RecipeCatalog.Parse("{\"version\":1}", out errors);
            Assert.That(HasError(errors, "recipes"), Is.True);
        }

        [Test]
        public void TryGetMissingReturnsFalse()
        {
            List<string> errors;
            var catalog = ParseOne(CatalogTestData.Recipe(), out errors);
            RecipeDef recipe;
            Assert.That(catalog.TryGet("missing", out recipe), Is.False);
            Assert.That(recipe, Is.Null);
        }

        [Test]
        public void ExportJsonCarriesMoneyTradeFields()
        {
            List<string> errors;
            var catalog = ParseOne(CatalogTestData.Recipe(), out errors);
            var exported = catalog.ToExportJson();

            var root = (Dictionary<string, object>)MiniJson.Parse(exported);
            var recipes = (List<object>)root["recipes"];
            Assert.That(recipes.Count, Is.EqualTo(1));
            var row = (Dictionary<string, object>)recipes[0];
            Assert.That(row["recipeId"], Is.EqualTo("recipe_bandage"));
            Assert.That(row["skillKey"], Is.EqualTo("crafting"), "additive field; Money ignores it");
            Assert.That(row["station"], Is.EqualTo("none"));
            Assert.That((double)row["workMinutes"], Is.EqualTo(8d).Within(1e-6));

            var inputs = (List<object>)row["inputs"];
            var input = (List<object>)inputs[0];
            Assert.That(input[0], Is.EqualTo("cloth"));
            Assert.That((double)input[1], Is.EqualTo(2d));

            var outputs = (List<object>)row["outputs"];
            var output = (List<object>)outputs[0];
            Assert.That(output[0], Is.EqualTo("med_bandage"));
            Assert.That((double)output[1], Is.EqualTo(1d));
            Assert.That(output[2], Is.EqualTo("Rolled"));
        }

        private static void AssertDiscovery(string text, DiscoveryKind kind, string arg)
        {
            List<string> errors;
            var catalog = ParseOne(CatalogTestData.Recipe(discovery: text), out errors);
            RecipeDef recipe;
            catalog.TryGet("recipe_bandage", out recipe);
            Assert.That(errors, Is.Empty, text);
            Assert.That(recipe.Discovery.Kind, Is.EqualTo(kind), text);
            Assert.That(recipe.Discovery.Arg, Is.EqualTo(arg), text);
        }

        private static void AssertError(string recipe, string fragment)
        {
            List<string> errors;
            ParseOne(recipe, out errors);
            Assert.That(errors.Count, Is.GreaterThan(0), fragment);
            Assert.That(HasError(errors, fragment), Is.True, string.Join(" | ", errors));
        }

        private static bool HasError(List<string> errors, string fragment)
        {
            for (var i = 0; i < errors.Count; i++)
            {
                if (errors[i].IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
