// Data-driven trivial-recipe XP cut: legacy absent block, explicit off, bad value, and XpForCraft.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class TrivialFalloffDataTests
    {
        private const string Recipe =
            "{\"id\":\"a\",\"inputs\":[{\"defId\":\"x\",\"qty\":1}]," +
            "\"outputs\":[{\"defId\":\"a\",\"qty\":1}],\"workMinutes\":10,\"minLevel\":0}";

        [Test]
        public void AbsentBlockLeavesTheCutEnabled()
        {
            var catalog = Parse("", out var errors);
            Assert.That(errors, Is.Empty);
            Assert.That(Enabled(catalog), Is.True);
        }

        [Test]
        public void ExplicitFalseDisablesTheCut()
        {
            var catalog = Parse("\"trivialFalloff\":{\"enabled\":false},", out var errors);
            Assert.That(errors, Is.Empty);
            Assert.That(Enabled(catalog), Is.False);
        }

        [Test]
        public void ExplicitTrueKeepsTheCutEnabled()
        {
            var catalog = Parse("\"trivialFalloff\":{\"enabled\":true},", out var errors);
            Assert.That(errors, Is.Empty);
            Assert.That(Enabled(catalog), Is.True);
        }

        [Test]
        public void MissingEnabledKeyLeavesTheCutEnabled()
        {
            var catalog = Parse("\"trivialFalloff\":{},", out var errors);
            Assert.That(errors, Is.Empty);
            Assert.That(Enabled(catalog), Is.True);
        }

        [Test]
        public void NonBooleanEnabledIsACatalogErrorAndFallsBackToEnabled()
        {
            var catalog = Parse("\"trivialFalloff\":{\"enabled\":\"no\"},", out var errors);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(errors[0], Does.Contain("trivialFalloff['enabled'] must be a boolean"));
            Assert.That(Enabled(catalog), Is.True, "the fallback is legacy enabled");
        }

        [Test]
        public void DisabledRecipeAwardsFullXpFarAboveMinLevel()
        {
            var recipe = RecipeFarAboveMinLevel();
            recipe.TrivialFalloffEnabled = false;
            Assert.That(CraftRules.XpForCraft(recipe, 70f, 1f), Is.EqualTo(10f).Within(1e-5f));
        }

        [Test]
        public void EnabledRecipeAwardsTheCutXpFarAboveMinLevel()
        {
            var recipe = RecipeFarAboveMinLevel();
            recipe.TrivialFalloffEnabled = true;
            Assert.That(CraftRules.TrivialFalloff(70f, 10), Is.EqualTo(0.1f).Within(1e-5f));
            Assert.That(CraftRules.XpForCraft(recipe, 70f, 1f), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void DisabledRecipeRepairAndSalvageInheritTheFullAward()
        {
            var recipe = RecipeFarAboveMinLevel();
            recipe.TrivialFalloffEnabled = false;
            Assert.That(RepairRules.RepairXp(recipe, 70f, 1f), Is.EqualTo(5f).Within(1e-5f));
            Assert.That(SalvageRules.SalvageXp(recipe, 70f, 1f), Is.EqualTo(5f).Within(1e-5f));
        }

        private static RecipeDef RecipeFarAboveMinLevel()
        {
            return new RecipeDef
            {
                Id = "r",
                WorkMinutes = 10f,
                XpBase = 10f,
                MinLevel = 10,
                XpPacing = 1f
            };
        }

        private static RecipeCatalog Parse(string topLevel, out List<string> errors)
        {
            return RecipeCatalog.Parse(
                "{" + topLevel + "\"recipes\":[" + Recipe + "]}",
                out errors);
        }

        private static bool Enabled(RecipeCatalog catalog)
        {
            RecipeDef recipe;
            Assert.That(catalog.TryGet("a", out recipe), Is.True, "recipe must parse");
            return recipe.TrivialFalloffEnabled;
        }
    }
}
