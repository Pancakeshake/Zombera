using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory.Crafting;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     The atomic ingredient-for-output exchange: affordability, exact consumption, and the
    ///     all-or-nothing rollback when an output cannot be granted.
    /// </summary>
    [TestFixture]
    public sealed class CraftingTransactionTests
    {
        [Test]
        public void CanFulfill_RejectsNullRecipeNullInventoryAndNonPositiveBatch()
        {
            var recipe = Support.Recipe("r", new[] { Support.Ingredient(Support.Def("wood"), 1) },
                new[] { Support.Output(Support.Def("plank"), 1) });

            Assert.That(CraftingInventoryTransaction.CanFulfill(null, new FakeInventory()), Is.False);
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, null), Is.False);
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, new FakeInventory(), 0), Is.False);
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, new FakeInventory(), -3), Is.False);
        }

        [Test]
        public void CanFulfill_AtExactIngredientAmount_Passes_OneShort_Fails()
        {
            var wood = Support.Def("wood");
            var recipe = Support.Recipe("r", new[] { Support.Ingredient(wood, 4) },
                new[] { Support.Output(Support.Def("plank"), 1) });

            var exact = new FakeInventory();
            exact.AddItem(wood, 4);

            var short_ = new FakeInventory();
            short_.AddItem(wood, 3);

            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, exact), Is.True);
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, short_), Is.False);
        }

        [Test]
        public void CanFulfill_BatchSizeMultipliesEveryIngredient()
        {
            var wood = Support.Def("wood");
            var iron = Support.Def("iron");
            var recipe = Support.Recipe(
                "r",
                new[] { Support.Ingredient(wood, 2), Support.Ingredient(iron, 3) },
                new[] { Support.Output(Support.Def("frame"), 1) });

            var inventory = new FakeInventory();
            inventory.AddItem(wood, 4);
            inventory.AddItem(iron, 6);

            // batch 2 needs 4 wood + 6 iron: exactly what is held.
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, inventory, 2), Is.True);
            // batch 3 needs 6 wood + 9 iron: iron is two short.
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, inventory, 3), Is.False);
        }

        [Test]
        public void CanFulfill_WeighsThePostCraftBag_NotTheIngredientsAlone()
        {
            var ingot = Support.Def("ingot", 2f);
            var plank = Support.Def("plank", 1f);
            var recipe = Support.Recipe("r", new[] { Support.Ingredient(ingot, 5) },
                new[] { Support.Output(plank, 5) });

            // 5 ingots weigh 10 kg; the 5 planks they become weigh 5 kg. Projected bag = 5 kg, because
            // the ingredients leave before the outputs arrive.
            var inventory = new FakeInventory { WeightLimit = 5f };
            inventory.AddItem(ingot, 5);

            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, inventory), Is.True,
                "projected weight equals the limit, and the limit is inclusive");

            inventory.WeightLimit = 4.9f;
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, inventory), Is.False,
                "one output unit must not be allowed past the limit");
        }

        [Test]
        public void CanFulfill_TagIngredient_CountsEveryMatchingStack()
        {
            var plate = Support.Def("plate", 1f, "scrap");
            var pipe = Support.Def("pipe", 1f, "scrap");
            var recipe = Support.Recipe("r", new[] { Support.TagIngredient("scrap", 5) },
                new[] { Support.Output(Support.Def("bar"), 1) });

            var inventory = new FakeInventory();
            inventory.AddItem(plate, 2);
            inventory.AddItem(pipe, 3);

            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, inventory), Is.True);
            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, inventory, 2), Is.False);
        }

        [Test]
        public void Execute_ConsumesExactMultiIngredientCounts()
        {
            var wood = Support.Def("wood");
            var iron = Support.Def("iron");
            var coal = Support.Def("coal");
            var frame = Support.Def("frame");

            var recipe = Support.Recipe(
                "frame",
                new[]
                {
                    Support.Ingredient(wood, 2),
                    Support.Ingredient(iron, 3),
                    Support.Ingredient(coal, 1)
                },
                new[] { Support.Output(frame, 2) });

            var inventory = new FakeInventory();
            inventory.AddItem(wood, 10);
            inventory.AddItem(iron, 9);
            inventory.AddItem(coal, 4);

            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory, 2), Is.True);

            Assert.That(inventory.GetQuantity(wood), Is.EqualTo(6), "2 per craft x 2 = 4 wood spent");
            Assert.That(inventory.GetQuantity(iron), Is.EqualTo(3), "3 per craft x 2 = 6 iron spent");
            Assert.That(inventory.GetQuantity(coal), Is.EqualTo(2), "1 per craft x 2 = 2 coal spent");
            Assert.That(inventory.GetQuantity(frame), Is.EqualTo(4), "2 outputs per craft x 2 = 4 frames");
        }

        [Test]
        public void Execute_TagIngredient_SpendsFromTheFirstMatchingStackThenTheNext()
        {
            var plate = Support.Def("plate", 1f, "scrap");
            var pipe = Support.Def("pipe", 1f, "scrap");
            var bar = Support.Def("bar");

            var recipe = Support.Recipe("bar", new[] { Support.TagIngredient("scrap", 4) },
                new[] { Support.Output(bar, 1) });

            var inventory = new FakeInventory();
            inventory.AddItem(plate, 2);
            inventory.AddItem(pipe, 5);

            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory), Is.True);

            Assert.That(inventory.GetQuantity(plate), Is.EqualTo(0), "the first matching stack is drained first");
            Assert.That(inventory.GetQuantity(pipe), Is.EqualTo(3), "only the remainder comes from the next stack");
            Assert.That(inventory.GetQuantity(bar), Is.EqualTo(1));
        }

        [Test]
        public void Execute_ReadsCostsAndYieldsFromTheRecipe_NotFromConstants()
        {
            var wood = Support.Def("wood");
            var plank = Support.Def("plank");

            var cheap = Support.Recipe("cheap", new[] { Support.Ingredient(wood, 1) },
                new[] { Support.Output(plank, 1) });
            var costly = Support.Recipe("costly", new[] { Support.Ingredient(wood, 4) },
                new[] { Support.Output(plank, 2) });

            var inventory = new FakeInventory();
            inventory.AddItem(wood, 10);

            Assert.That(CraftingInventoryTransaction.Execute(cheap, inventory), Is.True);
            Assert.That(inventory.GetQuantity(wood), Is.EqualTo(9));
            Assert.That(inventory.GetQuantity(plank), Is.EqualTo(1));

            Assert.That(CraftingInventoryTransaction.Execute(costly, inventory), Is.True);
            Assert.That(inventory.GetQuantity(wood), Is.EqualTo(5));
            Assert.That(inventory.GetQuantity(plank), Is.EqualTo(3));
        }

        [Test]
        public void Execute_WhenTheOutputCannotBeAdded_RefundsEveryIngredientAndLosesNothing()
        {
            var wood = Support.Def("wood");
            var iron = Support.Def("iron");
            var sword = Support.Def("sword");

            var recipe = Support.Recipe(
                "sword",
                new[] { Support.Ingredient(wood, 2), Support.Ingredient(iron, 1) },
                new[] { Support.Output(sword, 1) });

            var inventory = new FakeInventory();
            inventory.AddItem(wood, 5);
            inventory.AddItem(iron, 2);
            inventory.RejectAdds.Add(sword);
            var before = inventory.TotalUnits();

            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory), Is.False);

            Assert.That(inventory.GetQuantity(wood), Is.EqualTo(5), "all wood is refunded");
            Assert.That(inventory.GetQuantity(iron), Is.EqualTo(2), "all iron is refunded");
            Assert.That(inventory.GetQuantity(sword), Is.EqualTo(0), "no output is created");
            Assert.That(inventory.TotalUnits(), Is.EqualTo(before), "the failed craft must not lose a unit");
        }

        [Test]
        public void Execute_WhenALaterOutputFails_RemovesTheOutputsAlreadyGranted()
        {
            var wood = Support.Def("wood");
            var plank = Support.Def("plank");
            var sword = Support.Def("sword");

            var recipe = Support.Recipe(
                "mix",
                new[] { Support.Ingredient(wood, 3) },
                new[] { Support.Output(plank, 2), Support.Output(sword, 1) });

            var inventory = new FakeInventory();
            inventory.AddItem(wood, 8);
            inventory.RejectAdds.Add(sword);

            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory), Is.False);

            Assert.That(inventory.GetQuantity(plank), Is.EqualTo(0),
                "the plank granted before the failure must be taken back");
            Assert.That(inventory.GetQuantity(wood), Is.EqualTo(8));
            Assert.That(inventory.TotalUnits(), Is.EqualTo(8));
        }

        [Test]
        public void Execute_TwiceFromTheSameInventory_ConservesEveryUnit()
        {
            var wood = Support.Def("wood");
            var plank = Support.Def("plank");
            var recipe = Support.Recipe("plank", new[] { Support.Ingredient(wood, 2) },
                new[] { Support.Output(plank, 1) });

            var inventory = new FakeInventory();
            inventory.AddItem(wood, 5);

            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory), Is.True);
            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory), Is.True);
            // 5 wood pays for two crafts (4 wood) and leaves 1 wood plus the 2 planks those crafts made.
            Assert.That(inventory.GetQuantity(wood), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(plank), Is.EqualTo(2));

            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory), Is.False,
                "one wood cannot pay a two-wood recipe");
            Assert.That(inventory.GetQuantity(wood), Is.EqualTo(1));
            Assert.That(inventory.GetQuantity(plank), Is.EqualTo(2));
            Assert.That(inventory.TotalUnits(), Is.EqualTo(3));
        }

        [Test]
        public void Execute_WithAnEmptyIngredientList_GrantsTheOutput()
        {
            var bar = Support.Def("bar");
            var recipe = Support.Recipe("free", new List<CraftingIngredient>(),
                new[] { Support.Output(bar, 1) });

            var inventory = new FakeInventory();

            Assert.That(CraftingInventoryTransaction.CanFulfill(recipe, inventory), Is.True,
                "a recipe with no ingredients is affordable by an empty bag");
            Assert.That(CraftingInventoryTransaction.Execute(recipe, inventory), Is.True);
            Assert.That(inventory.GetQuantity(bar), Is.EqualTo(1));
        }
    }
}
