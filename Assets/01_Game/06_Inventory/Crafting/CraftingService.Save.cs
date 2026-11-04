// C3 save bridge: capture/restore the CraftingWorld state and the one-way import of the retired queue.
// The provider (Zombera.Save) owns the version branch; this file owns catalogue/position context.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Crafting;
using Zombera.Systems;

namespace Zombera.Inventory.Crafting
{
    public partial class CraftingService
    {
        public CraftingWorldState CaptureWorld()
        {
            if (_world != null)
            {
                return _world.Capture();
            }

            var book = new RecipeBook();
            if (_catalog != null)
            {
                book.LearnStarters(_catalog);
            }

            return new CraftingWorldState { knownRecipes = book.ToSaveState() };
        }

        /// <summary>Held until the board binds when save data arrives before a world exists.</summary>
        public void RestoreWorld(CraftingWorldState state)
        {
            if (state == null)
            {
                state = new CraftingWorldState();
            }

            if (_world == null)
            {
                _pendingWorld = state;
                return;
            }

            _world.Load(state);
            _world.Rebind();
            if (_traps != null)
            {
                _traps.Sync(_world);
            }

            if (_propSalvage != null)
            {
                _propSalvage.OnWorldBound(_world);
            }
        }

        /// <summary>
        ///     One-way import of the retired queue: Queued/Active rows become Count bills at the player's
        ///     position with no progress and no held inputs. Unknown ids are dropped with one log each.
        /// </summary>
        public void ImportLegacyQueue(IReadOnlyList<CraftingQueueEntrySaveData> rows)
        {
            EnsureCatalog();
            var legacy = new List<LegacyQueueRow>();
            if (rows != null)
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    if (row == null)
                    {
                        continue;
                    }

                    legacy.Add(new LegacyQueueRow
                    {
                        RecipeId = row.recipeId,
                        QuantityRemaining = row.quantityRemaining,
                        Status = row.status
                    });
                }
            }

            var position = PlayerPosition();
            var result = LegacyQueueImport.Import(legacy, _catalog, position.x, position.z);
            LogUnknownLegacyRecipes(result.UnknownRecipeIds);
            RestoreWorld(result.State);
        }

        private static void LogUnknownLegacyRecipes(List<string> ids)
        {
            var seen = new HashSet<string>();
            for (var i = 0; i < ids.Count; i++)
            {
                if (seen.Add(ids[i]))
                {
                    Debug.LogWarning(
                        "[CraftingService] Legacy queue recipe '" + ids[i] +
                        "' has no replacement in recipes.json; dropped.");
                }
            }
        }

        private static Vector3 PlayerPosition()
        {
            if (!UnitManager.HasInstance)
            {
                return Vector3.zero;
            }

            var leader = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
            return leader != null ? leader.transform.position : Vector3.zero;
        }
    }
}
