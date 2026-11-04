// Lab-only cooking: the game's recipe ratios applied instantly to the larder.
// Fuel and water are free, and crops that do not fill a batch stay in the store for the next one.
using System.Collections.Generic;
using System.Text;
using Zombera.Needs;

namespace Zombera.OfflineFarming.Lab
{
    internal sealed class Recipe
    {
        public string CropId;
        public string RecipeName;
        public string InputText;
        public string PrimaryCropItemId;
        public int PrimaryCount;
        public bool NeedsOtherVegetable;
        public string OutputItemId;
        public int OutputCount = 1;
    }

    internal static class Kitchen
    {
        private const string TomatoItemId = "crop_tomato";

        public static readonly Recipe[] Recipes =
        {
            new Recipe
            {
                CropId = "potato",
                RecipeName = "roast",
                InputText = "1",
                PrimaryCropItemId = "crop_potato",
                PrimaryCount = 1,
                OutputItemId = "food_roast_potato"
            },
            new Recipe
            {
                CropId = "carrot",
                RecipeName = "soup",
                InputText = "2 vegetables",
                PrimaryCropItemId = "crop_carrot",
                PrimaryCount = 2,
                OutputItemId = "food_vegetable_soup"
            },
            new Recipe
            {
                CropId = "corn",
                RecipeName = "bread",
                InputText = "3 corn",
                PrimaryCropItemId = "crop_corn",
                PrimaryCount = 3,
                OutputItemId = "food_corn_bread"
            },
            new Recipe
            {
                CropId = "tomato",
                RecipeName = "stew",
                InputText = "2 tomato + 1 other vegetable",
                PrimaryCropItemId = TomatoItemId,
                PrimaryCount = 2,
                NeedsOtherVegetable = true,
                OutputItemId = "food_tomato_stew"
            }
        };

        /// <summary>Cook every complete batch in recipe order; returns the cooked kcal produced.</summary>
        public static double CookAll(Dictionary<string, double> store, FoodTable foods)
        {
            var kcal = 0.0;
            for (var i = 0; i < Recipes.Length; i++)
            {
                kcal += CookRecipe(Recipes[i], store, foods);
            }

            return kcal;
        }

        public static string MarkdownTable()
        {
            var sb = new StringBuilder();
            sb.AppendLine("| Crop | Recipe | Crops in | Output |");
            sb.AppendLine("|---|---|---|---|");
            for (var i = 0; i < Recipes.Length; i++)
            {
                var recipe = Recipes[i];
                sb.Append("| ").Append(recipe.CropId)
                    .Append(" | ").Append(recipe.RecipeName)
                    .Append(" | ").Append(recipe.InputText)
                    .Append(" | ").Append(recipe.OutputCount).Append(" `").Append(recipe.OutputItemId).AppendLine("` |");
            }

            return sb.ToString();
        }

        private static double CookRecipe(Recipe recipe, Dictionary<string, double> store, FoodTable foods)
        {
            var kcal = 0.0;
            while (TryConsume(recipe, store))
            {
                Add(store, recipe.OutputItemId, recipe.OutputCount);
                FoodValue output;
                if (foods.TryGet(recipe.OutputItemId, out output))
                {
                    kcal += recipe.OutputCount * (double)output.Kcal;
                }
            }

            return kcal;
        }

        private static bool TryConsume(Recipe recipe, Dictionary<string, double> store)
        {
            var other = recipe.NeedsOtherVegetable ? PickOtherVegetable(recipe, store) : null;
            if (recipe.NeedsOtherVegetable && other == null)
            {
                return false;
            }

            if (!Has(store, recipe.PrimaryCropItemId, recipe.PrimaryCount))
            {
                return false;
            }

            Take(store, recipe.PrimaryCropItemId, recipe.PrimaryCount);
            if (other != null)
            {
                Take(store, other, 1);
            }

            return true;
        }

        /// <summary>
        /// The stew's "other vegetable" prefers a different crop; a tomato-only run falls back to a
        /// fourth tomato, so four tomatoes make one stew.
        /// </summary>
        private static string PickOtherVegetable(Recipe recipe, Dictionary<string, double> store)
        {
            if (Has(store, "crop_carrot", 1))
            {
                return "crop_carrot";
            }

            if (Has(store, "crop_corn", 1))
            {
                return "crop_corn";
            }

            var tomatoes = QuantityOf(store, TomatoItemId);
            return tomatoes >= recipe.PrimaryCount + 1 ? TomatoItemId : null;
        }

        private static bool Has(Dictionary<string, double> store, string itemId, int count)
        {
            return QuantityOf(store, itemId) >= count;
        }

        private static double QuantityOf(Dictionary<string, double> store, string itemId)
        {
            double quantity;
            return store.TryGetValue(itemId, out quantity) ? quantity : 0.0;
        }

        private static void Take(Dictionary<string, double> store, string itemId, int count)
        {
            store[itemId] = QuantityOf(store, itemId) - count;
        }

        private static void Add(Dictionary<string, double> store, string itemId, int count)
        {
            store[itemId] = QuantityOf(store, itemId) + count;
        }
    }
}
