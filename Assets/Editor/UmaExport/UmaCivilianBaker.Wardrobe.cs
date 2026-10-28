#if UNITY_EDITOR
// UmaCivilianBaker.Wardrobe.cs
// The crowd wardrobe POOL SOURCE: WHICH recipes a civilian is allowed to wear.
//
// BuildWardrobePools is deliberately one method: it scans the shipped garment-pipeline recipes at bake time
// and applies the shared WardrobeRecipeRules deny list and race suffix BEFORE the seeded pick, so the roll only
// ever chooses among valid items. Feet is the one slot EnsureFeetPool guarantees is never left empty.

using System;
using System.Collections.Generic;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.AI;

namespace Zombera.Editor
{
    public static partial class UmaCivilianBaker
    {
        // ------------------------------------------------------------------ wardrobe

        private const string FeetSlot = "Feet";

        /// <summary>
        ///     THE WARDROBE POOL SOURCE. Change this method to change where crowd clothing comes from.
        ///     <para>
        ///     Pools are built AT BAKE TIME from what exists on disk: every <c>UMAWardrobeRecipe</c> under
        ///     <see cref="UmaContentPipelineRegistry.ClothingRoot" />, filtered to the race in its
        ///     <c>compatibleRaces</c>, to the shared <see cref="WardrobeRecipeRules" /> deny list, and to the
        ///     race-correct <c>_M</c>/<c>_F</c> suffix, then grouped by its own <c>wardrobeSlot</c> (one recipe
        ///     per slot, as UMA keys the wardrobe by slot).
        ///     </para>
        ///     <para>
        ///     Filtering HERE rather than after the pick is deliberate: the seeded roll still chooses among
        ///     valid items, so a newly denied recipe cannot leave the slot unfilled or shift every pick.
        ///     </para>
        /// </summary>
        private static Dictionary<string, List<UMAWardrobeRecipe>> BuildWardrobePools(string raceName)
        {
            var pools = new Dictionary<string, List<UMAWardrobeRecipe>>(StringComparer.OrdinalIgnoreCase);
            var seenAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            UMAWardrobeRecipe feetFallback = null;
            var guids = AssetDatabase.FindAssets(
                "t:UMAWardrobeRecipe", new[] { UmaContentPipelineRegistry.ClothingRoot });

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(path);
                if (recipe == null || recipe.disabled) continue;
                if (!IsCompatibleRace(recipe, raceName)) continue;
                if (IsControlOrTestRecipe(recipe.name, path)) continue;

                var slot = recipe.wardrobeSlot;
                if (!IsGarmentSlot(slot)) continue;

                // Kept even if the rules reject it: this is the one slot that must never end up empty.
                if (IsFeetFallback(recipe.name, raceName)) feetFallback = recipe;
                if (!WardrobeRecipeRules.IsAllowedForCrowd(recipe.name, raceName)) continue;

                // IDENTITY IS THE ASSET (GUID/PATH), NOT THE NAME: two different recipes ship as
                // Backpack_Recipe.asset in different folders, so a name is not unique.
                if (!seenAssets.Add(path)) continue;

                if (!pools.TryGetValue(slot, out var pool))
                {
                    pool = new List<UMAWardrobeRecipe>();
                    pools[slot] = pool;
                }

                pool.Add(recipe);
            }

            foreach (var pool in pools.Values)
                pool.Sort((left, right) => string.CompareOrdinal(left.name, right.name));

            EnsureFeetPool(pools, feetFallback, raceName);
            return pools;
        }

        private static bool IsFeetFallback(string recipeName, string raceName)
        {
            return string.Equals(
                WardrobeRecipeRules.ToItemName(recipeName),
                WardrobeRecipeRules.FeetFallbackName(raceName),
                StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     Feet is the one slot that must never be empty: bare feet are the visible crowd bug. When the
        ///     filtered pool has no footwear, re-add the race-correct Camo_Boots and log exactly one warning.
        /// </summary>
        private static void EnsureFeetPool(
            Dictionary<string, List<UMAWardrobeRecipe>> pools, UMAWardrobeRecipe feetFallback, string raceName)
        {
            if (pools.TryGetValue(FeetSlot, out var feet) && feet.Count > 0) return;

            if (feetFallback == null)
            {
                Debug.LogWarning("[UmaCivilianBaker] no " + WardrobeRecipeRules.FeetFallbackName(raceName) +
                                 " recipe for " + raceName + "; the Feet slot will be left unfilled.");
                return;
            }

            if (feet == null)
            {
                feet = new List<UMAWardrobeRecipe>();
                pools[FeetSlot] = feet;
            }

            feet.Add(feetFallback);
            Debug.LogWarning("[UmaCivilianBaker] Feet pool for " + raceName + " had no valid item; falling back to " +
                             feetFallback.name + ".");
        }

        private static bool IsGarmentSlot(string slot)
        {
            if (string.IsNullOrEmpty(slot)) return false;
            if (string.Equals(slot, "None", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.Equals(slot, "Hair", StringComparison.OrdinalIgnoreCase)) return false;
            return !string.Equals(slot, "Beard", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     Control/test recipes are fit references, not clothing: they are used to fit an asset
        ///     against a body and must never be picked for a civilian.
        /// </summary>
        private static bool IsControlOrTestRecipe(string recipeName, string assetPath)
        {
            if (!string.IsNullOrEmpty(recipeName) &&
                recipeName.IndexOf("_Control", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            if (string.IsNullOrEmpty(assetPath)) return false;

            var relative = assetPath.Replace('\\', '/');
            var root = UmaContentPipelineRegistry.ClothingRoot.TrimEnd('/') + "/";
            if (relative.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                relative = relative.Substring(root.Length);
            else
                return false;

            var segments = relative.Split('/');
            // The last segment is the file itself; a control/test FOLDER is what excludes a recipe.
            for (var i = 0; i < segments.Length - 1; i++)
            {
                if (segments[i].IndexOf("control", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (segments[i].IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        private static bool IsCompatibleRace(UMAWardrobeRecipe recipe, string raceName)
        {
            // UMA treats an empty list as "no restriction"; the pipeline recipes always declare one.
            if (recipe.compatibleRaces == null || recipe.compatibleRaces.Count == 0) return true;

            for (var i = 0; i < recipe.compatibleRaces.Count; i++)
                if (string.Equals(recipe.compatibleRaces[i], raceName, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }
    }
}
#endif
