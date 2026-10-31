using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Building.Crafting;
using Zombera.Characters;
using Zombera.Inventory;
using Zombera.Inventory.Crafting;
using Zombera.LogicTests.InventoryCraft.Shims;

namespace Zombera.LogicTests.InventoryCraft
{
    /// <summary>
    ///     Shared scene for the crafting-service fixtures: one registry served through the
    ///     ScriptableObject singleton, one global inventory, no station, no unit manager. Each test
    ///     starts from that state, so no test inherits another's queue.
    /// </summary>
    public abstract class CraftingServiceFixture
    {
        protected CraftingRecipeRegistry Registry { get; private set; }
        protected FakeInventory Inventory { get; private set; }
        protected CraftingService Service { get; private set; }

        [SetUp]
        public void SetUpCraftingServiceScene()
        {
            UnityTestDoubles.Reset();
            InventorySeams.ResetForTests();
            CraftingStation.Registered = null;
            UnitManager.HasInstance = false;
            UnitManager.Instance.ActiveUnits.Clear();

            Registry = new CraftingRecipeRegistry();
            UnityTestDoubles.SetResource("CraftingRecipeRegistry", Registry);
            ClearRegistrySingleton();

            Inventory = new FakeInventory();
            UnityTestDoubles.SetFound(new InventoryManager { Inner = Inventory });

            Service = new CraftingService();
        }

        [TearDown]
        public void TearDownCraftingServiceScene()
        {
            ClearRegistrySingleton();
            InventorySeams.ResetForTests();
            CraftingStation.Registered = null;
            UnitManager.HasInstance = false;
            UnitManager.Instance.ActiveUnits.Clear();
            UnityTestDoubles.Reset();
        }

        protected void Register(params CraftingRecipe[] recipes)
        {
            Registry.SetRecipes(recipes);
        }

        protected static CraftingQueueEntry Active(string recipeId, int quantity, float perItemSeconds)
        {
            return new CraftingQueueEntry(recipeId, quantity, perItemSeconds)
            {
                status = CraftingStatus.Active
            };
        }

        /// <summary>
        ///     A one-ingredient recipe whose skill name is the real default ("Engineering"), so the
        ///     optional speed-bonus path is exercised when the caller supplies a unit with stats.
        /// </summary>
        protected static CraftingRecipe PlankRecipe(
            float seconds = 10f,
            int woodPerCraft = 2,
            string skill = "Engineering",
            int skillLevel = 0)
        {
            return Support.Recipe(
                "plank",
                new[] { Support.Ingredient(Support.Def("wood"), woodPerCraft) },
                new[] { Support.Output(Support.Def("plank"), 1) },
                baseCraftSeconds: seconds,
                requiredSkillType: skill,
                requiredSkillLevel: skillLevel);
        }

        protected static CraftingRecipe SimpleRecipe(
            string id,
            CraftingStationType station = CraftingStationType.None,
            string skill = "",
            int skillLevel = 0,
            params CraftingIngredient[] ingredients)
        {
            return Support.Recipe(
                id,
                ingredients,
                new[] { Support.Output(Support.Def("out_" + id), 1) },
                requiredSkillType: skill,
                requiredSkillLevel: skillLevel,
                station: station);
        }

        protected static void ClearRegistrySingleton()
        {
            var field = typeof(CraftingRecipeRegistry).GetField(
                "_instance",
                BindingFlags.Static | BindingFlags.NonPublic);
            field.SetValue(null, null);
        }
    }
}
