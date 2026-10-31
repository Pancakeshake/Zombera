// Gap covered: no test drove the real Assets/Resources/Zombera/Crafting/recipes.json through a fresh
// CraftingWorld, so a book that starts empty (or a station/discovery parse regression) could pass NUnit.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Crafting;
using Zombera.Jobs;

namespace Zombera.Tests.EditMode.Crafting
{
    public sealed class RealRecipeCatalogTests
    {
        private static readonly string[] HandRecipeIds =
        {
            "med_bandage",
            "mat_rope",
            "trap_bottle_noisemaker",
            "tool_scoop_improvised"
        };

        [Test]
        public void RealRecipes_FreshWorld_LearnsEveryStarterHandRow()
        {
            var path = FindRecipesFile();
            var errors = new List<string>();
            var catalog = RecipeCatalog.Parse(File.ReadAllText(path), out errors);

            Assert.That(errors, Is.Empty, "the real recipes.json must parse without errors");
            Assert.That(catalog.Count, Is.GreaterThanOrEqualTo(30), "the real catalog must carry its rows");

            var board = new JobBoard();
            var world = new CraftingWorld(
                board,
                catalog,
                _ => null,
                _ => null,
                new FixedRandomSource(0.5f));

            Assert.That(world.Recipes.Count, Is.GreaterThan(0),
                "a fresh CraftingWorld must learn the Starter rows in its constructor");

            for (var i = 0; i < HandRecipeIds.Length; i++)
            {
                var id = HandRecipeIds[i];
                RecipeDef recipe;
                Assert.That(catalog.TryGet(id, out recipe), Is.True, id + " must exist in the real catalog");
                Assert.That(recipe.Station.TypeId, Is.EqualTo(StationTypes.None), id + " must be a hand row");
                Assert.That(recipe.Outputs, Is.Not.Empty, id + " must have an output");
                Assert.That(world.Recipes.IsKnown(id), Is.True,
                    id + " is a Starter hand row and must be known in a fresh CraftingWorld");
            }
        }

        private static string FindRecipesFile()
        {
            const string relative = "Assets/Resources/Zombera/Crafting/recipes.json";
            var starts = new[]
            {
                AppContext.BaseDirectory,
                Directory.GetCurrentDirectory(),
                Path.GetDirectoryName(typeof(RealRecipeCatalogTests).Assembly.Location)
            };

            for (var i = 0; i < starts.Length; i++)
            {
                var directory = starts[i];
                for (var depth = 0; depth < 12 && !string.IsNullOrEmpty(directory); depth++)
                {
                    var candidate = Path.Combine(directory, relative);
                    if (File.Exists(candidate)) return candidate;
                    directory = Path.GetDirectoryName(directory);
                }
            }

            Assert.Fail("could not find " + relative + " above the test working directory");
            return null;
        }
    }
}
