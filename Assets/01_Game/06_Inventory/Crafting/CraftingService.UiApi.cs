// C3 UI-facing surface: known recipes, the store/tool seam for owned counts and the gate, and the
// one action the F3 tab needs - post a Count bill at the selected unit's position.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Crafting;

namespace Zombera.Inventory.Crafting
{
    public partial class CraftingService
    {
        // The retired CraftingRecipe.canBatch/maxBatchSize fields are gone; a bill is the only bound.
        public const int MaxBillQuantity = 99;

        public IReadOnlyList<RecipeDef> KnownRecipes()
        {
            var known = new List<RecipeDef>();
            EnsureCatalog();
            if (_catalog == null || _world == null)
            {
                return known;
            }

            var book = _world.Recipes;
            for (var i = 0; i < _catalog.All.Count; i++)
            {
                var recipe = _catalog.All[i];
                if (book.IsKnown(recipe.Id) && HasOutputs(recipe))
                {
                    known.Add(recipe);
                }
            }

            return known;
        }

        public bool IsKnown(string recipeId)
        {
            if (_world == null || !_world.Recipes.IsKnown(recipeId))
            {
                return false;
            }

            RecipeDef recipe;
            return _catalog != null &&
                   _catalog.TryGet(recipeId, out recipe) &&
                   HasOutputs(recipe);
        }

        private static bool HasOutputs(RecipeDef recipe)
        {
            return CraftOutputGuard.HasAllOutputs(recipe, HasItemDefinition);
        }

        public ICraftStores StoresFor(IUnit unit, IInventoryHolder inventory)
        {
            return _workerStores != null ? _workerStores.StoresForUnit(unit, inventory) : null;
        }

        public IToolProvider ToolsFor(IUnit unit, IInventoryHolder inventory)
        {
            return _workerStores != null ? _workerStores.ToolsForUnit(unit, inventory) : null;
        }

        /// <summary>Gate for the tab's buttons; mirrors the handler's hand-craft gate and input check.</summary>
        public bool CanCraftNow(RecipeDef recipe, IUnit unit, IInventoryHolder inventory)
        {
            if (recipe == null || _world == null || !IsKnown(recipe.Id) || !HasOutputs(recipe))
            {
                return false;
            }

            var stores = StoresFor(unit, inventory);
            if (stores == null || !stores.CanTakeAll(recipe.Inputs))
            {
                return false;
            }

            CraftBlockReason reason;
            return CraftRules.CanCraft(
                recipe, LevelOf(unit, recipe.SkillKey), StationContext.Hand,
                ToolsFor(unit, inventory), out reason);
        }

        /// <summary>Posts a Count bill at the unit's position (C4 supplies a station id when stations exist).</summary>
        public CraftBill QueueCraft(
            RecipeDef recipe,
            IUnit unit,
            IInventoryHolder inventory,
            int quantity)
        {
            if (recipe == null || _world == null || quantity < 1 || !HasOutputs(recipe))
            {
                return null;
            }

            var count = quantity > MaxBillQuantity ? MaxBillQuantity : quantity;
            var position = PositionOf(unit, inventory);
            return _world.Bills.AddBill(
                recipe.Id,
                "",
                CraftBillMode.Count,
                count,
                new System.Numerics.Vector3(position.x, 0f, position.z));
        }

        /// <summary>Debug/development only; the live path is the board. Posts a bill for inspection.</summary>
        public bool CraftInstant(RecipeDef recipe, IInventoryHolder inventory, int batchSize = 1)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return QueueCraft(recipe, null, inventory, batchSize) != null;
#else
            return false;
#endif
        }

        /// <summary>One key -> one stat. Unknown keys gate at 0 rather than borrowing another skill.</summary>
        private static float LevelOf(IUnit unit, string skillKey)
        {
            if (unit == null || unit.Stats == null || string.IsNullOrEmpty(skillKey))
            {
                return 0f;
            }

            switch (skillKey)
            {
                case "crafting": return unit.Stats.GetSkillLevel(UnitSkillType.Crafting);
                case "cooking": return unit.Stats.GetSkillLevel(UnitSkillType.Cooking);
                case "mechanics": return unit.Stats.GetSkillLevel(UnitSkillType.Mechanics);
                case "medical": return unit.Stats.GetSkillLevel(UnitSkillType.Medical);
                case "engineering": return unit.Stats.GetSkillLevel(UnitSkillType.Engineering);
                case "vigilance": return unit.Stats.GetSkillLevel(UnitSkillType.Vigilance);
                case "scavenging": return unit.Stats.GetSkillLevel(UnitSkillType.Scavenging);
                default: return 0f;
            }
        }

        private static Vector3 PositionOf(IUnit unit, IInventoryHolder inventory)
        {
            if (unit is Component unitComponent)
            {
                return unitComponent.transform.position;
            }

            return inventory is Component inventoryComponent
                ? inventoryComponent.transform.position
                : Vector3.zero;
        }
    }
}
