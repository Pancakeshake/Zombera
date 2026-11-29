// EditMode proof for the per-skill XP pacing setting and the solved 400-hour targets.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class XpPacingTests
    {
        private const string TwoRecipes =
            "{\"xpPacing\":{\"default\":2,\"cooking\":3.5},\"recipes\":[" +
            "{\"id\":\"a\",\"inputs\":[{\"defId\":\"x\",\"qty\":1}],\"outputs\":[{\"defId\":\"a\",\"qty\":1}]," +
            "\"workMinutes\":10,\"minLevel\":0,\"skillKey\":\"crafting\"}," +
            "{\"id\":\"b\",\"inputs\":[{\"defId\":\"y\",\"qty\":1}],\"outputs\":[{\"defId\":\"b\",\"qty\":1}]," +
            "\"workMinutes\":20,\"minLevel\":0,\"skillKey\":\"cooking\"}]}";

        [Test]
        public void XpPacing_ParsesDefaultAndPerKeyOverride()
        {
            var catalog = Parse(TwoRecipes);
            Assert.That(Pacing(catalog, "a"), Is.EqualTo(2f).Within(1e-5f));
            Assert.That(Pacing(catalog, "b"), Is.EqualTo(3.5f).Within(1e-5f));
        }

        [Test]
        public void XpPacing_AbsentBlockKeepsLegacyOne()
        {
            var catalog = Parse(TwoRecipes.Replace("\"xpPacing\":{\"default\":2,\"cooking\":3.5},", ""));
            Assert.That(Pacing(catalog, "a"), Is.EqualTo(1f).Within(1e-5f));
            Assert.That(Pacing(catalog, "b"), Is.EqualTo(1f).Within(1e-5f));
        }

        [Test]
        public void XpPacing_PerKeyOverrideWinsOverDefault()
        {
            var catalog = Parse(TwoRecipes.Replace("\"default\":2,\"cooking\":3.5", "\"default\":2,\"crafting\":5"));
            Assert.That(Pacing(catalog, "a"), Is.EqualTo(5f).Within(1e-5f));
            Assert.That(Pacing(catalog, "b"), Is.EqualTo(2f).Within(1e-5f));
        }

        [Test]
        public void XpPacing_InvalidValuesAreCatalogErrors()
        {
            var errors = new List<string>();
            var catalog = RecipeCatalog.Parse(
                TwoRecipes.Replace("\"default\":2,\"cooking\":3.5", "\"default\":0,\"cooking\":-2"),
                out errors);
            Assert.That(errors.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(Pacing(catalog, "a"), Is.EqualTo(1f));
            Assert.That(Pacing(catalog, "b"), Is.EqualTo(1f));
        }

        [Test]
        public void XpForCraft_RepairAndSalvageScaleWithPacing()
        {
            var recipe = new RecipeDef { Id = "r", WorkMinutes = 10f, XpBase = 10f, MinLevel = 0 };
            Assert.That(CraftRules.XpForCraft(recipe, 1f, 1f), Is.EqualTo(10f).Within(1e-4f));
            recipe.XpPacing = 2.5f;
            Assert.That(CraftRules.XpForCraft(recipe, 1f, 1f), Is.EqualTo(25f).Within(1e-4f));
            Assert.That(RepairRules.RepairXp(recipe, 1f, 1f), Is.EqualTo(12.5f).Within(1e-4f));
            Assert.That(SalvageRules.SalvageXp(recipe, 1f, 1f), Is.EqualTo(12.5f).Within(1e-4f));
            Assert.That(CraftRules.XpForCraft(recipe, 1f, 0.6f), Is.EqualTo(15f).Within(1e-4f));
        }

        [Test]
        public void SolvedPacing_ReachesFourHundredHoursPerSkillKey()
        {
            var catalog = Parse(File.ReadAllText(FindRecipesFile()));
            var groups = new Dictionary<string, List<RecipeDef>>(StringComparer.Ordinal);
            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                if (recipe.IsRepair)
                {
                    continue;
                }

                List<RecipeDef> list;
                if (!groups.TryGetValue(recipe.SkillKey, out list))
                {
                    list = new List<RecipeDef>();
                    groups[recipe.SkillKey] = list;
                }

                list.Add(recipe);
            }

            Assert.That(groups.Count, Is.GreaterThanOrEqualTo(2));
            foreach (var pair in groups)
            {
                var pacing = pair.Value[0].XpPacing;
                for (var i = 1; i < pair.Value.Count; i++)
                {
                    Assert.That(pair.Value[i].XpPacing, Is.EqualTo(pacing).Within(1e-6f),
                        pair.Key + " must resolve one pacing value from its skill key");
                }

                Assert.That(pacing, Is.GreaterThan(1f), pair.Key + " must have a shipped pacing multiplier");
                Assert.That(pair.Value[0].TrivialFalloffEnabled, Is.False,
                    pair.Key + " is solved with the shipped trivial-recipe cut off");
                var hours = Hours(pair.Value, pacing);
                Assert.That(hours, Is.EqualTo(400f).Within(4f),
                    pair.Key + " shipped pace is " + hours + " h, not 400 h +/-1%");
                var control = Hours(pair.Value, pacing, true);
                Assert.That(control, Is.GreaterThan(400f),
                    pair.Key + " cut forced ON at the same pace must take longer than 400 h");
            }
        }

        // Compact Policy A simulator: same rule and constants as the offline model.
        private static float Hours(List<RecipeDef> recipes, float multiplier)
        {
            return Hours(recipes, multiplier, false);
        }

        private static float Hours(List<RecipeDef> recipes, float multiplier, bool forceCutOn)
        {
            var falloff = new RepeatCraftFalloff();
            var level = 1;
            var xp = 0d;
            var hours = 0d;
            var guard = 0;
            while (level < 100 && guard++ < 2000000)
            {
                var pick = Pick(recipes, level, falloff, multiplier, forceCutOn);
                var repeat = falloff.NextMultiplier(pick.Id);
                var trivial = forceCutOn || pick.TrivialFalloffEnabled
                    ? CraftRules.TrivialFalloff(level, pick.MinLevel)
                    : 1f;
                xp += CraftRules.XpBaseFor(pick) * trivial * repeat * multiplier;
                hours += pick.EffectiveWorkMinutes / (1f + SkillProgressionCurve.Eased(level)) * (1200f / 1440f) / 3600f;
                while (level < 100)
                {
                    var cost = SkillXpCost.XpToNext(level);
                    if (cost <= 0 || xp < cost) break;
                    xp -= cost;
                    level++;
                }
            }

            return (float)hours;
        }

        private static RecipeDef Pick(
            List<RecipeDef> recipes,
            int level,
            RepeatCraftFalloff falloff,
            float multiplier,
            bool forceCutOn)
        {
            RecipeDef best = null;
            var bestScore = 0f;
            for (var i = 0; i < recipes.Count; i++)
            {
                var recipe = recipes[i];
                if (recipe.MinLevel > level) continue;
                var repeat = string.Equals(falloff.CurrentRecipeId, recipe.Id, StringComparison.Ordinal)
                    ? RepeatCraftFalloff.MultiplierForRepeat(falloff.CurrentCount + 1)
                    : 1f;
                var trivial = forceCutOn || recipe.TrivialFalloffEnabled
                    ? CraftRules.TrivialFalloff(level, recipe.MinLevel)
                    : 1f;
                var score = CraftRules.XpBaseFor(recipe) * trivial
                    * repeat * multiplier / recipe.EffectiveWorkMinutes;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = recipe;
                }
            }

            return best;
        }

        private static RecipeCatalog Parse(string json)
        {
            var errors = new List<string>();
            var catalog = RecipeCatalog.Parse(json, out errors);
            Assert.That(errors, Is.Empty);
            return catalog;
        }

        private static float Pacing(RecipeCatalog catalog, string id)
        {
            RecipeDef recipe;
            Assert.That(catalog.TryGet(id, out recipe), Is.True, id + " must parse");
            return recipe.XpPacing;
        }

        private static string FindRecipesFile()
        {
            const string relative = "Assets/Resources/Zombera/Crafting/recipes.json";
            // The offline build output sits inside the tree under test; a run from another folder must not
            // pick up a different checkout's file. Unity runs from the project root, so the cwd is the fallback.
            var found = FindUpwards(AppContext.BaseDirectory, relative) ?? FindUpwards(Directory.GetCurrentDirectory(), relative);
            if (found == null) Assert.Fail("could not find " + relative);
            return found;
        }

        private static string FindUpwards(string directory, string relative)
        {
            for (var depth = 0; depth < 12 && !string.IsNullOrEmpty(directory); depth++)
            {
                var candidate = Path.Combine(directory, relative);
                if (File.Exists(candidate)) return candidate;
                directory = Path.GetDirectoryName(directory);
            }

            return null;
        }
    }
}
