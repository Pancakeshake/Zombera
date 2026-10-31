// C3 legacy save import: the retired CraftingService queue becomes Count bills. Pure, one-way and
// tolerant of unknown recipe ids; the gameplay adapter owns the one log line per dropped id.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    /// <summary>One row of the retired queue (the caller maps its enum to these stable integers).</summary>
    public struct LegacyQueueRow
    {
        public string RecipeId;
        public int QuantityRemaining;
        public int Status;
    }

    public sealed class LegacyImportResult
    {
        public CraftingWorldState State = new CraftingWorldState();
        public List<string> UnknownRecipeIds = new List<string>();
    }

    public static class LegacyQueueImport
    {
        // CraftingStatus in the retired enum; Complete/Failed/Cancelled/Paused are dropped.
        public const int QueuedStatus = 0;
        public const int ActiveStatus = 1;
        public const int CompleteStatus = 3;

        // Only ids whose replacement really exists in recipes.json survive. recipe_sledgehammer has
        // no replacement yet, so it falls through to the unknown list.
        private static readonly string[,] Aliases =
        {
            { "recipe_bandage", "med_bandage" },
            { "recipe_sledgehammer", "weapon_sledgehammer" }
        };

        public static LegacyImportResult Import(
            IReadOnlyList<LegacyQueueRow> rows,
            RecipeCatalog catalog,
            float positionX,
            float positionZ)
        {
            var result = new LegacyImportResult();
            var known = new RecipeBook();
            if (catalog != null)
            {
                known.LearnStarters(catalog);
            }

            var nextOwnerId = 1L;
            if (rows != null)
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    if (TryCreateBill(rows[i], catalog, positionX, positionZ, nextOwnerId, known, result))
                    {
                        nextOwnerId++;
                    }
                }
            }

            result.State.knownRecipes = known.ToSaveState();
            result.State.nextOwnerId = nextOwnerId;
            return result;
        }

        /// <summary>Resolves a retired id to a catalog id; null when recipes.json has no replacement.</summary>
        public static string ResolveRecipeId(string legacyId, RecipeCatalog catalog)
        {
            if (string.IsNullOrEmpty(legacyId) || catalog == null)
            {
                return null;
            }

            RecipeDef ignored;
            if (catalog.TryGet(legacyId, out ignored))
            {
                return legacyId;
            }

            for (var i = 0; i < Aliases.GetLength(0); i++)
            {
                if (string.Equals(Aliases[i, 0], legacyId, StringComparison.Ordinal) &&
                    catalog.TryGet(Aliases[i, 1], out ignored))
                {
                    return Aliases[i, 1];
                }
            }

            return null;
        }

        private static bool TryCreateBill(
            LegacyQueueRow row,
            RecipeCatalog catalog,
            float positionX,
            float positionZ,
            long ownerId,
            RecipeBook known,
            LegacyImportResult result)
        {
            if (row.Status != QueuedStatus && row.Status != ActiveStatus)
            {
                return false;
            }

            // Nothing is owed for a malformed row; never turn 0 remaining into a free craft.
            if (row.QuantityRemaining < 1)
            {
                return false;
            }

            var recipeId = ResolveRecipeId(row.RecipeId, catalog);
            RecipeDef recipe;
            if (recipeId == null || !catalog.TryGet(recipeId, out recipe))
            {
                if (!string.IsNullOrEmpty(row.RecipeId))
                {
                    result.UnknownRecipeIds.Add(row.RecipeId);
                }

                return false;
            }

            var count = row.QuantityRemaining;
            result.State.bills.Bills.Add(new CraftBill
            {
                BillId = "bill:" + ownerId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                OwnerId = ownerId,
                RecipeId = recipeId,
                StationId = "",
                JobType = recipe.JobType,
                Mode = CraftBillMode.Count,
                Count = count,
                Done = 0,
                ProgressMinutes = 0f,
                PositionX = positionX,
                PositionZ = positionZ,
                Closed = false
            });
            known.Learn(recipeId, "LegacyQueue");
            return true;
        }
    }
}
