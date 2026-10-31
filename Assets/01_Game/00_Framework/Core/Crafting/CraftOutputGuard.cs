// Engine-free output-definition gate: a recipe whose output has no ItemDefinition must not be
// listed, posted or started. The definition lookup is supplied by the gameplay adapter.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public static class CraftOutputGuard
    {
        /// <summary>
        ///     True when every output defId has a definition. A null checker means "unchecked" so the
        ///     pure tests and the legacy adapters keep working without an item catalog.
        /// </summary>
        public static bool HasAllOutputs(RecipeDef recipe, Func<string, bool> definitionExists)
        {
            if (recipe == null || definitionExists == null)
            {
                return recipe != null;
            }

            var outputs = recipe.Outputs;
            if (outputs == null)
            {
                return true;
            }

            for (var i = 0; i < outputs.Count; i++)
            {
                var defId = outputs[i].DefId;
                if (!string.IsNullOrEmpty(defId) && !definitionExists(defId))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Missing defIds for one recipe, in output order; empty when the recipe is fine.</summary>
        public static List<string> MissingOutputDefIds(RecipeDef recipe, Func<string, bool> definitionExists)
        {
            var missing = new List<string>();
            if (recipe == null || definitionExists == null || recipe.Outputs == null)
            {
                return missing;
            }

            for (var i = 0; i < recipe.Outputs.Count; i++)
            {
                var defId = recipe.Outputs[i].DefId;
                if (!string.IsNullOrEmpty(defId) && !definitionExists(defId) && !missing.Contains(defId))
                {
                    missing.Add(defId);
                }
            }

            return missing;
        }

        /// <summary>
        ///     One entry per recipe with at least one missing output, "<c>recipeId -> defId, defId</c>".
        ///     The log line is built from this exact list, so it can never grow per frame or per row.
        /// </summary>
        public static List<string> MissingOutputRecipes(RecipeCatalog catalog, Func<string, bool> definitionExists)
        {
            var missing = new List<string>();
            if (catalog == null || definitionExists == null)
            {
                return missing;
            }

            for (var i = 0; i < catalog.All.Count; i++)
            {
                var recipe = catalog.All[i];
                var defIds = MissingOutputDefIds(recipe, definitionExists);
                if (defIds.Count > 0)
                {
                    missing.Add(recipe.Id + " -> " + string.Join(", ", defIds));
                }
            }

            return missing;
        }
    }
}
