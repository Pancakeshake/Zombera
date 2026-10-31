using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Inventory.Crafting;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The recipe registry: id lookup, the station/category/skill filters, and the affordability
    ///     check used to list what an inventory can make right now.
    /// </summary>
    [TestFixture]
    public sealed class CraftingRecipeRegistryTests
    {
        private static CraftingRecipeRegistry Registry(params CraftingRecipe[] recipes)
        {
            var registry = new CraftingRecipeRegistry();
            registry.SetRecipes(recipes);
            return registry;
        }

        private static CraftingRecipe Simple(
            string id,
            CraftingStationType station = CraftingStationType.None,
            CraftingCategory category = CraftingCategory.Misc,
            string skill = "",
            int skillLevel = 0,
            params CraftingIngredient[] ingredients)
        {
            var recipe = Support.Recipe(
                id,
                ingredients,
                new[] { Support.Output(Support.Def("out_" + id), 1) },
                requiredSkillType: skill,
                requiredSkillLevel: skillLevel,
                station: station);
            recipe.category = category;
            return recipe;
        }

        [Test]
        public void GetRecipeById_MatchesTheIdExactly()
        {
            var plank = Simple("plank");
            var registry = Registry(plank, Simple("plank2"));

            Assert.That(registry.GetRecipeById("plank"), Is.SameAs(plank));
            Assert.That(registry.GetRecipeById("PLANK"), Is.Null, "ids are compared ordinally, not case-folded");
            Assert.That(registry.GetRecipeById("missing"), Is.Null);
        }

        [Test]
        public void GetRecipeById_NullOrEmpty_ReturnsNull()
        {
            var registry = Registry(Simple("plank"));

            Assert.That(registry.GetRecipeById(null), Is.Null);
            Assert.That(registry.GetRecipeById(string.Empty), Is.Null);
        }

        [Test]
        public void GetAllRecipes_ReturnsEveryRegisteredRecipe()
        {
            var a = Simple("a");
            var b = Simple("b");
            var registry = Registry(a, b);

            Assert.That(registry.GetAllRecipes(), Is.EquivalentTo(new[] { a, b }));
        }

        [Test]
        public void GetRecipesByStation_ReturnsOnlyThatStation()
        {
            var campfire = Simple("campfire", CraftingStationType.Campfire);
            var forge = Simple("forge", CraftingStationType.Forge);
            var bench = Simple("bench", CraftingStationType.Workbench);
            var registry = Registry(campfire, forge, bench);

            Assert.That(registry.GetRecipesByStation(CraftingStationType.Campfire),
                Is.EquivalentTo(new[] { campfire }));
            Assert.That(registry.GetRecipesByStation(CraftingStationType.None), Is.Empty,
                "a station filter is exact; None is its own value, not a wildcard");
        }

        [Test]
        public void GetRecipesByCategory_ReturnsOnlyThatCategory()
        {
            var food = Simple("stew", category: CraftingCategory.Food);
            var weapon = Simple("axe", category: CraftingCategory.Weapons);
            var registry = Registry(food, weapon);

            Assert.That(registry.GetRecipesByCategory(CraftingCategory.Food),
                Is.EquivalentTo(new[] { food }));
            Assert.That(registry.GetRecipesByCategory(CraftingCategory.Ammo), Is.Empty);
        }

        [Test]
        public void GetRecipesBySkill_WithholdsAnUnparseableOrRetiredStatName()
        {
            var retired = Simple("retired", skill: "Toughness");
            var nonsense = Simple("nonsense", skill: "Bogus");
            var real = Simple("real", skill: "Engineering");
            var registry = Registry(retired, nonsense, real);

            var visible = registry.GetRecipesBySkill(new UnitStats()).ToList();

            Assert.That(visible, Is.EquivalentTo(new[] { real }),
                "a stat name that does not resolve is a content error: the recipe is withheld, not offered");
        }

        [Test]
        public void GetRecipesBySkill_UsesTheLevelThreshold()
        {
            var novice = Simple("novice", skill: "Engineering", skillLevel: 0);
            var expert = Simple("expert", skill: "Engineering", skillLevel: 3);
            var registry = Registry(novice, expert);

            var untrained = new UnitStats();
            Assert.That(registry.GetRecipesBySkill(untrained), Is.EquivalentTo(new[] { novice }));

            var trained = new UnitStats();
            trained.SetStatLevel(UnitStatKey.Engineering, 3);
            Assert.That(registry.GetRecipesBySkill(trained), Is.EquivalentTo(new[] { novice, expert }));

            var almost = new UnitStats();
            almost.SetStatLevel(UnitStatKey.Engineering, 2);
            Assert.That(registry.GetRecipesBySkill(almost), Is.EquivalentTo(new[] { novice }),
                "level 2 does not meet a level-3 recipe");
        }

        [Test]
        public void GetRecipesBySkill_RecipeWithNoSkillName_NeedsNoSkill()
        {
            var open = Simple("open", skill: "");
            var registry = Registry(open);

            Assert.That(registry.GetRecipesBySkill(new UnitStats()), Is.EquivalentTo(new[] { open }));
        }

        [Test]
        public void GetRecipesBySkill_NullStats_ReturnsEmpty()
        {
            Assert.That(Registry(Simple("a")).GetRecipesBySkill(null), Is.Empty);
        }

        [Test]
        public void CanCraft_NullRecipeOrNullInventory_IsFalse()
        {
            var recipe = Simple("a");
            var registry = Registry(recipe);

            Assert.That(registry.CanCraft(null, Support.Bag(new FakeInventory())), Is.False);
            Assert.That(registry.CanCraft(recipe, null), Is.False);
        }

        [Test]
        public void CanCraft_EmptyOrNullIngredientList_IsTrue()
        {
            var noList = Simple("noList");
            noList.ingredients = null;
            var emptyList = Simple("emptyList", ingredients: new CraftingIngredient[0]);
            var registry = Registry(noList, emptyList);

            Assert.That(registry.CanCraft(noList, Support.Bag(new FakeInventory())), Is.True);
            Assert.That(registry.CanCraft(emptyList, Support.Bag(new FakeInventory())), Is.True);
        }

        [Test]
        public void CanCraft_ExactAmountPasses_OneShortFails()
        {
            var wood = Support.Def("wood");
            var recipe = Simple("plank", ingredients: Support.Ingredient(wood, 3));
            var registry = Registry(recipe);

            var exact = new FakeInventory();
            exact.AddItem(wood, 3);
            var short_ = new FakeInventory();
            short_.AddItem(wood, 2);

            Assert.That(registry.CanCraft(recipe, Support.Bag(exact)), Is.True);
            Assert.That(registry.CanCraft(recipe, Support.Bag(short_)), Is.False);
        }

        [Test]
        public void CanCraft_TagIngredient_SumsEveryMatchingStack()
        {
            var plate = Support.Def("plate", 1f, "scrap");
            var pipe = Support.Def("pipe", 1f, "scrap");
            var recipe = Simple("bar", ingredients: Support.TagIngredient("scrap", 4));
            var registry = Registry(recipe);

            var inventory = new FakeInventory();
            inventory.AddItem(plate, 2);
            inventory.AddItem(pipe, 2);

            Assert.That(registry.CanCraft(recipe, Support.Bag(inventory)), Is.True);

            inventory.RemoveItem(pipe, 1);
            Assert.That(registry.CanCraft(recipe, Support.Bag(inventory)), Is.False);
        }

        [Test]
        public void GetAvailableRecipes_ReturnsOnlyWhatTheInventoryCanPayFor()
        {
            var wood = Support.Def("wood");
            var ingot = Support.Def("iron");
            var cheap = Simple("cheap", ingredients: Support.Ingredient(wood, 2));
            var dear = Simple("dear", ingredients: Support.Ingredient(ingot, 1));
            var registry = Registry(cheap, dear);

            var inventory = new FakeInventory();
            inventory.AddItem(wood, 2);

            Assert.That(registry.GetAvailableRecipes(Support.Bag(inventory)),
                Is.EquivalentTo(new[] { cheap }));
            Assert.That(registry.GetAvailableRecipes(null), Is.Empty);
        }

        [Test]
        public void SetRecipes_ReplacesThePreviousSet()
        {
            var first = Simple("first");
            var second = Simple("second");
            var registry = Registry(first);

            registry.SetRecipes(new[] { second });

            Assert.That(registry.GetAllRecipes(), Is.EquivalentTo(new[] { second }));
            Assert.That(registry.GetRecipeById("first"), Is.Null);
        }
    }
}
